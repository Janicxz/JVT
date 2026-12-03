using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace JVTWpf
{
    internal sealed class RecordingFolderCandidate
    {
        public string Folder { get; private set; }
        public string Reason { get; private set; }
        internal RecordingFolderCandidate(string folder, string reason) { Folder = folder; Reason = reason; }
    }

    internal static class RecordingDiscovery
    {
        private const int VisitLimit = 2400, EntryLimit = 18000, DepthLimit = 6, ResultLimit = 120;
        private static readonly HashSet<string> ExcludedDirectoryNames = new HashSet<string>(
            new[] { "Windows", "Program Files", "Program Files (x86)", "ProgramData", "System Volume Information",
                "$Recycle.Bin", "Recovery", "AppData", ".git", "node_modules" }, StringComparer.OrdinalIgnoreCase);
        internal static readonly string[] Apps = { "OBS Studio", "NVIDIA App / ShadowPlay", "Steam Game Recording",
            "Xbox Game Bar", "AMD Software / ReLive", "Other / manual folders" };

        internal static string Canonical(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':' || (path[2] != Path.DirectorySeparatorChar && path[2] != Path.AltDirectorySeparatorChar)) return null;
            try
            {
                string full = Path.GetFullPath(path);
                return MediaLibrary.ValidLocalPath(full) ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                    (full.Length == 3 ? Path.DirectorySeparatorChar.ToString() : "") : null;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException || ex is UnauthorizedAccessException) { return null; }
        }

        internal static IReadOnlyList<RecordingFolderCandidate> Suggest(IEnumerable<string> selected, string videos, string appData)
        {
            var result = new List<RecordingFolderCandidate>();
            Action<string, string> add = (path, reason) =>
            {
                var full = Canonical(path);
                if (full != null && !result.Any(x => StringComparer.OrdinalIgnoreCase.Equals(x.Folder, full)))
                    result.Add(new RecordingFolderCandidate(full, reason));
            };
            foreach (var app in selected)
            {
                if (app == Apps[0])
                {
                    if (!string.IsNullOrWhiteSpace(appData))
                    {
                        var profiles = Path.Combine(appData, "obs-studio", "basic", "profiles");
                        foreach (var config in Enumerate(() => Directory.EnumerateDirectories(profiles)).Take(25))
                        {
                            var ini = Path.Combine(config, "basic.ini");
                            try
                            {
                                if (!File.Exists(ini) || new FileInfo(ini).Length > 262144) continue;
                                foreach (var path in ParseObsFolders(File.ReadLines(ini))) add(path, UiText.Get("OBS Studio profile"));
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                        }
                    }
                    add(videos, UiText.Get("Suggested OBS recording location"));
                }
                else if (!string.IsNullOrWhiteSpace(videos))
                {
                    if (app == Apps[1]) { add(Path.Combine(videos, "NVIDIA"), UiText.Get("Suggested NVIDIA recording location")); add(videos, UiText.Get("Suggested Videos folder")); }
                    else if (app == Apps[2]) add(videos, UiText.Get("Suggested Steam export location (playable exports only)"));
                    else if (app == Apps[3]) add(Path.Combine(videos, "Captures"), UiText.Get("Suggested Xbox Game Bar location"));
                    else if (app == Apps[4]) add(Path.Combine(videos, "Radeon ReLive"), UiText.Get("Suggested AMD recording location"));
                }
            }
            return result;
        }

        internal static IEnumerable<string> ParseObsFolders(IEnumerable<string> lines)
        {
            string section = "";
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
                { section = trimmed.Substring(1, trimmed.Length - 2); continue; }
                int equals = trimmed.IndexOf('=');
                if (equals <= 0) continue;
                string key = trimmed.Substring(0, equals).Trim();
                if ((section == "SimpleOutput" && key == "FilePath") ||
                    (section == "AdvOut" && (key == "RecFilePath" || key == "FFFilePath")))
                {
                    string value = trimmed.Substring(equals + 1).Trim().Trim('"');
                    if (SessionClip.IsLocalSource(value.Replace('/', '\\'))) yield return value;
                }
            }
        }

        internal static List<RecordingFolderCandidate> Search(IEnumerable<string> roots, IEnumerable<string> selected,
            IProgress<int> progress, CancellationToken token)
        {
            var hintNames = new HashSet<string>(new[] { "Videos", "Recordings", "Captures", "Clips", "Exports" }, StringComparer.OrdinalIgnoreCase);
            foreach (var app in selected)
            {
                if (app == Apps[0]) { hintNames.Add("OBS"); hintNames.Add("Replay"); }
                if (app == Apps[1]) { hintNames.Add("NVIDIA"); hintNames.Add("ShadowPlay"); }
                if (app == Apps[2]) hintNames.Add("Steam exports");
                if (app == Apps[4]) { hintNames.Add("ReLive"); hintNames.Add("Radeon ReLive"); }
            }

            var queue = new Queue<Tuple<string, int>>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots.Select(Canonical).Where(r => r != null).Distinct(StringComparer.OrdinalIgnoreCase))
                queue.Enqueue(Tuple.Create(root, 0));
            int entries = 0;
            var found = new List<RecordingFolderCandidate>();
            while (queue.Count > 0 && visited.Count < VisitLimit && entries < EntryLimit && found.Count < ResultLimit)
            {
                token.ThrowIfCancellationRequested();
                var item = queue.Dequeue();
                string path = item.Item1;
                if (!visited.Add(path) || !IsSafeFolder(path)) continue;
                foreach (var entry in Enumerate(() => Directory.EnumerateFileSystemEntries(path)))
                {
                    token.ThrowIfCancellationRequested();
                    if (++entries > EntryLimit) break;
                    FileAttributes attrs;
                    try { attrs = File.GetAttributes(entry); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                    if ((attrs & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) continue;
                    if ((attrs & FileAttributes.Directory) != 0)
                    {
                        if (item.Item2 < DepthLimit && queue.Count < VisitLimit && !ExcludedDirectoryNames.Contains(Path.GetFileName(entry)))
                            queue.Enqueue(Tuple.Create(entry, item.Item2 + 1));
                    }
                    else if (RecentRecordings.Supported(entry) && !found.Any(row => StringComparer.OrdinalIgnoreCase.Equals(row.Folder, path)))
                    {
                        string label = hintNames.Contains(Path.GetFileName(path)) ? "Matching folder with playable recordings" : "Folder with playable recordings";
                        if (item.Item2 > 0 || path.Length > 3) found.Add(new RecordingFolderCandidate(path, UiText.Get(label)));
                        if (found.Count >= ResultLimit) break;
                    }
                }
                if (visited.Count % 20 == 0) progress?.Report(visited.Count);
            }
            progress?.Report(visited.Count);
            return found.OrderByDescending(row => hintNames.Contains(Path.GetFileName(row.Folder))).ThenBy(row => row.Folder).ToList();
        }

        private static bool IsSafeFolder(string path)
        {
            if (ExcludedDirectoryNames.Contains(Path.GetFileName(path))) return false;
            try
            {
                var attrs = File.GetAttributes(path);
                return (attrs & FileAttributes.Directory) != 0 &&
                    (attrs & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        private static IEnumerable<string> Enumerate(Func<IEnumerable<string>> start)
        {
            IEnumerator<string> enumerator;
            try { enumerator = start().GetEnumerator(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { yield break; }
            using (enumerator)
                while (true)
                {
                    string item;
                    try { if (!enumerator.MoveNext()) yield break; item = enumerator.Current; }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { yield break; }
                    yield return item;
                }
        }
    }
}
