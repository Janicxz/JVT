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
    internal sealed class AudioTrackMix
    {
        [DataMember] public int Stream { get; set; }
        [DataMember] public bool Muted { get; set; }
        [DataMember] public bool Solo { get; set; }
        [DataMember] public int GainDb { get; set; }
    }

    [DataContract]
    internal sealed class AudioMix
    {
        [DataMember] public List<AudioTrackMix> Tracks { get; set; }
        [DataMember] public bool Separate { get; set; }
        [DataMember] public bool LimitPeaks { get; set; }
        [DataMember(EmitDefaultValue = false)] public List<AudioRedaction> Redactions { get; set; }
        internal bool HasRedactions => Redactions?.Count > 0;


        internal void Validate()
        {
            if (Tracks == null || Tracks.Count > 128 ||
                Tracks.Any(track => track == null || track.Stream < 0 || track.GainDb < -24 || track.GainDb > 12) ||
                Tracks.Select(track => track.Stream).Distinct().Count() != Tracks.Count)
                throw new InvalidDataException("A clip has invalid audio mixer settings.");
            AudioRedaction.Validate(Redactions);
            if (HasRedactions && Redactions.Any(r => !Tracks.Any(t => t.Stream == r.Stream)))
                throw new InvalidDataException(UiText.Get("A redacted audio track is missing. Review the audio mixer before exporting."));

        }

        internal AudioTrackMix[] Active(IEnumerable<AudioStream> available)
        {
            Validate();
            bool solo = Tracks.Any(track => track.Solo && !track.Muted);
            var active = Tracks.Where(track => !track.Muted && (!solo || track.Solo))
                .OrderBy(track => track.Stream).ToArray();
            var streams = new HashSet<int>(available.Select(track => track.Index));
            if (active.Any(track => !streams.Contains(track.Stream)))
                throw new InvalidDataException("An enabled audio track is missing. Open Audio mixer and review the tracks.");
            if (HasRedactions && Redactions.Any(r => !streams.Contains(r.Stream)))
                throw new InvalidDataException(UiText.Get("A redacted audio track is missing. Review the audio mixer before exporting."));
            return active;
        }
    }

    [DataContract]
    internal sealed class AudioStream
    {
        [DataMember(Name = "index")] public int Index { get; set; }
        [DataMember(Name = "channels")] public int Channels { get; set; }
        [DataMember(Name = "tags")] public AudioStreamTags Tags { get; set; }

        internal string Label
        {
            get
            {
                string name = Tags?.Title ?? Tags?.UpperTitle;
                if (string.IsNullOrWhiteSpace(name) && !string.Equals(Tags?.Handler, "SoundHandler", StringComparison.OrdinalIgnoreCase))
                    name = Tags?.Handler;
                if (string.IsNullOrWhiteSpace(name)) name = UiText.Format("Audio stream {0}", Index);
                if (name.Length > 90) name = name.Substring(0, 90);
                return name;
            }
        }
        internal string Layout
        {
            get { return Channels == 1 ? "Mono" : Channels == 2 ? "Stereo" : Channels > 0 ? UiText.Format("{0} channels", Channels) : UiText.Get("Unknown"); }
        }
    }

    [DataContract]
    internal sealed class AudioStreamTags
    {
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "TITLE")] public string UpperTitle { get; set; }
        [DataMember(Name = "handler_name")] public string Handler { get; set; }
    }

    internal sealed class AudioGraph
    {
        internal readonly string Filters;
        internal readonly int Outputs;
        private readonly string labels;

        private AudioGraph(string filters, int outputs, string labels = "mixout")
        {
            Filters = filters;
            Outputs = outputs;
            this.labels = labels;
        }

        internal string Arguments
        {
            get
            {
                if (Outputs == 0) return "";
                return " -filter_complex \"" + Filters + "\" " +
                    string.Concat(Enumerable.Range(0, Outputs).Select(i => "-map \"[" + labels + i + "]\" "));
            }
        }

        internal AudioGraph WithFilter(string filter)
        {
            if (Outputs == 0) return this;
            var stages = Enumerable.Range(0, Outputs).Select(i =>
                "[" + labels + i + "]" + filter + "[effectout" + i + "]");
            return new AudioGraph(Filters + ";" + string.Join(";", stages), Outputs, "effectout");
        }

        internal AudioGraph WithFilters(Func<int, string> filter)
        {
            if (Outputs == 0) return this;
            var stages = Enumerable.Range(0, Outputs).Select(i =>
                "[" + labels + i + "]" + filter(i) + "[loudout" + i + "]");
            return new AudioGraph(Filters + ";" + string.Join(";", stages), Outputs, "loudout");
        }

        internal string AnalysisArguments(int track)
        {
            var stages = Enumerable.Range(0, Outputs).Select(i => "[" + labels + i + "]" +
                (i == track ? "loudnorm=print_format=json[measure]" : "anullsink"));
            return " -filter_complex \"" + Filters + ";" + string.Join(";", stages) + "\" -map \"[measure]\" ";
        }

        internal static AudioGraph Legacy(AudioStream[] streams, int volume, bool merge)
        {
            if (streams.Length == 0) return new AudioGraph("", 0);
            string gain = VideoEffects.N(volume / 100.0);
            if (merge && streams.Length > 1)
                return new AudioGraph("[0:" + streams[0].Index + "]volume=" + gain +
                    "[a1];[0:" + streams[1].Index + "][a1]amerge=inputs=2[mixout0]", 1);
            var primary = streams.OrderByDescending(s => s.Channels).First();
            return new AudioGraph("[0:" + primary.Index + "]volume=" + gain + "[mixout0]", 1);
        }

        internal static AudioGraph Create(AudioTrackMix[] tracks, bool separate, bool limiter) =>
            Create(tracks, separate, limiter, null, TimeSpan.Zero);

        internal static AudioGraph Create(AudioTrackMix[] tracks, bool separate, bool limiter,
            IReadOnlyCollection<AudioRedaction> redactions, TimeSpan sourceOffset)
        {
            if (tracks.Length == 0) return new AudioGraph("", 0);
            string limit = limiter ? ",alimiter=limit=0.90:level=0:latency=1" : "";
            var filters = new List<string>();
            for (int i = 0; i < tracks.Length; i++)
            {
                string index = i.ToString(CultureInfo.InvariantCulture);
                var input = string.Format(CultureInfo.InvariantCulture, "[0:{0}]aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo,volume={1}dB",
                    tracks[i].Stream, tracks[i].GainDb);
                input += AudioRedaction.Filter(redactions, tracks[i].Stream, sourceOffset);
                filters.Add(input + (separate || tracks.Length == 1 ? limit + "[mixout" + index + "]" : "[track" + index + "]"));
            }
            if (!separate && tracks.Length > 1)
            {
                string inputs = string.Concat(Enumerable.Range(0, tracks.Length).Select(i => "[track" + i + "]"));
                filters.Add(inputs + "amix=inputs=" + tracks.Length.ToString(CultureInfo.InvariantCulture) +
                    ":duration=longest:dropout_transition=0:normalize=0" + limit + "[mixout0]");
            }
            return new AudioGraph(string.Join(";", filters), separate ? tracks.Length : 1);
        }
    }

    internal static class AudioMixer
    {
        [DataContract]
        private sealed class ProbeResponse
        {
            [DataMember(Name = "streams")] public AudioStream[] Streams { get; set; }
        }

        internal static AudioStream[] Probe(string path, CancellationToken token)
        {
            var probe = Path.Combine(Path.GetDirectoryName(FFmpegRuntime.GetEncoderPath()), "ffprobe.exe");
            if (!File.Exists(probe)) throw new FileNotFoundException("Put ffprobe.exe beside ffmpeg.exe to inspect audio tracks.");
            if (!File.Exists(path)) throw new FileNotFoundException("The recording is missing. Relink it before opening the mixer.");
            var json = Run(probe, "-v error -select_streams a -show_entries stream=index,channels:stream_tags=title,TITLE,handler_name -of json " +
                Quote(path), 512 * 1024, token);
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var response = (ProbeResponse)new DataContractJsonSerializer(typeof(ProbeResponse)).ReadObject(stream);
                if (response?.Streams == null || response.Streams.Length > 128)
                    throw new InvalidDataException("Couldn't read the recording's audio streams (maximum 128).");
                return response.Streams.OrderBy(track => track.Index).ToArray();
            }
        }

        internal static byte[] RenderPreview(VideoClip clip, AudioMix mix, AudioStream[] available, int? audition, CancellationToken token) =>
            RenderPreview(clip, mix, available, audition, clip.Start, token);

        internal static byte[] RenderPreview(VideoClip clip, AudioMix mix, AudioStream[] available, int? audition, TimeSpan start, CancellationToken token)
        {
            var tracks = mix.Active(available);
            if (audition.HasValue) tracks = tracks.Where(track => track.Stream == audition.Value).ToArray();
            if (tracks.Length == 0) throw new InvalidDataException("No enabled audio to preview.");
            var graph = AudioGraph.Create(tracks, false, mix.LimitPeaks, mix.Redactions, start);
            const int previewSeconds = 8;
            double seconds = Math.Min(previewSeconds, (clip.End - start).TotalSeconds);
            if (seconds <= 0) throw new InvalidDataException("Choose a clip with a valid start and end.");
            string temporary = Path.Combine(Path.GetTempPath(), "jvt-audio-" + Guid.NewGuid().ToString("N") + ".wav");
            using (new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) { }
            try
            {
                var exe = FFmpegRuntime.GetEncoderPath();
                Run(exe, string.Format(CultureInfo.InvariantCulture,
                    "-nostdin -v error -ss {0:0.000000} -i {1}{2} -t {3:0.000000} -vn -ac 2 -ar 48000 -c:a pcm_s16le -y {4}",
                    start.TotalSeconds, Quote(clip.filePath), graph.Arguments, seconds, Quote(temporary)), 32768, token);
                return File.ReadAllBytes(temporary);
            }
            finally { File.Delete(temporary); }
        }

        private static string Quote(string text) { return "\"" + text + "\""; }

        private static string Run(string program, string args, int limit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = program, Arguments = args, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            }))
            {
                var output = ReadBounded(process.StandardOutput, limit);
                var error = ReadBounded(process.StandardError, 4096);
                using (token.Register(() => TryKill(process)))
                {
                    if (!process.WaitForExit(20000))
                    {
                        TryKill(process);
                        throw new IOException("Timed out reading or previewing the recording's audio.");
                    }
                    token.ThrowIfCancellationRequested();
                    var message = error.GetAwaiter().GetResult();
                    var result = output.GetAwaiter().GetResult();
                    if (process.ExitCode != 0)
                        throw new InvalidDataException("FFmpeg could not read or mix the audio. " + message);
                    return result;
                }
            }
        }

        private static void TryKill(Process process)
        {
            try { process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
        }

        private static async Task<string> ReadBounded(StreamReader source, int limit)
        {
            var text = new StringBuilder();
            var buffer = new char[4096];
            int count;
            while ((count = await source.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                if (text.Length < limit) text.Append(buffer, 0, Math.Min(limit - text.Length, count));
            return text.ToString();
        }
    }
}
