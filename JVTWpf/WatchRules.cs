using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading;

namespace JVTWpf
{
    [DataContract]
    internal sealed class WatchRule
    {
        internal const string Queue = "Queue full recording", Remux = "Remux to MP4", Convert = "Convert with preset";
        [DataMember] public Guid Id { get; set; }
        [DataMember] public string Source { get; set; }
        [DataMember] public string Pattern { get; set; }
        [DataMember] public string Destination { get; set; }
        [DataMember] public string Action { get; set; }
        [DataMember] public string Preset { get; set; }
        [DataMember] public bool Enabled { get; set; }

        public string FolderLabel { get { return Source; } }
        public string ActionLabel { get { return UiText.Get(Action); } }
        public string PresetLabel { get { return Action == Convert ? UiText.Get(Preset) : "—"; } }
        public string StateLabel { get { return UiText.Get(Enabled ? "Enabled" : "Disabled"); } }
        internal WatchRule Copy() { return (WatchRule)MemberwiseClone(); }

        internal bool Matches(string path)
        {
            return Regex.IsMatch(Path.GetFileName(path), "\\A" + Regex.Escape(Pattern).Replace("\\*", ".*").Replace("\\?", ".") + "\\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
    }

    [DataContract]
    internal sealed class WatchEntry
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public Guid RuleId { get; set; }
        [DataMember] public string Path { get; set; }
        [DataMember] public long Bytes { get; set; }
        [DataMember] public long ChangedTicks { get; set; }
        [DataMember] public DateTime TimeUtc { get; set; }
        [DataMember] public string State { get; set; }
        [DataMember(EmitDefaultValue=false)] public string Output { get; set; }
        [DataMember(EmitDefaultValue=false)] public string PreviousOutput { get; set; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public string TimeLabel { get { return UiText.Format("{0:g}", TimeUtc.ToLocalTime()); } }
        public string StateLabel { get { return UiText.Get(State); } }
        internal string Identity { get { return WatchRules.Key(Path, Bytes, ChangedTicks); } }
        internal WatchEntry Copy() { return (WatchEntry)MemberwiseClone(); }
    }

    [DataContract]
    internal sealed class WatchRules
    {
        internal const int MaximumRules = 16, MaximumEntries = 3000, MaximumScan = 2500;
        [DataMember] internal int Version = 1;
        [DataMember] internal bool Running;
        [DataMember] internal List<WatchRule> Rules = new List<WatchRule>();
        [DataMember] internal List<WatchEntry> Entries = new List<WatchEntry>();
        internal static string DefaultPath { get { return Path.Combine(AppPaths.Settings, "watch-rules.json"); } }
        internal WatchRules Copy() { return new WatchRules { Running = Running, Rules = Rules.Select(row => row.Copy()).ToList(),
            Entries = Entries.Select(row => row.Copy()).ToList() }; }

        internal static WatchRules Load(string path)
        {
            if (!File.Exists(path)) return new WatchRules();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("Watch rules file exceeds its limit.");
                var data = (WatchRules)new DataContractJsonSerializer(typeof(WatchRules)).ReadObject(stream);
                if (data == null || data.Version != 1 || data.Rules == null || data.Entries == null ||
                    data.Rules.Count > MaximumRules || data.Entries.Count > MaximumEntries ||
                    data.Rules.Any(row => row == null) || data.Rules.Select(row => row.Id).Distinct().Count() != data.Rules.Count ||
                    data.Entries.Any(row => row == null || !LocalPath(row.Path) || row.Bytes <= 0 ||
                        row.State == null || row.State.Length > 40))
                    throw new InvalidDataException("Unrecognized watch rule configuration.");
                data.Validate();
                foreach (var item in data.Entries.Where(row => row.State == "Scheduled"))
                    item.State = "Interrupted";
                return data;
            }
        }

        internal void Save(string path)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(WatchRules)).WriteObject(file, this);
                    if (file.Length > 8 * 1024 * 1024) throw new InvalidDataException("Watch rules file exceeds its limit.");
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Validate()
        {
            if (Rules.Count > MaximumRules) throw Bad("At most 16 watch rules can be saved.");
            foreach (var rule in Rules)
            {
                if (rule.Id == Guid.Empty || !LocalPath(rule.Source))
                    throw Bad("Choose an input folder on a local drive.");
                if (string.IsNullOrWhiteSpace(rule.Pattern) || rule.Pattern.Length > 80 ||
                    rule.Pattern.Any(c => char.IsControl(c) || "<>:|/\\\"".IndexOf(c) >= 0))
                    throw Bad("Enter a filename pattern such as *.mp4 or replay_*.mkv.");
                if (rule.Action != WatchRule.Queue && rule.Action != WatchRule.Remux && rule.Action != WatchRule.Convert)
                    throw Bad("Choose a supported watch action.");
                if (rule.Action == WatchRule.Convert && !ExportPresets.Defaults().Items.Any(row => row.Name == rule.Preset))
                    throw Bad("Choose a valid export preset.");
                if (rule.Action != WatchRule.Queue && (!LocalPath(rule.Destination) ||
                    Rules.Any(other => Under(other.Source, rule.Destination))))
                    throw Bad("Output folders cannot contain any watched input folder.");
                if (Under(rule.Source, AppPaths.Output)) throw Bad("JVT's export folder cannot be watched.");
            }
        }

        private static InvalidDataException Bad(string message) { return new InvalidDataException(UiText.Get(message)); }

        internal static bool LocalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length < 3 || path.Length > 1024 || !char.IsLetter(path[0]) ||
                path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0) return false;
            try { return string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException) { return false; }
        }

        internal static bool Under(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            var normalized = folder.TrimEnd('\\', '/');
            return string.Equals(path.TrimEnd('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(normalized + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool SafeAncestors(string path)
        {
            if (!LocalPath(path)) return false;
            try
            {
                for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                    if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            { return false; }
        }

        internal bool IsOutput(string path)
        {
            return Under(path, AppPaths.Output) || Rules.Any(rule => rule.Action != WatchRule.Queue && Under(path, rule.Destination));
        }

        internal List<WatchEntry> Candidates(WatchRule preview, CancellationToken token)
        {
            var result = new List<WatchEntry>();
            var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var prior = new HashSet<string>(Entries.Select(row => row.Identity), StringComparer.OrdinalIgnoreCase);
            int inspected = 0;
            IEnumerable<WatchRule> source = preview == null ? Rules.Where(rule => rule.Enabled) : new[] { preview };
            foreach (var rule in source)
            {
                if (inspected >= MaximumScan) break;
                if (!SafeAncestors(rule.Source) || !Directory.Exists(rule.Source)) continue;
                try
                {
                    foreach (var path in Directory.EnumerateFiles(rule.Source))
                    {
                        token.ThrowIfCancellationRequested();
                        if (++inspected > MaximumScan || result.Count >= 100) break;
                        if (chosen.Contains(path) || IsOutput(path) || !RecentRecordings.Supported(path) ||
                            Path.GetFileName(path).StartsWith(".jvt-", StringComparison.OrdinalIgnoreCase) ||
                            !rule.Matches(path)) continue;
                        var candidate = Inspect(path, rule.Id);
                        if (candidate == null || (preview == null && prior.Contains(candidate.Identity))) continue;
                        chosen.Add(path);
                        candidate.State = prior.Contains(candidate.Identity) ? "Already logged" : "Dry run";
                        result.Add(candidate);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RegexMatchTimeoutException) { }
            }
            return result;
        }

        internal static WatchEntry Inspect(string path, Guid ruleId)
        {
            if (!LocalPath(path) || !RecentRecordings.Ready(path)) return null;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                return new WatchEntry { Id = Guid.NewGuid(), RuleId = ruleId, Path = path, Bytes = file.Length,
                    ChangedTicks = file.LastWriteTimeUtc.Ticks, TimeUtc = DateTime.UtcNow };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        internal static string Key(string file, long bytes, long ticks)
        {
            return file + "|" + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" +
                ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        internal static string OutputName(string path)
        {
            var stem = new string(Path.GetFileNameWithoutExtension(path).Select(c =>
                char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).Take(120).ToArray()).Trim(' ', '.');
            if (stem.Length == 0) stem = "recording";
            return "watched-" + stem + ".mp4";
        }

        internal static ExportPlan Plan(VideoClip clip, string folder, IEnumerable<string> queued)
        {
            if (!SafeAncestors(folder)) throw new IOException(UiText.Get("The output folder is unavailable or uses a link."));
            var reserved = new HashSet<string>(queued, StringComparer.OrdinalIgnoreCase);
            var stem = Path.GetFileNameWithoutExtension(clip.OutputName);
            for (int i = 1; i < 2000; i++)
            {
                string name = i == 1 ? stem + ".mp4" : stem + " (" + i + ").mp4";
                var path = Path.Combine(folder, name);
                if (!reserved.Contains(path) && !File.Exists(path) && !Directory.Exists(path) &&
                    !string.Equals(path, clip.filePath, StringComparison.OrdinalIgnoreCase))
                {
                    var plan = new ExportPlan();
                    plan.Clips.Add(clip, path);
                    return plan;
                }
            }
            throw new IOException(UiText.Get("The output folder has too many conflicting filenames."));
        }
    }
}
