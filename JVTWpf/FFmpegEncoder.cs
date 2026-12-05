using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
        internal double Fraction { get; set; }
        internal double Speed { get; set; }
        internal double RemainingSeconds { get; set; } = -1;
    }

    class FFmpegEncoder
    {
        private ObservableCollection<VideoClip> videoClips;
        internal bool WebM { get; set; }
        internal bool ShareableMp4 { get; set; }
        internal string SoftwareCodec { get; set; } = "libx264";
        internal int? Quality { get; set; }
        internal string HardwareCodec { get; set; } = "h264_nvenc";
        internal bool RetryOnCpu { get; set; } = true;
        internal string EncoderNotice { get; set; }
        internal ISet<string> ApprovedOverwrites { get; set; }
        internal ExportPlan OutputPlan { get; set; }
        internal string OutputFolderOverride { get; set; }
        internal IDictionary<VideoClip, PreviewRange> PreviewRanges { get; set; }
        internal CancellationToken Cancellation { get; set; }
        internal Action<ExportResult> OutputPublished { get; set; } = delegate { };
        private double totalSeconds;
        private double completedSeconds;
        private double stageSeconds;
        private int stageIndex;
        private int stageCount;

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
            Cancellation.ThrowIfCancellationRequested();
            string outputFolder = OutputFolderOverride ?? ExportPlan.OutputFolder;
            if (WebM)
            {
                if (hwAccel || maxBytes != 0 || preferFast)
                    throw new InvalidDataException(UiText.Get("WebM uses software encoding without a file-size cap or Fast mode."));
                WebMExport.Require(Cancellation);
            }
            var plan = OutputPlan ?? ExportPlan.CreateVideo(videoClips, null, outputFolder, DateTime.Now, null, false, WebM);
            if (WebM && plan.Paths.Any(path => !string.Equals(Path.GetExtension(path), WebMExport.Extension, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("A WebM output plan must use .webm files.");
            VideoEffectEntry.RequireSupported(videoClips.Where(clip => clip.Encode || clip.Merge)
                .SelectMany(clip => clip.Effects?.Stack ?? new VideoEffectEntry[0]), Cancellation);
            Directory.CreateDirectory(outputFolder);
            string staging = null;
            try
            {
                if (videoClips.Any(clip => (clip.Merge && !clip.Encode) || ((clip.Merge || clip.Encode) && clip.Effects?.HasText == true)))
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

        internal ExportResult RemuxWatchedClip(VideoClip clip, string output)
        {
            return new FastStreamCopy(FFmpegRuntime.GetEncoderPath(), ffmpegCommandExecute, Cancellation)
                .Clip(clip, output, false);
        }

        internal List<ExportResult> EncodeAnimation(VideoClip clip, AnimationOptions options, string destination)
        {
            Cancellation.ThrowIfCancellationRequested();
            options.Validate(clip);
            if (clip.Effects != null) VideoEffectEntry.RequireSupported(clip.Effects.Stack, Cancellation);
            if (options.WebP && !AnimationOptions.SupportsWebP(Cancellation))
                throw new InvalidDataException("The selected FFmpeg build has no animated WebP encoder (libwebp_anim).");
            var crop = clip.Crop;
            if (crop != null)
            {
                var source = CropMedia.Probe(clip.filePath, Cancellation);
                crop.ValidateFor(source.Width, source.Height);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string directory = null;
            try
            {
                var effects = clip.Effects;
                effects?.Validate();
                string title = null;
                if (effects?.HasText == true)
                {
                    directory = Path.Combine(Path.GetDirectoryName(destination), ".jvt-animation-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(directory);
                    title = VideoEffects.CreateTextAsset(directory, 0, effects.Text);
                }
                double seconds = options.Duration(clip);
                double sourceSeconds = seconds * (effects?.Speed ?? 1);
                totalSeconds = seconds;
                stageCount = 1;
                stageIndex = 0;
                completedSeconds = 0;
                BeginStage(seconds);
                const int initialBudget = 1000;
                long cap = options.LimitMiB * 1048576L;
                var result = VerifiedExport.WriteWithAudioTracks(destination, false, cap, seconds, initialBudget, 0, 1,
                    (temporary, budget, audio) =>
                    {
                        double factor = Math.Sqrt((double)budget / initialBudget);
                        int width = Math.Max(64, VideoCrop.Even(options.Width * factor));
                        int height = Math.Max(64, VideoCrop.Even(options.Height * factor));
                        int quality = Math.Max(1, (int)Math.Round(options.Quality * factor));
                        var geometry = string.Format(CultureInfo.InvariantCulture,
                            "scale={0}:{1}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2,setsar=1",
                            width, height);
                        if (crop != null)
                            geometry = string.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}:exact=1,setsar=1,",
                                crop.Width, crop.Height, crop.X, crop.Y) + geometry;
                        string graph = (effects == null ? "trim=duration=" + VideoEffects.N(sourceSeconds) + ",setpts=PTS-STARTPTS," + geometry
                            : effects.VideoGraphWithCanvas(sourceSeconds, geometry, width, height, title)) + ",fps=" +
                            options.Fps.ToString(CultureInfo.InvariantCulture);
                        string input = "-ss " + VideoEffects.N(clip.Start.TotalSeconds) + " -i \"" + clip.filePath + "\" ";
                        ffmpegCommandExecute(input + options.OutputCommand(graph, temporary, quality), directory);
                    }, Cancellation).WithMode(options.Format + (options.Loop ? " · loops forever" : " · plays once"));
                var results = new List<ExportResult>();
                Publish(results, result);
                FinishStage();
                return results;
            }
            finally
            {
                if (directory != null && Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        // Fast stream copy stays unchanged. These muxer options apply only to accurate
        // H.264 Discord outputs, including capped retries and CPU fallback.
        private string ShareableMuxerOptions => !WebM && ShareableMp4 ? " -movflags +faststart" : "";

        private List<ExportResult> EncodeCore(ExportPlan plan, string staging, int videoWidth, int videoHeight,
            int videoBitrate, int videoFramerate, bool hwAccel, long maxBytes, bool preferFast)
        {
            var results = new List<ExportResult>();
            var renderedPaths = new Dictionary<VideoClip, string>();
            var fast = preferFast ? new FastStreamCopy(FFmpegRuntime.GetEncoderPath(), ffmpegCommandExecute, Cancellation) : null;
            var merge = videoClips.Where(clip => clip.Merge).ToList();
            var graphs = new Dictionary<VideoClip, AudioGraph>();
            var sourcesByFile = new Dictionary<string, AudioStream[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in videoClips.Where(item => (item.Encode || item.Merge) && (item.CustomAudio != null || item.Loudness != null)))
            {
                AudioStream[] streams;
                if (!sourcesByFile.TryGetValue(clip.filePath, out streams))
                {
                    streams = AudioMixer.Probe(clip.filePath, Cancellation);
                    sourcesByFile.Add(clip.filePath, streams);
                }
                var mix = clip.CustomAudio;
                var graph = clip.Loudness == null ? AudioGraph.Create(mix.Active(streams), mix.Separate, mix.LimitPeaks, mix.Redactions, clip.Start)
                    : ClipLoudness.ExportGraph(clip, streams);
                if (clip.Merge && graph.Outputs > 1)
                    throw new InvalidDataException(clip.OutputName +
                        ": merged videos need one audio track. Choose Mix in Audio mixer, or turn off Merge for this clip.");
                graphs.Add(clip, graph);
            }
            var cropMedia = new Dictionary<string, CropMedia>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in videoClips.Where(item => (item.Encode || item.Merge) && item.Crop != null))
            {
                CropMedia source;
                if (!cropMedia.TryGetValue(clip.filePath, out source))
                {
                    source = CropMedia.Probe(clip.filePath, Cancellation);
                    cropMedia.Add(clip.filePath, source);
                }
                clip.Crop.ValidateFor(source.Width, source.Height);
            }
            bool normalizeMerge = WebM || fast != null || merge.Any(clip => clip.Crop != null);
            stageCount = videoClips.Count(clip => clip.Encode || clip.Merge) + (merge.Count > 0 ? 1 : 0);
            totalSeconds = videoClips.Where(clip => clip.Encode || clip.Merge).Sum(ClipSeconds) + merge.Sum(ClipSeconds);
            completedSeconds = 0;
            stageIndex = 0;
            string scale = string.Format(CultureInfo.InvariantCulture,
                "scale={0}:{1}:force_original_aspect_ratio=decrease,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2,setsar=1",
                videoWidth, videoHeight);
            foreach (var clip in videoClips.Where(item => item.Encode || item.Merge))
            {
                Cancellation.ThrowIfCancellationRequested();
                BeginStage(ClipSeconds(clip));
                string destination = clip.Encode
                    ? plan.Clips[clip]
                    : Path.Combine(staging, renderedPaths.Count.ToString(CultureInfo.InvariantCulture) + (WebM ? WebMExport.Extension : ".mp4"));
                renderedPaths.Add(clip, destination);
                bool overwrite = !WebM && clip.Encode && CanOverwrite(destination);
                long clipSizeLimit = clip.Encode ? maxBytes : 0;
                AudioGraph graph;
                graphs.TryGetValue(clip, out graph);
                int audioTracks = graph?.Outputs ?? (clip.HasAudio ? 1 : 0);
                var effects = clip.Effects;
                effects?.Validate();
                double sourceSeconds = (clip.End - clip.Start).TotalSeconds;
                string effectAudio = effects?.AudioFilter(sourceSeconds);
                if (graph != null && effectAudio != null && clip.Loudness == null) graph = graph.WithFilter(effectAudio);
                string geometry = clip.Crop?.Geometry() ?? scale;
                string titleFile = effects?.HasText == true
                    ? VideoEffects.CreateTextAsset(staging, stageIndex, effects.Text) : null;
                string videoFilter = effects == null ? "-vf " + geometry + " "
                    : "-vf \"" + effects.VideoGraphWithCanvas(sourceSeconds, geometry, clip.Crop?.OutputWidth ?? videoWidth, clip.Crop?.OutputHeight ?? videoHeight, titleFile) + "\" ";

                string fallback = null;
                if (fast != null)
                {
                    fallback = FastStreamCopy.EncodingReason(clip, clipSizeLimit);
                    if (fallback == null)
                    {
                        try
                        {
                            var copied = fast.Clip(clip, destination, overwrite);
                            if (clip.Encode) Publish(results, copied);
                            FinishStage();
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
                        "[a1];[0:a:1][a1]amerge=inputs=2" + (effectAudio == null ? "" : "," + effectAudio) +
                        "[a]\" -map 0:v:0 -map \"[a]\" ";
                else if (clip.HasAudio && (clip.Volume != 100 || effectAudio != null))
                    input += "-filter:a \"volume=" + volume + (effectAudio == null ? "" : "," + effectAudio) + "\" ";
                if (graph == null && fast != null && !clip.MergeAudioTracks && clip.HasAudio)
                    input += "-map 0:v:0 -map 0:a? ";

                TimeSpan duration = TimeSpan.FromSeconds(ClipSeconds(clip));
                PreviewRange previewRange;
                string outputSeek = PreviewRanges != null && PreviewRanges.TryGetValue(clip, out previewRange) && previewRange.Start > 0
                    ? " -ss " + VideoEffects.N(previewRange.Start) : "";
                var rendered = WithEncoder(hwAccel, fallback, codec => VerifiedExport.WriteWithAudioTracks(destination, overwrite, clipSizeLimit, duration.TotalSeconds,
                    videoBitrate, audioTracks == 0 ? 0 : (WebM || graph != null ? 192 : 384), Math.Max(1, audioTracks), (temporary, video, audio) =>
                    {
                        string audioOptions = audio == 0 ? "-an" : VideoAudioOptions(audio);
                        ffmpegCommandExecute(string.Format(CultureInfo.InvariantCulture,
                            "{0}{1}{2}{3} -r {4} {5}{8} -t {6:c}{9} -y \"{7}\"",
                            input, codec, videoFilter, RateOptions(video, clipSizeLimit, Quality, codec), videoFramerate, audioOptions, duration, temporary, outputSeek, ShareableMuxerOptions),
                            titleFile == null ? null : staging);
                        if (audio != 0 && clip.Loudness != null)
                            ClipLoudness.ValidateEncodedPeak(temporary, audioTracks, clip.Loudness.Ceiling, Cancellation);
                    }, Cancellation));
                if (clip.Encode)
                {
                    if (clip.Loudness != null && !rendered.Mode.Contains(UiText.Get("loudness normalization requires encoding")))
                        rendered.WithMode(rendered.Mode + " · " + UiText.Get("loudness normalization requires encoding"));
                    Publish(results, rendered);
                }
                FinishStage();
            }
            if (merge.Count > 0)
            {
                Cancellation.ThrowIfCancellationRequested();
                BeginStage(merge.Sum(ClipSeconds));
                string destination = plan.Merged;
                string fallback = null;
                if (fast != null)
                {
                    var sources = merge.Select(clip => renderedPaths[clip]).ToList();
                    if (merge.Any(clip => clip.Crop != null)) fallback = "crop requires merging at the preset resolution";
                    else if (maxBytes > 0) fallback = "size cap requires encoding";
                    else
                    {
                        try
                        {
                            Publish(results, fast.Merge(sources, destination, CanOverwrite(destination)));
                            FinishStage();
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
                bool includeAudio = !WebM || merge.Any(clip => graphs.TryGetValue(clip, out AudioGraph graph)
                    ? graph.Outputs > 0 : clip.HasAudio);
                double seconds = 0;
                for (int i = 0; i < merge.Count; i++)
                {
                    var clip = merge[i];
                    double duration = ClipSeconds(clip);
                    seconds += duration;
                    inputs.AppendFormat("-i \"{0}\" ", renderedPaths[clip]);
                    if (normalizeMerge)
                    {
                        // Copied segments can differ in geometry, frame rate and audio layout.
                        // Both filters use the same demuxed input clock: starting each stream
                        // at its own first sample would erase a legitimate audio/video offset.
                        silence.AppendFormat(CultureInfo.InvariantCulture,
                            "[{0}:v:0]scale={1}:{2}:force_original_aspect_ratio=decrease,pad={1}:{2}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p,fps={3}:start_time=0[v{0}];",
                            i, videoWidth, videoHeight, videoFramerate);
                        streams.AppendFormat("[v{0}]", i);
                    }
                    else streams.AppendFormat("[{0}:v:0]", i);
                    if (!includeAudio) continue;
                    AudioGraph graph;
                    bool hasAudio = graphs.TryGetValue(clip, out graph) ? graph.Outputs > 0 : clip.HasAudio;
                    if (hasAudio)
                    {
                        if (normalizeMerge)
                        {
                            silence.AppendFormat(CultureInfo.InvariantCulture,
                                "[{0}:a:0]aformat=sample_rates=48000:channel_layouts=stereo,aresample=48000:async=1:first_pts=0[a{0}];", i);
                            streams.AppendFormat("[a{0}]", i);
                        }
                        else streams.AppendFormat("[{0}:a:0]", i);
                    }
                    else
                    {
                        silence.AppendFormat(CultureInfo.InvariantCulture,
                            "anullsrc=r=48000:cl=stereo,atrim=duration={0:0.000000}[silence{1}];",
                            duration, i);
                        streams.AppendFormat("[silence{0}]", i);
                    }
                }
                string concatOutput = includeAudio ? ":v=1:a=1[outv][outa]" : ":v=1:a=0[outv]";
                string maps = includeAudio ? " -map \"[outv]\" -map \"[outa]\"" : " -map \"[outv]\"";
                string sync = GetVariableFrameRateOption();
                Publish(results, WithEncoder(hwAccel, fallback, codec => VerifiedExport.WriteWithAudioTracks(
                    destination, !WebM && CanOverwrite(destination), maxBytes, seconds, videoBitrate, includeAudio ? 192 : 0, 1,
                    (temporary, video, audio) => ffmpegCommandExecute(string.Format(CultureInfo.InvariantCulture,
                        "{0}{1}{2}{3} -filter_complex \"{4}{5}concat=n={6}{7}\"{8} {9}{11} -y \"{10}\"",
                        inputs, codec, RateOptions(video, maxBytes, Quality, codec),
                        includeAudio ? (WebM || ShareableMp4 ? " " + VideoAudioOptions(audio) : " -c:a aac -b:a " + audio + "k") : " -an", silence, streams, merge.Count,
                        concatOutput, maps, sync, temporary, ShareableMuxerOptions)),
                    Cancellation)));
                FinishStage();
            }
            return results;
        }

        private string VideoAudioOptions(int audio) => (WebM ? "-ar 48000 -ac 2 -c:a libopus -b:a " : "-ac 2 -c:a aac -b:a ") +
            audio.ToString(CultureInfo.InvariantCulture) + "k" + (!WebM && ShareableMp4 ? " -ar 48000" : "");

        private ExportResult WithEncoder(bool hardware, string reason, Func<string, ExportResult> export)
        {
            if (WebM)
                return export("-c:v libvpx-vp9 -pix_fmt yuv420p -deadline good -cpu-used 4 -row-mt 1 ")
                    .WithMode("Accurate · WebM VP9 / Opus");
            string mode = reason == null ? "Accurate" : "Accurate · " + reason;
            string cpu = "-c:v " + SoftwareCodec + " " + H264EncoderProbe.EncoderOptions(SoftwareCodec) +
                (ShareableMp4 && SoftwareCodec == H264EncoderProbe.Cpu ? "-pix_fmt yuv420p " : "");
            if (!hardware)
                return export(cpu).WithMode(mode + " · " + (EncoderNotice ??
                    H264EncoderProbe.Label(SoftwareCodec)));
            if (!H264EncoderProbe.IsHardware(HardwareCodec))
                throw new InvalidOperationException("The selected hardware encoder is not supported.");
            string label = H264EncoderProbe.Label(HardwareCodec);
            try
            {
                return export("-c:v " + HardwareCodec + " " + H264EncoderProbe.EncoderOptions(HardwareCodec))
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

        private static string RateOptions(int video, long maxBytes, int? quality, string codecArguments)
        {
            if (maxBytes == 0 && quality.HasValue)
                return QualityOptions(codecArguments.Split(' ')[1], quality.Value);
            return maxBytes == 0
                ? string.Format(CultureInfo.InvariantCulture, "-b:v {0}k", video)
                : string.Format(CultureInfo.InvariantCulture, "-b:v {0}k -maxrate {0}k -bufsize {1}k", video, (long)video * 2);
        }

        internal static string QualityOptions(string codec, int quality)
        {
            if (quality < 1 || quality > 51) throw new ArgumentOutOfRangeException(nameof(quality));
            string q = quality.ToString(CultureInfo.InvariantCulture);
            switch (codec)
            {
                case "libx264":
                case "libx265":
                case "libaom-av1": return "-crf " + q;
                case "libvpx-vp9": return "-crf " + q + " -b:v 0";
                case "h264_nvenc": return "-rc vbr -cq " + q + " -b:v 0";
                case "h264_amf": return "-rc cqp -qp_i " + q + " -qp_p " + q + " -qp_b " + q;
                case "h264_qsv": return "-global_quality " + q;
                default: throw new InvalidOperationException(UiText.Get("This encoder does not support JVT's quality mode."));
            }
        }

        private double ClipSeconds(VideoClip clip)
        {
            PreviewRange range;
            if (PreviewRanges != null && PreviewRanges.TryGetValue(clip, out range)) return range.Length;
            return Math.Max(0, (clip.End - clip.Start).TotalSeconds) / (clip.Effects?.Speed ?? 1);
        }

        private void Publish(List<ExportResult> results, ExportResult result)
        {
            results.Add(result);
            OutputPublished(result);
        }

        private void BeginStage(double seconds)
        {
            stageSeconds = seconds;
            Report(0, 0);
        }

        private void FinishStage()
        {
            completedSeconds += stageSeconds;
            stageSeconds = 0;
            stageIndex++;
            Report(0, 0);
        }

        private void Report(double mediaSeconds, double speed)
        {
            double current = Math.Max(0, Math.Min(stageSeconds, mediaSeconds));
            double done = completedSeconds + current;
            OnEncodingProgress(this, new EncoderProgressEventArgs
            {
                ClipsEncoded = stageIndex, ClipsTotal = stageCount,
                CurrentClipProcess = stageSeconds > 0 ? (int)(100 * current / stageSeconds) : 0,
                Fraction = totalSeconds > 0 ? Math.Min(1, done / totalSeconds) : 0,
                Speed = speed, RemainingSeconds = speed > 0 ? Math.Max(0, totalSeconds - done) / speed : -1
            });
        }

        private string GetVariableFrameRateOption()
        {
            Cancellation.ThrowIfCancellationRequested();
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
            using (Cancellation.Register(() => TryStop(probe)))
            {
                bool hasFpsMode = false;
                string line;
                while ((line = probe.StandardOutput.ReadLine()) != null)
                    if (line.TrimStart().StartsWith("-fps_mode", StringComparison.Ordinal))
                        hasFpsMode = true;
                probe.WaitForExit();
                Cancellation.ThrowIfCancellationRequested();
                if (probe.ExitCode != 0)
                    throw new InvalidOperationException("FFmpeg could not report its supported options.");
                return hasFpsMode ? "-fps_mode vfr" : "-vsync 2";
            }
        }

        private void ffmpegCommandExecute(string command) { ffmpegCommandExecute(command, null); }

        private void ffmpegCommandExecute(string command, string directory)
        {
            Cancellation.ThrowIfCancellationRequested();
            string executable = FFmpegRuntime.GetEncoderPath();
            using (var process = new Process())
            {
                var error = new StringBuilder();
                var progress = new FfmpegProgress();
                process.StartInfo.WorkingDirectory = directory ?? Path.GetDirectoryName(executable);
                process.StartInfo.FileName = executable;
                process.StartInfo.Arguments = "-nostdin -nostats -progress pipe:1 " + command;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.OutputDataReceived += (sender, args) => progress.Line(args.Data, Report);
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
                using (Cancellation.Register(() => TryStop(process)))
                {
                    process.WaitForExit();
                    Cancellation.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0)
                        throw new FfmpegProcessException("FFmpeg exited with code " + process.ExitCode + ".\n" + error);
                }
            }
        }

        internal static void TryStop(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
        }
    }
}
