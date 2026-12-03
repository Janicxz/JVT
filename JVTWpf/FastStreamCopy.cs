using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace JVTWpf
{
    internal sealed class FastStreamCopy
    {
        private const string StreamFields = "codec_type,codec_name,profile,level,width,height,pix_fmt," +
            "sample_aspect_ratio,field_order,color_range,color_space,color_transfer,color_primaries," +
            "sample_rate,channels,channel_layout,time_base,extradata_hash";
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private readonly string ffprobe;
        private readonly CancellationToken cancellation;
        private readonly Action<string> ffmpeg;

        internal FastStreamCopy(string encoder, Action<string> ffmpeg, CancellationToken cancellation)
        {
            ffprobe = Path.Combine(Path.GetDirectoryName(encoder), "ffprobe.exe");
            if (!File.Exists(ffprobe))
                throw new InvalidOperationException("Fast export requires ffprobe.exe beside ffmpeg.exe. Add it from the same package, or choose Accurate.");
            this.ffmpeg = ffmpeg;
            this.cancellation = cancellation;
        }

        internal int AudioTracks(string file)
        {
            return Lines(Probe("-show_entries stream=codec_type -of csv=p=0", file)).Count(line => line == "audio");
        }

        internal ExportResult Clip(VideoClip clip, string destination, bool overwrite)
        {
            var streams = CheckClip(clip);
            double start = clip.Start.TotalSeconds;
            double duration = (clip.End - clip.Start).TotalSeconds;
            return VerifiedExport.WriteWithAudioTracks(destination, overwrite, 0, duration, 1, 0, 1, (temporary, video, audio) =>
            {
                ffmpeg("-xerror -ss " + Time(start) + " -i " + Quote(clip.filePath) + " -t " + Time(duration) +
                    " -map 0:v:0 -map 0:a? -c copy -avoid_negative_ts make_zero -y " + Quote(temporary));
                Validate(temporary, streams.Length, duration);
            }, cancellation).WithMode("Fast · stream copy");
        }

        internal static string EncodingReason(VideoClip clip, long maxBytes)
        {
            if (clip.Effects?.RequiresEncoding == true) return "clip effects require encoding";
            if (clip.Crop != null) return "crop requires encoding";
            if (clip.Loudness != null) return UiText.Get("loudness normalization requires encoding");
            if (clip.CustomAudio != null) return "audio mixer requires encoding";
            if (maxBytes > 0) return "size cap requires encoding";
            if (clip.MergeAudioTracks || (clip.HasAudio && clip.Volume != 100)) return "audio edits require encoding";
            return null;
        }

        internal string[] CheckClip(VideoClip clip)
        {
            var streams = Signature(clip.filePath);
            double start = clip.Start.TotalSeconds;
            double duration = (clip.End - clip.Start).TotalSeconds;
            if (start < 0 || duration <= 0) throw new InvalidOperationException("The selected time range is invalid.");
            var formatStart = Lines(Probe("-show_entries format=start_time -of csv=p=0", clip.filePath));
            double origin;
            if (formatStart.Length == 0 || !double.TryParse(formatStart[0], NumberStyles.Float, Culture, out origin))
                throw new InvalidOperationException("The source time base could not be verified.");
            double requested = start + origin;
            var keys = Lines(Probe("-select_streams v:0 -skip_frame nokey -read_intervals " +
                Time(Math.Max(0, requested - 0.1)) + "%+4 -show_frames " +
                "-show_entries frame=best_effort_timestamp_time -of compact=p=0:nk=1", clip.filePath));
            if (!keys.Any(key => WithinKeyframe(key, requested)))
                throw new InvalidOperationException("Clip Start is not on a verified keyframe.");
            return streams;
        }

        internal ExportResult Merge(IList<string> paths, string destination, bool overwrite)
        {
            var signature = Signature(paths[0]);
            double duration = 0;
            foreach (string input in paths)
            {
                if (!Signature(input).SequenceEqual(signature))
                    throw new InvalidOperationException("Queued clips have different video or audio stream parameters.");
                duration += Duration(input);
            }
            string list = Path.Combine(Path.GetDirectoryName(destination), ".jvt-concat-" + Guid.NewGuid().ToString("N") + ".ffconcat");
            try
            {
                // All JVT exports are in this same folder. Relative entries avoid drive-letter ambiguity.
                string parent = Path.GetDirectoryName(list);
                if (paths.Any(file => !string.Equals(Path.GetDirectoryName(file), parent, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Fast merge requires clips in the same output folder.");
                var entries = paths.Select(file => "file '" + Path.GetFileName(file).Replace("'", "'\\''") + "'");
                File.WriteAllLines(list, new[] { "ffconcat version 1.0" }.Concat(entries), new UTF8Encoding(false));
                return VerifiedExport.WriteWithAudioTracks(destination, overwrite, 0, duration, 1, 0, 1, (temporary, video, audio) =>
                {
                    ffmpeg("-xerror -f concat -safe 0 -i " + Quote(list) +
                        " -map 0:v:0 -map 0:a? -c copy -avoid_negative_ts make_zero -y " + Quote(temporary));
                    Validate(temporary, signature.Length, duration);
                }, cancellation).WithMode("Fast · stream copy");
            }
            finally
            {
                if (File.Exists(list)) File.Delete(list);
            }
        }

        private string[] Signature(string file)
        {
            var streams = Lines(Probe("-show_streams -show_data_hash SHA256 -show_entries stream=" +
                StreamFields + " -of compact=p=0:nk=0", file)).Where(line => line.Contains("codec_type="))
                .Select(line => string.Join("|", line.Split('|').Where(field =>
                    !field.StartsWith("tag:", StringComparison.Ordinal) && !field.StartsWith("disposition:", StringComparison.Ordinal))))
                .ToArray();
            if (streams.Length == 0 || !streams[0].Contains("codec_type=video") ||
                !streams[0].Split('|').Contains("codec_name=h264") ||
                streams.Skip(1).Any(line => !line.Contains("codec_type=audio") ||
                    !line.Split('|').Contains("codec_name=aac")) ||
                streams.Any(line => !line.Contains("extradata_hash=SHA256:")))
                throw new InvalidOperationException("Fast mode needs one H.264 video stream and supported AAC audio tracks.");
            return streams;
        }

        private void Validate(string file, int tracks, double duration)
        {
            if (Signature(file).Length != tracks || Math.Abs(Duration(file) - duration) > 0.18)
                throw new InvalidOperationException("Stream copy could not verify the output tracks and duration.");
        }

        private double Duration(string file)
        {
            var lines = Lines(Probe("-show_entries format=duration -of csv=p=0", file));
            double result;
            if (lines.Length == 0 || !double.TryParse(lines[0], NumberStyles.Float, Culture, out result) || result <= 0)
                throw new InvalidOperationException("FFprobe could not verify the media duration.");
            return result;
        }

        private string Probe(string options, string file)
        {
            cancellation.ThrowIfCancellationRequested();
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = ffprobe, Arguments = "-v error " + options + " " + Quote(file),
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                using (cancellation.Register(() => FFmpegEncoder.TryStop(process)))
                {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    FFmpegEncoder.TryStop(process);
                    throw new InvalidOperationException("FFprobe timed out on " + Path.GetFileName(file) + ".");
                }
                cancellation.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("FFprobe could not inspect " + Path.GetFileName(file) + ": " + error.GetAwaiter().GetResult().Trim());
                return output.GetAwaiter().GetResult();
                }
            }
        }

        private static bool WithinKeyframe(string line, double requested)
        {
            double actual;
            return double.TryParse(line.Split('|')[0], NumberStyles.Float, Culture, out actual) &&
                Math.Abs(actual - requested) <= 0.001;
        }
        private static string[] Lines(string s) { return s.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries); }
        private static string Quote(string s) { return "\"" + s + "\""; }
        private static string Time(double seconds) { return seconds.ToString("0.000000", Culture); }
    }
}
