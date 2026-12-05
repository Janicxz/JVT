using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using JVTWpf;

internal static partial class WindowsFFmpegSmoke
{
    private static void TestMixedRateTiming(string bin)
    {
        string ffmpeg = Path.Combine(bin, "ffmpeg", "encoder", "ffmpeg.exe");
        string ffprobe = Path.Combine(bin, "ffmpeg", "encoder", "ffprobe.exe");
        string root = Path.Combine(Path.GetTempPath(), "JVT mixed rates " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string vfr = Path.Combine(root, "delayed-vfr.mp4");
            string cfr60 = Path.Combine(root, "silent-60.mp4");
            string cfr30 = Path.Combine(root, "tone-30.mp4");
            string offset = Path.Combine(root, "offset-two-tracks.mp4");
            TimingProcess(ffmpeg, "-f", "lavfi", "-i", "color=red:s=160x96:r=60:d=2",
                "-f", "lavfi", "-i", @"aevalsrc=0.25*sin(2*PI*440*t)*lt(t\,0.2):s=48000:d=1.5",
                "-filter_complex", "[0:v]select='not(mod(n,2))+not(mod(n,3))',drawbox=color=green:t=fill:enable='between(t,0.40,0.60)'[v];[1:a]asetpts=PTS+0.4/TB[a]",
                "-map", "[v]", "-map", "[a]", "-c:v", "libx264", "-threads", "2", "-g", "60",
                "-keyint_min", "60", "-sc_threshold", "0", "-bf", "0", "-fps_mode", "vfr", "-c:a", "aac", "-y", vfr);
            TimingProcess(ffmpeg, "-f", "lavfi", "-i", "color=blue:s=128x80:r=60:d=2",
                "-c:v", "libx264", "-threads", "2", "-bf", "0", "-y", cfr60);
            TimingProcess(ffmpeg, "-f", "lavfi", "-i", "color=red:s=160x96:r=30:d=2",
                "-f", "lavfi", "-i", @"aevalsrc=0.25*sin(2*PI*660*t)*between(t\,0.40\,0.60):s=48000:d=2",
                "-vf", "drawbox=color=green:t=fill:enable='between(t,0.40,0.60)'",
                "-c:v", "libx264", "-threads", "2", "-bf", "0", "-c:a", "aac", "-y", cfr30);
            TimingProcess(ffmpeg, "-i", vfr, "-f", "lavfi", "-i", "sine=frequency=880:sample_rate=48000:duration=1.8",
                "-map", "0:v:0", "-map", "0:a:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "aac",
                "-output_ts_offset", "2", "-y", offset);
            var sources = new[] { vfr, cfr60, cfr30, offset };
            var hashes = sources.Select(file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))).ToArray();

            double[] variable = TimingFrames(ffprobe, vfr);
            if (!HasDifferentFrameIntervals(variable) || TimingFrames(ffprobe, offset)[0] < 1.8)
                throw new Exception("Timing fixtures are not genuinely VFR with a nonzero timestamp origin.");
            using (var probe = TimingProbe(ffprobe, vfr, "-show_entries", "stream=codec_type,start_time"))
            {
                var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
                double leadIn = TimingNumber(streams.Single(s => s.GetProperty("codec_type").GetString() == "audio"), "start_time") -
                    TimingNumber(streams.Single(s => s.GetProperty("codec_type").GetString() == "video"), "start_time");
                CheckTiming(leadIn, .4, .035, "source audio lead-in");
            }

            // Marked range in a nonzero-origin, multi-track file: request deliberately off-keyframe
            // and ensure the production fast workflow falls back without dropping either source track.
            var marked = FastClip(offset, "marked.mp4", .24, 1.24, false);
            var markedResult = new FFmpegEncoder(new ObservableCollection<VideoClip> { marked })
            { OutputFolderOverride = Path.Combine(root, "marked") }.Encode(160, 96, 1000, 30, false, 0, true).Single();
            if (!markedResult.Mode.StartsWith("Accurate", StringComparison.Ordinal) ||
                !markedResult.Mode.Contains("keyframe", StringComparison.Ordinal))
                throw new Exception("Off-keyframe VFR clip did not explain its Accurate fallback: " + markedResult.Mode);
            CheckTimingOutput(ffprobe, markedResult.Path, 1, 2);
            CheckTiming(ToneOnset(ffmpeg, markedResult.Path, 0, .6), .16, .075, "marked range tone");
            if (VideoColor(ffmpeg, markedResult.Path, .24) != 1)
                throw new Exception("Accurate marked range did not include the expected VFR visual marker.");

            var a = FastClip(vfr, "lead-in.mp4", 0, 1.5, true);
            var b = FastClip(cfr60, "silent.mp4", 0, 1.5, true);
            b.HasAudio = false;
            var c = FastClip(cfr30, "last.mp4", 0, 1.5, true);
            var results = new FFmpegEncoder(new ObservableCollection<VideoClip> { a, b, c })
            { OutputFolderOverride = Path.Combine(root, "mixed") }.Encode(160, 96, 1000, 30, false, 0, true);
            if (results.Count != 4 || !results[0].Mode.StartsWith("Fast", StringComparison.Ordinal) ||
                !HasDifferentFrameIntervals(TimingFrames(ffprobe, results[0].Path)) ||
                !results[3].Mode.Contains("different video or audio", StringComparison.Ordinal))
                throw new Exception("Expected unmodified variable frame spacing on the copied clip and an explained fallback for the mixed reel.");
            string reel = results[3].Path;
            CheckTimingOutput(ffprobe, reel, 4.5, 1);
            double firstTone = ToneOnset(ffmpeg, reel, 0, .9);
            double finalTone = ToneOnset(ffmpeg, reel, 2.85, 1);
            CheckTiming(firstTone, .40, .060, "mixed reel first tone");
            CheckTiming(finalTone, 3.40, .080, "mixed reel final tone");
            if (VideoColor(ffmpeg, reel, .48) != 1 || VideoColor(ffmpeg, reel, 1.43) != 0 ||
                VideoColor(ffmpeg, reel, 1.57) != 2 || VideoColor(ffmpeg, reel, 2.91) != 2 ||
                VideoColor(ffmpeg, reel, 3.09) != 0 || VideoColor(ffmpeg, reel, 3.48) != 1 ||
                !double.IsNaN(ToneOnset(ffmpeg, reel, 1.62, 1.20)))
                throw new Exception("Merged reel had shifted visual markers, a wrong join, or unexpected audio in the silent segment.");

            // Keep the cap validation on real mixed input even where no copy is permitted.
            const long cap = 60000;
            var capped = new FFmpegEncoder(new ObservableCollection<VideoClip> { a, b, c })
            { OutputFolderOverride = Path.Combine(root, "capped") }.Encode(160, 96, 1000, 30, false, cap, true);
            if (capped.Count != 4 || capped.Any(output => output.Bytes > cap || new FileInfo(output.Path).Length != output.Bytes))
                throw new Exception("Mixed-rate accurate export exceeded its verified byte cap.");
            CheckTimingOutput(ffprobe, capped[3].Path, 4.5, 1);
            for (int i = 0; i < sources.Length; i++)
                if (hashes[i] != Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sources[i]))))
                    throw new Exception("Export modified a source recording: " + sources[i]);
            Console.WriteLine(FormattableString.Invariant(
                $"VFR timing verified: mixed reel tone onsets {firstTone:0.000}s and {finalTone:0.000}s; frame timestamps, joins, silence, two tracks, and actual byte caps."));
        }
        finally { Directory.Delete(root, true); }
    }

    private static void CheckTimingOutput(string probe, string path, double duration, int audioTracks)
    {
        using (var info = TimingProbe(probe, path, "-show_entries", "format=duration:stream=codec_type"))
        {
            CheckTiming(TimingNumber(info.RootElement.GetProperty("format"), "duration"), duration, .085, "container duration");
            if (info.RootElement.GetProperty("streams").EnumerateArray().Count(s => s.GetProperty("codec_type").GetString() == "audio") != audioTracks)
                throw new Exception("Timing fixture export changed the audio-track count: " + path);
        }
        using (var info = TimingProbe(probe, path, "-show_packets", "-show_entries", "packet=stream_index,dts_time"))
        {
            var packets = info.RootElement.GetProperty("packets").EnumerateArray();
            foreach (var stream in packets.GroupBy(p => p.GetProperty("stream_index").GetInt32()))
            {
                var times = stream.Select(p => TimingNumber(p, "dts_time")).ToArray();
                if (times.Length < 4 || times.Zip(times.Skip(1), (a, b) => b <= a).Any(b => b))
                    throw new Exception("Non-monotonic DTS in " + path + " stream " + stream.Key);
            }
        }
        var frames = TimingFrames(probe, path);
        if (frames.Length < 5 || frames.Zip(frames.Skip(1), (a, b) => b <= a).Any(b => b))
            throw new Exception("Non-monotonic video presentation timestamps: " + path);
    }

    private static double[] TimingFrames(string probe, string path)
    {
        using var info = TimingProbe(probe, path, "-select_streams", "v:0", "-show_frames", "-show_entries", "frame=best_effort_timestamp_time");
        return info.RootElement.GetProperty("frames").EnumerateArray().Select(p => TimingNumber(p, "best_effort_timestamp_time")).ToArray();
    }

    private static bool HasDifferentFrameIntervals(double[] times)
    {
        var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToArray();
        return gaps.Length > 10 && gaps.Max() - gaps.Min() > .010;
    }

    private static int VideoColor(string encoder, string path, double time)
    {
        byte[] rgb = TimingProcess(encoder, "-ss", TimingFormat(time), "-i", path, "-an", "-frames:v", "1",
            "-vf", "crop=2:2", "-pix_fmt", "rgb24", "-threads", "1", "-f", "rawvideo", "pipe:1");
        if (rgb.Length != 12) throw new Exception("Cannot decode a visual timing marker: " + path);
        return rgb[0] > rgb[1] && rgb[0] > rgb[2] ? 0 : rgb[1] > rgb[2] ? 1 : 2;
    }

    private static double ToneOnset(string encoder, string path, double from, double duration)
    {
        byte[] pcm = TimingProcess(encoder, "-ss", TimingFormat(from), "-i", path, "-t", TimingFormat(duration), "-map", "0:a:0",
            "-ac", "1", "-af", "aresample=8000:async=1:first_pts=0", "-f", "s16le", "pipe:1");
        for (int i = 0; i + 1 < pcm.Length; i += 2)
            if (Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2))) > 1800)
                return from + i / 16000.0;
        return double.NaN;
    }

    private static void CheckTiming(double actual, double expected, double tolerance, string caption)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tolerance)
            throw new Exception(FormattableString.Invariant($"{caption}: expected {expected:0.000} s ± {tolerance:0.000}, got {actual:0.000} s"));
    }

    private static string TimingFormat(double value) => value.ToString("0.000000", CultureInfo.InvariantCulture);
    private static double TimingNumber(JsonElement row, string property) =>
        double.Parse(row.GetProperty(property).GetString(), CultureInfo.InvariantCulture);
    private static JsonDocument TimingProbe(string program, string path, params string[] arguments) =>
        JsonDocument.Parse(TimingProcess(program, arguments.Concat(new[] { "-of", "json", path }).ToArray()));

    private static byte[] TimingProcess(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo { FileName = program, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string value in new[] { "-v", "error" }.Concat(arguments)) start.ArgumentList.Add(value);
        using var process = Process.Start(start);
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000))
        {
            process.Kill(true);
            process.WaitForExit();
            throw new Exception("Timing fixture command timed out: " + string.Join(" ", arguments));
        }
        Task.WaitAll(copy, errors);
        if (process.ExitCode != 0) throw new Exception("Timing fixture command failed: " + errors.Result);
        return output.ToArray();
    }
}
