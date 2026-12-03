using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace JVTWpf
{
    internal sealed class PreviewRange
    {
        internal readonly double Start, Length;
        internal PreviewRange(double start, double length) { Start = start; Length = length; }
    }

    internal sealed class RenderedPreview
    {
        private const double PrefixLimit = 90;
        private readonly ObservableCollection<VideoClip> clips;
        private readonly ExportPreset preset;
        private readonly Dictionary<VideoClip, PreviewRange> ranges = new Dictionary<VideoClip, PreviewRange>();
        private readonly string hardware;
        private readonly bool retryOnCpu;
        private readonly string notice;
        internal readonly string Fingerprint;

        internal RenderedPreview(IEnumerable<VideoClip> selected, ExportPreset preset, string hardware, bool retryOnCpu, string notice,
            double start, double seconds, bool cut)
        {
            this.hardware = hardware; this.retryOnCpu = retryOnCpu; this.notice = notice;
            this.preset = preset;
            var input = selected.ToArray();
            if (input.Length != (cut ? 2 : 1)) throw new InvalidDataException(UiText.Get("Select a clip. A cut preview also needs the next clip."));
            if (!(start >= 0 && seconds >= .5 && seconds <= (cut ? 6 : 12)))
                throw new InvalidDataException(UiText.Get("Use a nonnegative start and 0.5–12 seconds (up to 6 seconds per side of a cut)."));
            preset.Validate();
            if ((long)preset.Width * preset.Height > 3840 * 2160 || preset.Fps > 120 || preset.Bitrate > 100000)
                throw new InvalidDataException(UiText.Get("Preview supports up to 4K, 120 FPS and 100000 kb/s. Lower the preset or use Export."));
            clips = new ObservableCollection<VideoClip>();
            for (int i = 0; i < input.Length; i++)
            {
                var clip = input[i].CopyForEditingOrExport();
                if (!File.Exists(clip.filePath)) throw new FileNotFoundException(UiText.Get("A preview source is missing."), clip.filePath);
                if (clip.Crop != null && (long)clip.Crop.OutputWidth * clip.Crop.OutputHeight > 3840 * 2160)
                    throw new InvalidDataException(UiText.Get("The crop output is too large for a bounded preview."));
                if (clip.Effects != null) clip.Effects.Validate();
                double duration = (clip.End - clip.Start).TotalSeconds / (clip.Effects?.Speed ?? 1);
                double at = cut ? (i == 0 ? Math.Max(0, duration - seconds) : 0) : start;
                double length = Math.Min(seconds, duration - at);
                if (!(length >= .08 && at + length <= PrefixLimit))
                    throw new InvalidDataException(UiText.Get("Choose a range inside the clip and within its first 90 output seconds."));
                clip.Encode = !cut;
                clip.Merge = cut;
                // Staging names are controlled and never read from user export names.
                clip.OutputName = "preview-" + (i + 1).ToString(CultureInfo.InvariantCulture) + ".mp4";
                clips.Add(clip);
                ranges.Add(clip, new PreviewRange(at, length));
            }
            Fingerprint = Measure(input, preset, hardware, retryOnCpu, notice, start, seconds, cut);
        }

        private static string Measure(VideoClip[] input, ExportPreset preset, string hardware, bool retry, string notice, double start, double seconds, bool cut)
        {
            using (var stream = new MemoryStream())
            {
                var session = EditingSession.Capture(input, null, TimeSpan.Zero, preset);
                new DataContractJsonSerializer(typeof(EditingSession)).WriteObject(stream, session);
                return Convert.ToBase64String(stream.ToArray()) + "|" + hardware + "|" + retry + "|" + notice + "|" +
                    VideoEffects.N(start) + "|" + VideoEffects.N(seconds) + "|" + cut + "|" +
                    string.Join("|", input.Select(clip =>
                    {
                        var metadata = new FileInfo(clip.filePath);
                        return metadata.Length.ToString(CultureInfo.InvariantCulture) + ":" + metadata.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
                    }));
            }
        }

        internal string Run(string folder, CancellationToken token, Action<double> progress)
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            var plan = ExportPlan.Create(clips, null, folder, DateTime.Now, null, true);
            var encoder = new FFmpegEncoder(clips)
            {
                SoftwareCodec = preset.Codec == "HEVC" ? "libx265" : "libx264",
                Quality = preset.LimitMiB == 0 ? preset.Quality : null,
                HardwareCodec = hardware,
                RetryOnCpu = retryOnCpu,
                EncoderNotice = notice,
                OutputPlan = plan, OutputFolderOverride = folder, PreviewRanges = ranges, Cancellation = token,
            };
            encoder.OnEncodingProgress += (s, e) => progress(e.Fraction);
            // Fast-copy alignment and file-size retries need complete real export ranges, not this short comparison.
            return encoder.Encode(preset.Width, preset.Height, preset.Bitrate, preset.Fps, hardware != null, 0, false).Single().Path;
        }

        internal static string CreateFolder()
        {
            string root = Path.Combine(Path.GetTempPath(), "JVT-rendered-previews");
            Directory.CreateDirectory(root);
            if (new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException(UiText.Get("The preview staging folder is redirected."));
            foreach (var old in Directory.EnumerateDirectories(root).Take(100))
            {
                Guid id;
                if (Guid.TryParseExact(Path.GetFileName(old), "N", out id))
                    try
                    {
                        var info = new DirectoryInfo(old);
                        if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2) &&
                            File.Exists(Path.Combine(old, ".jvt-preview")))
                            Clean(old);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            }
            string created = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(created);
            File.WriteAllText(Path.Combine(created, ".jvt-preview"), "JVT rendered preview");
            return created;
        }

        internal static void Clean(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
