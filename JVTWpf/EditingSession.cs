using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace JVTWpf
{
    [DataContract]
    internal sealed class SessionClip
    {
        [DataMember] public string Source { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public long StartTicks { get; set; }
        [DataMember] public long EndTicks { get; set; }
        [DataMember] public int Volume { get; set; }
        [DataMember] public int Bitrate { get; set; }
        [DataMember] public bool Encode { get; set; }
        [DataMember] public bool Merge { get; set; }
        [DataMember] public bool HasAudio { get; set; }
        [DataMember] public bool MultiTrackAudio { get; set; }
        [DataMember] public bool MergeAudio { get; set; }
        [DataMember] public string InputCodec { get; set; }
        [DataMember(EmitDefaultValue = false)] public AudioMix CustomAudio { get; set; }
        [DataMember(EmitDefaultValue = false)] public ClipLoudness Loudness { get; set; }
        [DataMember(EmitDefaultValue = false)] public VideoCrop Crop { get; set; }
        [DataMember(EmitDefaultValue = false)] public VideoEffects Effects { get; set; }

        internal static SessionClip FromClip(VideoClip clip)
        {
            return new SessionClip
            {
                Source = System.IO.Path.GetFullPath(clip.filePath),
                Name = clip.OutputName,
                StartTicks = clip.Start.Ticks, EndTicks = clip.End.Ticks, Volume = clip.Volume,
                Bitrate = clip.bitRate, Encode = clip.Encode, Merge = clip.Merge,
                HasAudio = clip.HasAudio, MultiTrackAudio = clip.MultiTrackAudio, MergeAudio = clip.MergeAudioTracks,
                InputCodec = clip.inputFileCodec, CustomAudio = clip.CustomAudio, Loudness = clip.Loudness, Crop = clip.Crop, Effects = clip.Effects
            };
        }

        internal void Validate()
        {
            if (!IsLocalSource(Source) || string.IsNullOrWhiteSpace(Name) || Name != Path.GetFileName(Name) ||
                Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                StartTicks < 0 || EndTicks <= StartTicks ||
                Volume < 0 || Volume > 250 || Bitrate < 0 || Bitrate > 250000)
                throw new InvalidDataException("The session contains an invalid source path, filename, range or clip setting.");
            CustomAudio?.Validate();
            Loudness?.Validate();
            Crop?.Validate();
            Effects?.Validate();
        }

        internal static bool IsLocalSource(string path)
        {
            return path != null && path.Length >= 4 && char.IsLetter(path[0]) &&
                path[1] == ':' && (path[2] == '\\' || path[2] == '/') &&
                path.IndexOf(':', 2) < 0 && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }

        internal VideoClip ToClip()
        {
            return new VideoClip { filePath = Source, OutputName = Name, Start = TimeSpan.FromTicks(StartTicks),
                End = TimeSpan.FromTicks(EndTicks), Length = TimeSpan.FromTicks(EndTicks - StartTicks), Volume = Volume,
                bitRate = Bitrate, Encode = Encode, Merge = Merge, HasAudio = HasAudio, MultiTrackAudio = MultiTrackAudio,
                MergeAudioTracks = MergeAudio, CustomAudio = CustomAudio, Loudness = Loudness, Crop = Crop, Effects = Effects, inputFileCodec = InputCodec ?? "", forceOverwrite = false };
        }
    }

    [DataContract]
    internal sealed class EditingSession
    {
        private const long MaximumBytes = 4 * 1024 * 1024;
        [DataMember] public int Version { get; set; }
        [DataMember] public List<SessionClip> Clips { get; set; }
        [DataMember] public SessionClip Selection { get; set; }
        [DataMember] public long PlayheadTicks { get; set; }
        [DataMember] public ExportPreset Preset { get; set; }
        [DataMember(EmitDefaultValue = false)] public List<string> ProjectSources { get; set; }

        internal static string RecoveryPath
        {
            get { return Path.Combine(AppPaths.Settings, "recovery.jvt.json"); }
        }

        internal static EditingSession Capture(IEnumerable<VideoClip> queue, VideoClip selection, TimeSpan position, ExportPreset preset)
        {
            var clips = queue.Select(SessionClip.FromClip).ToList();
            bool redacted = clips.Any(c => c.CustomAudio?.HasRedactions == true) || selection?.CustomAudio?.HasRedactions == true;
            return new EditingSession { Version = redacted ? 2 : 1, Clips = clips,
                Selection = selection == null ? null : SessionClip.FromClip(selection),
                PlayheadTicks = Math.Max(0, position.Ticks), Preset = preset };
        }

        internal void Validate()
        {
            if (Version != 1 && Version != 2) throw new InvalidDataException("This JVT session version is not supported.");
            if (Clips == null || Clips.Count > 2000 || Clips.Any(clip => clip == null) || PlayheadTicks < 0 || Preset == null)
                throw new InvalidDataException("The session is incomplete or too large.");
            if (ProjectSources != null && (ProjectSources.Count > 2000 ||
                ProjectSources.Any(path => !SessionClip.IsLocalSource(path))))
                throw new InvalidDataException("This session contains invalid project media references.");
            foreach (var clip in Clips) clip.Validate();
            if (Selection != null) Selection.Validate();
            Preset.Validate();
            if (!ExportPresets.Defaults().Items.Any(item => item.Name == Preset.Name))
                throw new InvalidDataException("The session refers to an unknown export preset.");
        }

        internal static EditingSession Load(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length == 0 || stream.Length > MaximumBytes)
                        throw new InvalidDataException("The session is empty or over 4 MB.");
                    var result = (EditingSession)new DataContractJsonSerializer(typeof(EditingSession)).ReadObject(stream);
                    if (result == null) throw new InvalidDataException("This is not a JVT session.");
                    result.Validate();
                    return result;
                }
            }
            catch (Exception ex) when (ex is SerializationException || ex is System.Xml.XmlException ||
                ex is ArgumentException || ex is OverflowException)
            { throw new InvalidDataException("This is not a readable JVT session.", ex); }
        }

        internal void Save(string path)
        {
            Validate();
            path = Path.GetFullPath(path);
            if (AllClips().Select(clip => clip.Source).Concat(ProjectSources ?? new List<string>())
                .Any(source => string.Equals(Path.GetFullPath(source), path, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("A session file cannot replace an original recording.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = File.Create(temp))
                {
                    new DataContractJsonSerializer(typeof(EditingSession)).WriteObject(file, this);
                    if (file.Length > MaximumBytes) throw new InvalidDataException("The session is over 4 MB.");
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal IEnumerable<SessionClip> AllClips()
        {
            return Selection == null ? Clips : Clips.Concat(new[] { Selection });
        }

        internal static string[] Missing(IEnumerable<string> paths)
        {
            return paths.Where(path => !string.IsNullOrWhiteSpace(path) && !File.Exists(path))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal static void ValidateRelink(string newPath)
        {
            if (!SessionClip.IsLocalSource(newPath) || !RecentRecordings.Supported(newPath) || !File.Exists(newPath))
                throw new InvalidDataException("Choose a supported local recording file.");
        }
    }
}
