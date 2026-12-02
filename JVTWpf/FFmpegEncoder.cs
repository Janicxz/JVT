using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JVTWpf
{
    public class EncoderProgressEventArgs : EventArgs
    {
        /// <summary>
        /// The number of clips encoded so far.
        /// </summary>
        public int ClipsEncoded { get; set; }
        /// <summary>
        /// The number of clips to encode
        /// </summary>
        public int ClipsTotal { get; set; }
        /// <summary>
        /// The progress of current encoding job (0-100).
        /// </summary>
        public int CurrentClipProcess { get; set; }
    }

    class FFmpegEncoder
    {
        private ObservableCollection<VideoClip> videoClips;
        internal string SoftwareCodec { get; set; } = "libx264";
        internal string HardwareCodec { get; set; } = "h264_nvenc";
        internal bool RetryOnCpu { get; set; } = true;
        internal string EncoderNotice { get; set; }
        internal ISet<string> ApprovedOverwrites { get; set; }
        internal ExportPlan OutputPlan { get; set; }

        private bool CanOverwrite(string destination)
        {
            return ApprovedOverwrites != null && ApprovedOverwrites.Contains(destination);
        }

        public event EventHandler<EncoderProgressEventArgs> OnEncodingProgress = delegate { };

        public FFmpegEncoder(ObservableCollection<VideoClip> clipsToEncode)
        {
            videoClips = clipsToEncode;
        }

        public List<ExportResult> Encode(int videoWidth, int videoHeight, int videoBitrate,
            int videoFramerate, bool hwAccel, long maxBytes, bool preferFast)
        {
            string outputFolder = ExportPlan.OutputFolder;
            var plan = OutputPlan ?? ExportPlan.Create(videoClips, null, outputFolder, DateTime.Now);
            Directory.CreateDirectory(outputFolder);
            string staging = null;
            try
            {
                if (videoClips.Any(clip => clip.Merge && !clip.Encode))
                {
                    staging = Path.Combine(outputFolder, ".jvt-merge-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                }
                return EncodeCore(plan, staging, videoWidth, videoHeight, videoBitrate,
                    videoFramerate, hwAccel, maxBytes, preferFast);
            }
            finally
            {
                if (staging != null && Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        private List<ExportResult> EncodeCore(ExportPlan plan, string staging, int videoWidth, int videoHeight,
            int videoBitrate, int videoFramerate, bool hwAccel, long maxBytes, bool preferFast)
        {
            var results = new List<ExportResult>();
            var renderedPaths = new Dictionary<VideoClip, string>();
            var fast = preferFast ? new FastStreamCopy(FFmpegRuntime.GetEncoderPath(), ffmpegCommandExecute) : null;
            var merge = videoClips.Where(clip => clip.Merge).ToList();
            var graphs = new Dictionary<VideoClip, AudioGraph>();
            var sourcesByFile = new Dictionary<string, AudioStream[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in videoClips.Where(item => (item.Encode || item.Merge) && item.CustomAudio != null))
            {
                AudioStream[] streams;
                if (!sourcesByFile.TryGetValue(clip.filePath, out streams))
                {
                    streams = AudioMixer.Probe(clip.filePath, System.Threading.CancellationToken.None);
                    sourcesByFile.Add(clip.filePath, streams);
                }
                var mix = clip.CustomAudio;
                var graph = AudioGraph.Create(mix.Active(streams), mix.Separate, mix.LimitPeaks);
                if (clip.Merge && graph.Outputs > 1)
                    throw new InvalidDataException(clip.OutputName +
                        ": merged videos need one audio track. Choose Mix in Audio mixer, or turn off Merge for this clip.");
                graphs.Add(clip, graph);
            }
            int total = videoClips.Count(clip => clip.Encode || clip.Merge) + (merge.Count > 0 ? 1 : 0);
            int completed = 0;
            string scale = string.Format(CultureInfo.InvariantCulture,
                "-vf scale={0}:{1}:force_original_aspect_ratio=decrease,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2,setsar=1 ",
                videoWidth, videoHeight);
            foreach (var clip in videoClips.Where(item => item.Encode || item.Merge))
            {
                string destination = clip.Encode
                    ? plan.Clips[clip]
                    : Path.Combine(staging, renderedPaths.Count.ToString(CultureInfo.InvariantCulture) + ".mp4");
                renderedPaths.Add(clip, destination);
                bool overwrite = clip.Encode && CanOverwrite(destination);
                long clipSizeLimit = clip.Encode ? maxBytes : 0;
                AudioGraph graph;
                graphs.TryGetValue(clip, out graph);
                int audioTracks = graph?.Outputs ?? (clip.HasAudio ? 1 : 0);
                string fallback = null;
                if (fast != null)
                {
                    if (graph != null) fallback = "audio mixer requires encoding";
                    else if (clipSizeLimit > 0) fallback = "size cap requires encoding";
                    else if (clip.MergeAudioTracks || (clip.HasAudio && clip.Volume != 100))
                        fallback = "audio edits require encoding";
                    else
                    {
                        try
                        {
                            Report(completed, total, 0);
                            var copied = fast.Clip(clip, destination, overwrite);
                            if (clip.Encode) results.Add(copied);
                            Report(++completed, total, 100);
                            continue;
                        }
                        catch (InvalidOperationException ex) { fallback = ex.Message; }
                    }
                }
                string input = string.Format(CultureInfo.InvariantCulture, "-ss {0:c} -i \"{1}\" ", clip.Start, clip.filePath);
                string volume = (clip.Volume / 100d).ToString(CultureInfo.InvariantCulture);
                if (graph != null)
                    input += "-map 0:v:0 " + graph.Arguments;
                else if (clip.MergeAudioTracks && clip.HasAudio)
                    input += "-filter_complex \"[0:a:0]volume=" + volume +
                        "[a1];[0:a:1][a1]amerge=inputs=2[a]\" -map 0:v:0 -map \"[a]\" ";
                else if (clip.HasAudio && clip.Volume != 100)
                    input += "-filter:a \"volume=" + volume + "\" ";
                if (graph == null && fast != null && !clip.MergeAudioTracks && clip.HasAudio)
                    input += "-map 0:v:0 -map 0:a? ";

                TimeSpan duration = clip.End - clip.Start;
                Report(completed, total, 0);
                var rendered = WithEncoder(hwAccel, fallback, codec => VerifiedExport.WriteWithAudioTracks(destination, overwrite, clipSizeLimit, duration.TotalSeconds,
                    videoBitrate, audioTracks == 0 ? 0 : graph == null ? 384 : 192, Math.Max(1, audioTracks), (temporary, video, audio) =>
                    {
                        string audioOptions = audio == 0 ? "-an" : "-ac 2 -c:a aac -b:a " + audio + "k";
                        ffmpegCommandExecute(string.Format(CultureInfo.InvariantCulture,
                            "{0}{1}{2}{3} -r {4} {5} -t {6:c} -y \"{7}\"",
                            input, codec, scale, RateOptions(video, clipSizeLimit), videoFramerate, audioOptions, duration, temporary));
                    }));
                if (clip.Encode) results.Add(rendered);
                Report(++completed, total, 100);
            }
            if (merge.Count > 0)
            {
                string destination = plan.Merged;
                string fallback = null;
                if (fast != null)
                {
                    var sources = merge.Select(clip => renderedPaths[clip]).ToList();
                    if (maxBytes > 0) fallback = "size cap requires encoding";
                    else
                    {
                        try
                        {
                            Report(completed, total, 0);
                            results.Add(fast.Merge(sources, destination, CanOverwrite(destination)));
                            Report(++completed, total, 100);
                            return results;
                        }
                        catch (InvalidOperationException ex) { fallback = ex.Message; }
                    }
                    if (sources.Any(file => fast.AudioTracks(file) > 1))
                        throw new InvalidOperationException("Fast merge was unavailable: " + fallback +
                            " Accurate merge would drop extra audio tracks. Combine the audio tracks explicitly or export the clips separately.");
                }
                var inputs = new StringBuilder();
                var silence = new StringBuilder();
                var streams = new StringBuilder();
                double seconds = 0;
                for (int i = 0; i < merge.Count; i++)
                {
                    var clip = merge[i];
                    var duration = clip.End - clip.Start;
                    seconds += duration.TotalSeconds;
                    inputs.AppendFormat("-i \"{0}\" ", renderedPaths[clip]);
                    if (fast != null)
                    {
                        // A copied source may not match the other clips' dimensions, FPS or audio format.
                        silence.AppendFormat(CultureInfo.InvariantCulture,
                            "[{0}:v:0]scale={1}:{2}:force_original_aspect_ratio=decrease,pad={1}:{2}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p,fps={3},setpts=PTS-STARTPTS[v{0}];",
                            i, videoWidth, videoHeight, videoFramerate);
                        streams.AppendFormat("[v{0}]", i);
                    }
                    else streams.AppendFormat("[{0}:v:0]", i);
                    AudioGraph graph;
                    bool hasAudio = graphs.TryGetValue(clip, out graph) ? graph.Outputs > 0 : clip.HasAudio;
                    if (hasAudio)
                    {
                        if (fast != null)
                        {
                            silence.AppendFormat(CultureInfo.InvariantCulture,
                                "[{0}:a:0]aformat=sample_rates=48000:channel_layouts=stereo,asetpts=PTS-STARTPTS[a{0}];", i);
                            streams.AppendFormat("[a{0}]", i);
                        }
                        else streams.AppendFormat("[{0}:a:0]", i);
                    }
                    else
                    {
                        silence.AppendFormat(CultureInfo.InvariantCulture,
                            "anullsrc=r=48000:cl=stereo,atrim=duration={0:0.000000}[silence{1}];",
                            duration.TotalSeconds, i);
                        streams.AppendFormat("[silence{0}]", i);
                    }
                }
                string format =
                    "{0}{1}{2} -c:a aac -b:a {3}k -filter_complex \"{4}{5}concat=n={6}:v=1:a=1[outv][outa]\"" +
                    " -map \"[outv]\" -map \"[outa]\" {7} -y \"{8}\"";
                string sync = GetVariableFrameRateOption();
                Report(completed, total, 0);
                results.Add(WithEncoder(hwAccel, fallback, codec => VerifiedExport.Write(destination, CanOverwrite(destination), maxBytes, seconds, videoBitrate, 192,
                    (temporary, video, audio) => ffmpegCommandExecute(string.Format(CultureInfo.InvariantCulture,
                        format, inputs, codec, RateOptions(video, maxBytes), audio, silence, streams, merge.Count, sync, temporary)))));
                Report(++completed, total, 100);
            }
            return results;
        }

        private ExportResult WithEncoder(bool hardware, string reason, Func<string, ExportResult> export)
        {
            string mode = reason == null ? "Accurate" : "Accurate · " + reason;
            string cpu = "-c:v " + SoftwareCodec + " -preset medium ";
            if (!hardware)
                return export(cpu).WithMode(mode + " · " + (EncoderNotice ??
                    (SoftwareCodec == "libx265" ? "Software (libx265)" : H264EncoderProbe.Label(H264EncoderProbe.Cpu))));
            if (!H264EncoderProbe.IsKnown(HardwareCodec) || HardwareCodec == H264EncoderProbe.Cpu)
                throw new InvalidOperationException("The selected hardware encoder is not supported.");
            string label = H264EncoderProbe.Label(HardwareCodec);
            try
            {
                return export("-c:v " + HardwareCodec + " -pix_fmt " + H264EncoderProbe.PixelFormat(HardwareCodec) + " ")
                    .WithMode(mode + " · " + label);
            }
            catch (FfmpegProcessException ex)
            {
                if (!RetryOnCpu)
                    throw new InvalidOperationException(label + " failed. Select Software or enable CPU fallback. " + ex.Message, ex);
                try { return export(cpu).WithMode(mode + " · CPU fallback (" + label + " failed)"); }
                catch (FfmpegProcessException retry)
                {
                    throw new InvalidOperationException(label + " failed, and the CPU retry also failed. " + retry.Message, retry);
                }
            }
        }

        private static string RateOptions(int video, long maxBytes)
        {
            return maxBytes == 0
                ? string.Format(CultureInfo.InvariantCulture, "-b:v {0}k", video)
                : string.Format(CultureInfo.InvariantCulture, "-b:v {0}k -maxrate {0}k -bufsize {1}k", video, (long)video * 2);
        }

        private void Report(int completed, int total, int progress)
        {
            OnEncodingProgress(this, new EncoderProgressEventArgs
            { ClipsEncoded = completed, ClipsTotal = total, CurrentClipProcess = progress });
        }

        private static string GetVariableFrameRateOption()
        {
            string executable = FFmpegRuntime.GetEncoderPath();
            using (var probe = Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable),
                Arguments = "-hide_banner -h full",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            }))
            {
                bool hasFpsMode = false;
                string line;
                while ((line = probe.StandardOutput.ReadLine()) != null)
                    if (line.TrimStart().StartsWith("-fps_mode", StringComparison.Ordinal))
                        hasFpsMode = true;
                probe.WaitForExit();
                if (probe.ExitCode != 0)
                    throw new InvalidOperationException("FFmpeg could not report its supported options.");
                return hasFpsMode ? "-fps_mode vfr" : "-vsync 2";
            }
        }

        private void ffmpegCommandExecute(string command)
        {
            string executable = FFmpegRuntime.GetEncoderPath();
            using (var process = new Process())
            {
                var error = new StringBuilder();
                process.StartInfo.WorkingDirectory = Path.GetDirectoryName(executable);
                process.StartInfo.FileName = executable;
                process.StartInfo.Arguments = command;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.OutputDataReceived += FfmpegProcess_OutputDataReceived;
                process.ErrorDataReceived += (sender, args) =>
                {
                    if (args.Data == null) return;
                    Console.WriteLine("FFmpeg E: " + args.Data);
                    if (error.Length > 2400) error.Remove(0, error.Length - 2400);
                    error.AppendLine(args.Data);
                };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new FfmpegProcessException("FFmpeg exited with code " + process.ExitCode + ".\n" + error);
            }
        }

        private void FfmpegProcess_OutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            Console.WriteLine("FFmpeg O: " + e.Data);
        }
    }
}
