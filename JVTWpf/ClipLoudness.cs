using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    [DataContract]
    internal sealed class ClipLoudness
    {
        [DataMember] public double Target { get; set; }
        [DataMember] public double Ceiling { get; set; }
        [DataMember] public double[] Gains { get; set; }
        [DataMember] public string SourceKey { get; set; }

        internal void Validate()
        {
            ValidateTargets(Target, Ceiling);
            if (string.IsNullOrEmpty(SourceKey) || Gains == null || Gains.Length == 0 || Gains.Length > 16 ||
                Gains.Any(gain => !(gain >= -100 && gain <= 30)))
                throw new InvalidDataException(UiText.Get("Invalid saved loudness settings."));
        }

        internal static void ValidateTargets(double target, double ceiling)
        {
            if (!(target >= -30 && target <= -10) || !(ceiling >= -9 && ceiling <= -1))
                throw new InvalidDataException(UiText.Get("Use a target from −30 to −10 LUFS and a ceiling from −9 to −1 dBTP."));
        }

        internal static string Key(VideoClip clip)
        {
            var info = new FileInfo(clip.filePath);
            var effects = clip.Effects;
            var mix = clip.CustomAudio;
            var parts = new List<string> { clip.filePath, info.Length.ToString(CultureInfo.InvariantCulture),
                info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture), clip.Start.Ticks.ToString(CultureInfo.InvariantCulture),
                clip.End.Ticks.ToString(CultureInfo.InvariantCulture), VideoEffects.N(effects?.Speed ?? 1),
                VideoEffects.N(effects?.AudioIn ?? 0), VideoEffects.N(effects?.AudioOut ?? 0) };
            if (mix == null) { parts.Add(clip.Volume.ToString(CultureInfo.InvariantCulture)); parts.Add(clip.MergeAudioTracks.ToString()); }
            else
            {
                parts.Add(mix.Separate.ToString()); parts.Add(mix.LimitPeaks.ToString());
                foreach (var t in mix.Tracks.OrderBy(track => track.Stream))
                    parts.Add(t.Stream + ":" + t.GainDb + ":" + t.Muted + ":" + t.Solo);
                if (mix.HasRedactions)
                    foreach (var range in mix.Redactions.OrderBy(r => r.Stream).ThenBy(r => r.From))
                        parts.Add(string.Format(CultureInfo.InvariantCulture, "redact:{0}:{1}:{2}:{3}",
                            range.Stream, range.From, range.To, range.Bleep));
            }
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", parts))));
        }

        internal static AudioGraph IntendedGraph(VideoClip clip, AudioStream[] streams)
        {
            var graph = clip.CustomAudio != null
                ? AudioGraph.Create(clip.CustomAudio.Active(streams), clip.CustomAudio.Separate, clip.CustomAudio.LimitPeaks, clip.CustomAudio.Redactions, clip.Start)
                : AudioGraph.Legacy(streams, clip.Volume, clip.MergeAudioTracks);
            double sourceSeconds = (clip.End - clip.Start).TotalSeconds;
            string filter = clip.Effects?.AudioFilter(sourceSeconds) ?? "atrim=duration=" + VideoEffects.N(sourceSeconds) + ",asetpts=PTS-STARTPTS";
            return graph.WithFilter(filter + ",aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo");
        }

        internal static AudioGraph ExportGraph(VideoClip clip, AudioStream[] streams)
        {
            var setting = clip.Loudness;
            setting.Validate();
            var graph = IntendedGraph(clip, streams);
            if (setting.SourceKey != Key(clip) || graph.Outputs != setting.Gains.Length)
                throw new InvalidDataException(UiText.Get("Audio or the clip range changed. Re-analyze loudness or clear its saved adjustment."));
            return graph.WithFilters(i => "volume=" + VideoEffects.N(setting.Gains[i]) + "dB");
        }

        internal sealed class Result
        {
            public string Name { get; set; }
            public string Track { get; set; }
            public string Integrated { get; set; }
            public string TruePeak { get; set; }
            public string Gain { get; set; }
            public string Estimated { get; set; }
            public string Status { get; set; }
        }

        [DataContract]
        private sealed class Meter
        {
            [DataMember(Name = "input_i")] public string Integrated { get; set; }
            [DataMember(Name = "input_tp")] public string Peak { get; set; }
        }

        internal static ClipLoudness Analyze(VideoClip clip, double target, double ceiling, List<Result> rows, CancellationToken token) =>
            AnalyzeCore(clip, target, ceiling, rows, token, false);

        internal static ClipLoudness AnalyzeForReel(VideoClip clip, double target, double ceiling, List<Result> rows, CancellationToken token) =>
            AnalyzeCore(clip, target, ceiling, rows, token, true);

        private static ClipLoudness AnalyzeCore(VideoClip clip, double target, double ceiling, List<Result> rows, CancellationToken token, bool reel)
        {
            ValidateTargets(target, ceiling);
            token.ThrowIfCancellationRequested();
            string key = Key(clip);
            var streams = AudioMixer.Probe(clip.filePath, token);
            var graph = IntendedGraph(clip, streams);
            if (reel && clip.Loudness != null && clip.Loudness.SourceKey != key)
                rows.Add(new Result { Name = clip.OutputName, Status = UiText.Get("Saved gain is out of date. Review the new estimate or clear the saved gain.") });
            if (reel && graph.Outputs > 1)
            {
                rows.Add(new Result { Name = clip.OutputName, Status = UiText.Get("Reels use one audio track. Choose Mix in Audio mixer first.") });
                return null;
            }
            double duration = (clip.End - clip.Start).TotalSeconds / (clip.Effects?.Speed ?? 1);
            if (graph.Outputs == 0 || duration < 0.4 || graph.Outputs > 16)
            {
                rows.Add(new Result { Name = clip.OutputName, Status = UiText.Get(graph.Outputs == 0
                    ? "No enabled audio." : duration < 0.4 ? "Too short for integrated loudness (minimum 0.4 s)." : "Analyze at most 16 enabled output tracks.") });
                return null;
            }

            var gains = new double[graph.Outputs];
            bool measuredAny = false;
            for (int i = 0; i < gains.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var row = new Result { Name = clip.OutputName, Track = graph.Outputs == 1
                    ? UiText.Get("Output mix") : UiText.Format("Output track {0}", i + 1) };
                rows.Add(row);
                string filters = graph.AnalysisArguments(i);
                string output = MeasureOutput("-ss " + VideoEffects.N(clip.Start.TotalSeconds) + " -t " + VideoEffects.N((clip.End - clip.Start).TotalSeconds) + " -i \"" + clip.filePath + "\" " + filters, token);
                double lufs, peak;
                if (!TryMeasurement(output, out lufs, out peak))
                {
                    row.Status = UiText.Get("Silent, gated out, or too little usable audio.");
                    continue;
                }
                double requested = Math.Min(30, target - lufs);
                // Leave headroom for AAC overshoot. Gain is limited instead of adding
                // compression; depending on crest factor the target may not be reachable.
                double safe = ceiling - 1.5 - peak;
                double gain = Math.Max(-100, Math.Min(requested, safe));
                gains[i] = gain;
                measuredAny = true;
                row.Integrated = UiText.Format("{0:0.0}", lufs);
                row.TruePeak = UiText.Format("{0:0.0}", peak);
                row.Gain = UiText.Format("{0:+0.0;-0.0;0.0}", gain);
                row.Estimated = UiText.Format("{0:0.0}", lufs + gain);
                row.Status = safe < requested ? UiText.Get("Peak ceiling limits gain.") : UiText.Get("Ready");
            }
            if (key != Key(clip)) throw new InvalidDataException(UiText.Get("The recording changed during analysis. Try again."));
            return measuredAny ? new ClipLoudness { SourceKey = key, Target = target, Ceiling = ceiling, Gains = gains } : null;
        }

        internal static void ValidateEncodedPeak(string path, int tracks, double ceiling, CancellationToken token)
        {
            for (int i = 0; i < tracks; i++)
            {
                string log = MeasureOutput("-i \"" + path + "\" -map 0:a:" + i.ToString(CultureInfo.InvariantCulture) +
                    " -af loudnorm=print_format=json", token);
                var meter = ParseMeter(log);
                double peak;
                if (meter != null && double.TryParse(meter.Peak, NumberStyles.Float, CultureInfo.InvariantCulture, out peak) &&
                    peak <= ceiling + 0.015) continue; // loudnorm reports two decimal places.
                if (meter?.Peak == "-inf") continue;
                throw new InvalidDataException(UiText.Get("Encoded audio exceeded the true-peak ceiling or could not be measured. No file was published."));
            }
        }

        private static Meter ParseMeter(string text)
        {
            int open = text.LastIndexOf('{'), close = text.LastIndexOf('}');
            if (open < 0 || close <= open) return null;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text.Substring(open, close - open + 1))))
                return (Meter)new DataContractJsonSerializer(typeof(Meter)).ReadObject(stream);
        }

        internal static bool TryMeasurement(string text, out double integrated, out double peak)
        {
            integrated = peak = 0;
            var meter = ParseMeter(text);
            return meter != null &&
                double.TryParse(meter.Integrated, NumberStyles.Float, CultureInfo.InvariantCulture, out integrated) &&
                double.TryParse(meter.Peak, NumberStyles.Float, CultureInfo.InvariantCulture, out peak) &&
                !double.IsInfinity(integrated) && !double.IsInfinity(peak) && !double.IsNaN(peak) && integrated > -70;
        }

        internal static string MeasureOutput(string args, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = FFmpegRuntime.GetEncoderPath(), Arguments = "-nostdin -hide_banner -nostats -v info " + args + " -f null -",
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true
            }))
            using (token.Register(() => { try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { } }))
            {
                var log = ReadTail(process.StandardError);
                if (!process.WaitForExit(120000))
                {
                    try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                    throw new IOException(UiText.Get("Loudness analysis timed out."));
                }
                token.ThrowIfCancellationRequested();
                var result = log.GetAwaiter().GetResult();
                if (process.ExitCode != 0) throw new InvalidDataException(UiText.Get("FFmpeg could not measure this audio.") + " " + result);
                return result;
            }
        }

        private static async Task<string> ReadTail(StreamReader input)
        {
            var text = new StringBuilder();
            var buffer = new char[2048];
            int count;
            while ((count = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
            {
                text.Append(buffer, 0, count);
                if (text.Length > 12000) text.Remove(0, text.Length - 12000);
            }
            return text.ToString();
        }
    }
}
