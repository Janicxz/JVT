using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;

namespace JVTWpf
{
    [DataContract]
    internal sealed class ExportHistoryEntry
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public Guid JobId { get; set; }
        [DataMember(EmitDefaultValue = false)] public Guid? RetryOf { get; set; }
        [DataMember] public DateTime CreatedUtc { get; set; }
        [DataMember] public string State { get; set; }
        [DataMember] public int SourceCount { get; set; }
        [DataMember(EmitDefaultValue = false)] public string Path { get; set; }
        [DataMember(EmitDefaultValue = false)] public long Bytes { get; set; }

        public bool HasOutput { get { return !string.IsNullOrEmpty(Path); } }
        public string Name { get { return HasOutput ? System.IO.Path.GetFileName(Path) : UiText.Get("No published output"); } }
        public string DateLabel { get { return UiText.Format("{0:g}", CreatedUtc.ToLocalTime()); } }
        public string SizeLabel { get { return HasOutput ? UiText.Format("{0:N2} MiB ({1:N0} bytes)", Bytes / 1048576d, Bytes) : "—"; } }
        public string Format { get { return HasOutput ? System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant() : "—"; } }
        public string SourceSummary { get { return UiText.Format(SourceCount == 1 ? "{0} recording" : "{0} recordings", SourceCount)
            + (RetryOf.HasValue ? UiText.Get(" · retry") : ""); } }
        public string StatusLabel { get { return IsPartial ? UiText.Format("{0} · partial", UiText.Get(State)) : UiText.Get(State); } }
        public bool IsPartial { get { return State != "Completed" && HasOutput; } }
        public bool Missing { get { return HasOutput && !File.Exists(Path); } }
        public string Availability { get { return HasOutput ? Missing ? UiText.Get("Missing") : UiText.Get("Available") : "—"; } }
    }

    [DataContract]
    internal sealed class ExportHistoryDocument
    {
        [DataMember] public int Version { get; set; }
        [DataMember] public List<ExportHistoryEntry> Entries { get; set; }
    }

    internal sealed class ExportHistory
    {
        internal const int MaximumEntries = 500;
        private const int MaximumStorageBytes = 2 * 1024 * 1024;
        private const int Version = 1;
        private readonly string path;
        internal event EventHandler Changed;
        internal string LastWarning { get; private set; }
        internal static ExportHistory Shared { get; } =
            new ExportHistory(System.IO.Path.Combine(AppPaths.Settings, "export-history.json"));

        internal ExportHistory(string path) { this.path = System.IO.Path.GetFullPath(path); }

        internal ExportHistoryEntry[] Read()
        {
            try { return ReadDocument().Entries.ToArray(); }
            catch (Exception ex) when (CanReport(ex))
            {
                LastWarning = UiText.Get("Export history could not be read. The saved file was left unchanged.");
                return new ExportHistoryEntry[0];
            }
        }

        internal void Record(ExportJob job)
        {
            var when = DateTime.UtcNow;
            var rows = new List<ExportHistoryEntry>();
            foreach (var output in job.Outputs)
                if (output.Bytes > 0 && ValidOutputPath(output.Path))
                    rows.Add(NewEntry(job, output.Path, output.Bytes, output.PublishedUtc));
            if (rows.Count == 0) rows.Add(NewEntry(job, null, 0, when));

            // Record once per terminal transition. A retry has a new job ID and keeps
            // earlier partial outputs instead of replacing their record.
            Update(entries =>
            {
                entries.RemoveAll(row => row.JobId == job.Id);
                entries.AddRange(rows);
            });
        }

        private static ExportHistoryEntry NewEntry(ExportJob job, string outputPath, long bytes, DateTime when)
        {
            return new ExportHistoryEntry
            {
                Id = Guid.NewGuid(), JobId = job.Id, RetryOf = job.RetryOf, CreatedUtc = when,
                State = job.State, SourceCount = job.Snapshot.SourceCount, Path = outputPath, Bytes = bytes
            };
        }

        internal bool Remove(IEnumerable<Guid> ids)
        {
            var keys = new HashSet<Guid>(ids);
            if (keys.Count == 0) return true;
            return Update(entries => entries.RemoveAll(row => keys.Contains(row.Id)));
        }

        internal bool RemoveBefore(DateTime cutoffUtc)
        {
            return Update(entries => entries.RemoveAll(row => row.CreatedUtc < cutoffUtc));
        }

        private bool Update(Action<List<ExportHistoryEntry>> change)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                // Serialize read-modify-replace within one settings directory,
                // including when two portable instances use that directory.
                using (var fileLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    var document = ReadDocument();
                    change(document.Entries);
                    document.Entries = document.Entries.OrderByDescending(row => row.CreatedUtc)
                        .Take(MaximumEntries).ToList();
                    WriteDocument(document);
                }
                LastWarning = null;
            }
            catch (Exception ex) when (CanReport(ex))
            {
                LastWarning = UiText.Get("Export history could not be saved. No media files were changed.");
                return false;
            }
            var changed = Changed;
            if (changed != null) changed(this, EventArgs.Empty);
            return true;
        }

        private ExportHistoryDocument ReadDocument()
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    if (stream.Length > MaximumStorageBytes) throw new InvalidDataException("History exceeds its storage limit.");
                    var document = (ExportHistoryDocument)new DataContractJsonSerializer(typeof(ExportHistoryDocument)).ReadObject(stream);
                    if (document == null || document.Version != Version || document.Entries == null || document.Entries.Count > MaximumEntries)
                        throw new InvalidDataException("Unsupported or damaged export history.");
                    document.Entries = document.Entries.Where(ValidEntry).ToList();
                    return document;
                }
            }
            catch (FileNotFoundException) { return Empty(); }
            catch (DirectoryNotFoundException) { return Empty(); }
        }

        private void WriteDocument(ExportHistoryDocument document)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(ExportHistoryDocument)).WriteObject(stream, document);
                    if (stream.Length > MaximumStorageBytes) throw new InvalidDataException("History exceeds its storage limit.");
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static ExportHistoryDocument Empty()
        {
            return new ExportHistoryDocument { Version = Version, Entries = new List<ExportHistoryEntry>() };
        }

        private static bool ValidEntry(ExportHistoryEntry row)
        {
            return row != null && row.Id != Guid.Empty && row.JobId != Guid.Empty && row.SourceCount >= 0 &&
                row.CreatedUtc != DateTime.MinValue && (row.State == "Completed" || row.State == "Failed" || row.State == "Cancelled") &&
                (row.HasOutput ? row.Bytes > 0 && ValidOutputPath(row.Path) : row.Bytes == 0);
        }

        private static bool ValidOutputPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1024) return false;
            try
            {
                // Refuse device paths, alternate streams, relative locations and non-media
                // extensions before the history can open a file from its JSON store.
                if (value.Length < 4 || !char.IsLetter(value[0]) || value[1] != ':' ||
                    (value[2] != '\\' && value[2] != '/') || value.IndexOf(':', 2) >= 0 ||
                    !string.Equals(System.IO.Path.GetFullPath(value), value, StringComparison.OrdinalIgnoreCase)) return false;
                string extension = System.IO.Path.GetExtension(value).ToLowerInvariant();
                return extension == ".mp4" || extension == ".gif" || extension == ".webp";
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException || ex is SecurityException)
            { return false; }
        }

        private static bool CanReport(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException ||
                ex is InvalidDataException || ex is SecurityException || ex is System.Xml.XmlException;
        }
    }
}
