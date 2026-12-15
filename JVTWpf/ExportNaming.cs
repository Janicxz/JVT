using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace JVTWpf
{
    [DataContract]
    internal sealed class ExportNaming
    {
        internal const string DefaultTemplate = "{source}-{index}-{date}";
        private static readonly Regex Token = new Regex(@"\{(source|index|date|time|label)\}", RegexOptions.CultureInvariant);
        private const string InvalidChars = "<>:\"/\\|?*";
        private static readonly Regex DeviceName = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [DataMember] public bool Enabled { get; set; }
        [DataMember] public string Template { get; set; } = DefaultTemplate;
        [DataMember] public string Label { get; set; } = "";

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Template) || Template.Length > 160 || (Label ?? "").Length > 80)
                throw new InvalidDataException("Enter a template (up to 160 characters) and an optional label (up to 80).");
            if (Token.Replace(Template, "").IndexOfAny(new[] { '{', '}' }) >= 0)
                throw new InvalidDataException("Use only {source}, {index}, {date}, {time}, or {label} as placeholders.");
        }

        internal string Stem(VideoClip clip, int index, DateTime localTime)
        {
            var name = Token.Replace(Template, match =>
            {
                switch (match.Groups[1].Value)
                {
                    case "source": return Path.GetFileNameWithoutExtension(clip.filePath) ?? "";
                    case "index": return index.ToString("00", CultureInfo.InvariantCulture);
                    case "date": return localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    case "time": return localTime.ToString("HHmmss", CultureInfo.InvariantCulture);
                    default: return Label ?? "";
                }
            });
            if (name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            var clean = new StringBuilder();
            foreach (char c in name)
                clean.Append(char.IsControl(c) || InvalidChars.IndexOf(c) >= 0 ? '_' : c);
            string stem = clean.ToString().Trim(' ', '.', '-', '_');
            if (stem.Length > 120)
            {
                int length = char.IsHighSurrogate(stem[119]) ? 119 : 120;
                stem = stem.Substring(0, length).TrimEnd(' ', '.');
            }
            if (stem.Length == 0) return "clip";
            return IsDeviceName(stem) ? "_" + stem : stem;
        }

        private static bool IsDeviceName(string name)
        {
            return DeviceName.IsMatch(name.Split('.')[0].TrimEnd(' '));
        }

        internal static string ManualStem(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                name.Length <= 4 || name.Length > 200 || name.Any(c => char.IsControl(c) || InvalidChars.IndexOf(c) >= 0) ||
                IsDeviceName(name) || name.StartsWith(".") || name.StartsWith(" ") ||
                name[name.Length - 5] == '.' || name[name.Length - 5] == ' ')
                throw new InvalidDataException("Use a simple MP4 filename for every exported clip.");
            return name.Substring(0, name.Length - 4);
        }
    }

    // One plan is used for preview, overwrite checks, rendering and concat inputs.
    internal sealed class ExportPlan
    {
        internal readonly Dictionary<VideoClip, string> Clips = new Dictionary<VideoClip, string>();
        internal string Merged { get; private set; }
        internal IEnumerable<string> Paths { get { return Clips.Values.Concat(Merged == null ? new string[0] : new[] { Merged }); } }
        internal static string OutputFolder { get { return AppPaths.Output; } }

        internal static ExportPlan Create(IList<VideoClip> queue, ExportNaming options, string folder, DateTime localTime,
            IEnumerable<string> queued = null, bool avoidExisting = false)
        {
            return CreateVideo(queue, options, folder, localTime, queued, avoidExisting, false);
        }

        internal static ExportPlan CreateVideo(IList<VideoClip> queue, ExportNaming options, string folder, DateTime localTime,
            IEnumerable<string> queued, bool avoidExisting, bool webm)
        {
            string extension = webm ? ".webm" : ".mp4";
            bool automatic = options != null && options.Enabled;
            if (automatic) options.Validate();
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reserved = new HashSet<string>(queued ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(folder))
            {
                foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                {
                    existing.Add(path);
                    if (Directory.Exists(path)) reserved.Add(path);
                }
            }
            foreach (var clip in queue)
                if (!string.IsNullOrWhiteSpace(clip.filePath)) reserved.Add(Path.GetFullPath(clip.filePath));

            var plan = new ExportPlan();
            for (int i = 0; i < queue.Count; i++)
            {
                var clip = queue[i];
                if (!clip.Encode) continue;
                string stem = automatic ? options.Stem(clip, i + 1, localTime) : ExportNaming.ManualStem(clip.OutputName);
                plan.Clips.Add(clip, Allocate(stem, folder, automatic || avoidExisting || webm, reserved, existing, extension));
            }

            var firstMerge = queue.FirstOrDefault(clip => clip.Merge);
            if (firstMerge != null)
            {
                string stem = automatic ? options.Stem(firstMerge, queue.IndexOf(firstMerge) + 1, localTime) + "_merged"
                    : ExportNaming.ManualStem(firstMerge.OutputName) + (webm ? "_merged" : ".mp4_merged");
                plan.Merged = Allocate(stem, folder, automatic || avoidExisting || webm, reserved, existing, extension);
            }
            return plan;
        }

        internal static ExportPlan CreateAnimation(VideoClip clip, int index, ExportNaming options, string folder,
            DateTime localTime, IEnumerable<string> queued, string extension)
        {
            if (extension != ".gif" && extension != ".webp") throw new ArgumentOutOfRangeException(nameof(extension));
            bool automatic = options?.Enabled == true;
            if (automatic) options.Validate();
            string stem = automatic ? options.Stem(clip, index, localTime) : ExportNaming.ManualStem(clip.OutputName);
            var reserved = new HashSet<string>(queued ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(folder)) reserved.UnionWith(Directory.EnumerateFileSystemEntries(folder));
            if (File.Exists(clip.filePath)) reserved.Add(Path.GetFullPath(clip.filePath));
            var plan = new ExportPlan();
            plan.Clips.Add(clip, Allocate(stem, folder, true, reserved, reserved, extension));
            return plan;
        }

        private static string Allocate(string stem, string folder, bool avoidExisting, HashSet<string> reserved,
            HashSet<string> existing, string extension = ".mp4")
        {
            for (int suffix = 1; ; suffix++)
            {
                var name = stem + (suffix == 1 ? "" : " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")") + extension;
                var path = Path.Combine(folder, name);
                // Manual mode may explicitly replace the original requested path, never a numbered alternative.
                if ((avoidExisting || suffix > 1) && existing.Contains(path)) continue;
                if (reserved.Add(path)) return path;
            }
        }
    }
}
