using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    [DataContract]
    internal sealed class LibraryItem : INotifyPropertyChanged
    {
        [DataMember] public string Path { get; set; }
        // DataContractJsonSerializer truncates DateTime to milliseconds. Keep the
        // full NTFS stamp so cached metadata and exact identities survive a reload.
        [DataMember] public long ModifiedUtcTicks { get; set; }
        public DateTime ModifiedUtc { get { return new DateTime(ModifiedUtcTicks, DateTimeKind.Utc); } }
        [DataMember] public long Bytes { get; set; }
        [DataMember] public bool Favorite { get; set; }
        [DataMember] public string Tags { get; set; }
        [DataMember] public long DurationTicks { get; set; }
        [DataMember(EmitDefaultValue=false)] public string Identity { get; set; }
        [DataMember(EmitDefaultValue=false)] public bool ExplicitFile { get; set; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public string Date { get { return UiText.Format("{0:g}", ModifiedUtc.ToLocalTime()); } }
        public string Duration { get { return DurationTicks > 0 ? TimeSpan.FromTicks(DurationTicks).ToString("c").Split('.')[0] : "—"; } }
        public string Flag { get { return Favorite ? "★" : ""; } }
        public bool Missing { get; set; }
        public int DuplicateKind { get; set; }
        public string FileState { get { return UiText.Get(Missing ? "Missing" : DuplicateKind == 2 ? "Identical bytes" :
            DuplicateKind == 1 ? "Same size candidate" : "Available"); } }
        private BitmapSource thumbnail;
        public BitmapSource Thumbnail
        {
            get { return thumbnail; }
            set { thumbnail = value; PropertyChanged(this, new PropertyChangedEventArgs("Thumbnail")); }
        }
        public event PropertyChangedEventHandler PropertyChanged = delegate { };
        internal void RefreshPresentation() { PropertyChanged(this, new PropertyChangedEventArgs("Duration")); }

        internal bool SameStamp(LibraryItem other) { return Bytes == other.Bytes && ModifiedUtcTicks == other.ModifiedUtcTicks; }
        internal LibraryItem Clone()
        {
            var copy = (LibraryItem)MemberwiseClone();
            copy.PropertyChanged = delegate { };
            return copy;
        }
    }

    [DataContract]
    internal sealed class MediaLibrary
    {
        internal const int MaximumItems = 1000, MaximumFolders = 16;
        internal const long HashBudget = 4L * 1024 * 1024 * 1024;
        [DataMember] internal int Version = 1;
        [DataMember] internal List<string> Folders = new List<string>();
        [DataMember] internal List<string> Hidden = new List<string>();
        [DataMember] internal List<LibraryItem> Items = new List<LibraryItem>();
        internal static string DefaultPath { get { return Path.Combine(AppPaths.Settings, "media-library.json"); } }

        internal static MediaLibrary Load(string path)
        {
            if (!File.Exists(path)) return new MediaLibrary();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > 6 * 1024 * 1024) throw new InvalidDataException("Media library is too large.");
                var data = (MediaLibrary)new DataContractJsonSerializer(typeof(MediaLibrary)).ReadObject(stream);
                if (data == null || data.Version != 1 || data.Items == null || data.Folders == null || data.Hidden == null)
                    throw new InvalidDataException("Unknown media library format.");
                data.Folders = data.Folders.Where(ValidLocalPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumFolders).ToList();
                data.Hidden = data.Hidden.Where(ValidLocalPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaximumItems).ToList();
                data.Items = data.Items.Where(row => row != null && Supported(row.Path) && row.Bytes > 0 &&
                    row.DurationTicks >= 0 && row.ModifiedUtcTicks > 0 && row.ModifiedUtcTicks <= DateTime.MaxValue.Ticks).GroupBy(row => row.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()).Take(MaximumItems).ToList();
                foreach (var row in data.Items) row.Tags = CleanTags(row.Tags);
                return data;
            }
        }

        internal MediaLibrary Clone()
        {
            return new MediaLibrary { Folders = Folders.ToList(), Hidden = Hidden.ToList(),
                Items = Items.Select(row => row.Clone()).ToList() };
        }

        internal void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(MediaLibrary)).WriteObject(stream, this);
                    if (stream.Length > 6 * 1024 * 1024) throw new InvalidDataException("Media library is too large.");
                }
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string CleanTags(string tags)
        {
            return string.Join(", ", (tags ?? "").Split(',').Select(tag => new string(tag.Trim().Where(c => !char.IsControl(c)).Take(32).ToArray()))
                .Where(tag => tag.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(8));
        }

        internal static bool ValidLocalPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length < 3 || value.Length > 1024 || !char.IsLetter(value[0]) ||
                value[1] != ':' || value[2] != '\\' || value.IndexOf(':', 2) >= 0) return false;
            try { return string.Equals(Path.GetFullPath(value), value, StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException) { return false; }
        }

        internal static bool Supported(string path)
        {
            return ValidLocalPath(path) && (RecentRecordings.Supported(path) ||
                string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase));
        }

        internal static LibraryItem Stat(string path)
        {
            if (!Supported(path)) return null;
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length > 0 && (info.Attributes & FileAttributes.ReparsePoint) == 0
                    ? new LibraryItem { Path = info.FullName, Bytes = info.Length, ModifiedUtcTicks = info.LastWriteTimeUtc.Ticks } : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        internal static IEnumerable<string> KnownExports(CancellationToken token)
        {
            return OutputFiles(AppPaths.Output, token).Concat(ExportHistory.Shared.Read().Where(row => row.HasOutput).Select(row => row.Path)).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> OutputFiles(string directory, CancellationToken token)
        {
            try
            {
                if (Directory.Exists(directory)) return Directory.EnumerateFiles(directory).Take(1200)
                    .Where(path => !Path.GetFileName(path).StartsWith(".jvt-", StringComparison.OrdinalIgnoreCase))
                    .Where(path => Supported(path) && (string.Equals(Path.GetExtension(path), ".mp4", StringComparison.OrdinalIgnoreCase)
                        || !RecentRecordings.Supported(path))).Select(path => { token.ThrowIfCancellationRequested(); return path; }).ToArray();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return Enumerable.Empty<string>();
        }

        internal void Scan(IEnumerable<string> known, CancellationToken token)
        {
            var hidden = new HashSet<string>(Hidden, StringComparer.OrdinalIgnoreCase);
            var prior = Items.ToDictionary(row => row.Path, StringComparer.OrdinalIgnoreCase);
            var visible = new Dictionary<string, LibraryItem>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = path =>
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(path) || hidden.Contains(path) || visible.ContainsKey(path) ||
                    Path.GetFileName(path).StartsWith(".jvt-", StringComparison.OrdinalIgnoreCase)) return;
                var row = Stat(path);
                if (row == null) return;
                LibraryItem old;
                if (prior.TryGetValue(path, out old))
                {
                    row.Favorite = old.Favorite;
                    row.Tags = old.Tags;
                    row.ExplicitFile = old.ExplicitFile;
                    if (row.SameStamp(old))
                    {
                        row.DurationTicks = old.DurationTicks;
                        row.Identity = old.Identity;
                        row.Thumbnail = old.Thumbnail;
                    }
                }
                visible.Add(row.Path, row);
            };
            foreach (var path in known.Take(1600)) add(path);
            foreach (var row in Items.Where(item => item.ExplicitFile)) add(row.Path);

            var pending = new Queue<Tuple<string, int>>(Folders.Select(folder => Tuple.Create(folder, 0)));
            int directories = 0, examined = 0;
            while (pending.Count != 0 && directories++ < 250 && examined < 12000)
            {
                token.ThrowIfCancellationRequested();
                var current = pending.Dequeue();
                try
                {
                    foreach (var path in Directory.EnumerateFiles(current.Item1))
                    {
                        if (++examined > 12000) break;
                        add(path);
                    }
                    if (current.Item2 < 4)
                        foreach (var folder in Directory.EnumerateDirectories(current.Item1).Take(250))
                        {
                            token.ThrowIfCancellationRequested();
                            if (pending.Count < 250 && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                                pending.Enqueue(Tuple.Create(folder, current.Item2 + 1));
                        }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }

            foreach (var row in prior.Values)
                if (!visible.ContainsKey(row.Path) && !hidden.Contains(row.Path) &&
                    (row.Favorite || row.ExplicitFile || row.Identity != null || !string.IsNullOrWhiteSpace(row.Tags)) &&
                    (row.ExplicitFile || Folders.Any(folder => row.Path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) ||
                     row.Path.StartsWith(AppPaths.Output.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) &&
                    !File.Exists(row.Path))
                {
                    row.Missing = true;
                    row.Thumbnail = null;
                    row.DuplicateKind = 0;
                    visible.Add(row.Path, row);
                }
            Items = visible.Values.OrderByDescending(row => row.Favorite || row.Identity != null || !string.IsNullOrWhiteSpace(row.Tags))
                .ThenByDescending(row => row.ModifiedUtc).ThenBy(row => row.Path, StringComparer.OrdinalIgnoreCase)
                .Take(MaximumItems).ToList();
            SetCandidates();
        }

        internal void SetCandidates()
        {
            foreach (var row in Items) row.DuplicateKind = 0;
            foreach (var group in Items.Where(row => !row.Missing).GroupBy(row => row.Bytes).Where(g => g.Count() > 1))
                foreach (var row in group) row.DuplicateKind = 1;
        }

        internal void VerifyDuplicates(CancellationToken token)
        {
            SetCandidates();
            long remaining = HashBudget;
            int attempts = 0;
            foreach (var group in Items.Where(row => row.DuplicateKind == 1).GroupBy(row => row.Bytes))
            {
                var hashed = new List<Tuple<LibraryItem, string>>();
                foreach (var row in group)
                {
                    token.ThrowIfCancellationRequested();
                    if (row.Bytes > remaining || ++attempts > 256) break;
                    remaining -= row.Bytes;
                    string sha = Hash(row, token);
                    if (sha != null)
                    {
                        row.Identity = sha;
                        hashed.Add(Tuple.Create(row, sha));
                    }
                }
                foreach (var exact in hashed.GroupBy(pair => pair.Item2).Where(candidates => candidates.Count() > 1))
                    foreach (var pair in exact) pair.Item1.DuplicateKind = 2;
            }
        }

        internal static string Hash(LibraryItem row, CancellationToken token)
        {
            try
            {
                var stat = Stat(row.Path);
                if (stat == null || !stat.SameStamp(row)) return null;
                using (var stream = new FileStream(row.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
                using (var sha = SHA256.Create())
                {
                    if (stream.Length != row.Bytes) return null;
                    byte[] data = new byte[65536];
                    int count;
                    while ((count = stream.Read(data, 0, data.Length)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        sha.TransformBlock(data, 0, count, data, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    token.ThrowIfCancellationRequested();
                    stat = Stat(row.Path);
                    return stat != null && stat.SameStamp(row) ? Convert.ToBase64String(sha.Hash) : null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        internal LibraryItem Relink(LibraryItem missing, string replacement, CancellationToken token)
        {
            if (string.IsNullOrEmpty(missing.Identity) || File.Exists(missing.Path)) return null;
            var target = Stat(replacement);
            if (target == null || target.Bytes != missing.Bytes || target.Bytes > HashBudget ||
                !string.Equals(Hash(target, token), missing.Identity, StringComparison.Ordinal)) return null;
            var indexed = Items.FirstOrDefault(row => !ReferenceEquals(row, missing) &&
                string.Equals(row.Path, target.Path, StringComparison.OrdinalIgnoreCase));
            target.Favorite = missing.Favorite || indexed?.Favorite == true;
            target.Tags = CleanTags((missing.Tags ?? "") + "," + (indexed?.Tags ?? ""));
            target.Identity = missing.Identity;
            target.DurationTicks = Math.Max(missing.DurationTicks, indexed?.DurationTicks ?? 0);
            target.ExplicitFile = true;
            int index = Items.IndexOf(missing);
            Items[index] = target;
            if (indexed != null) Items.Remove(indexed);
            Hidden.RemoveAll(path => string.Equals(path, target.Path, StringComparison.OrdinalIgnoreCase));
            SetCandidates();
            return target;
        }
    }
}
