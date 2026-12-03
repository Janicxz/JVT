using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace JVTWpf
{
    [DataContract]
    internal sealed class RecordingSetupPreferences
    {
        [DataMember] internal int Version = 1;
        [DataMember] internal bool Completed;
        [DataMember] internal List<string> Apps = new List<string>();
        [DataMember] internal List<string> WatchFolders = new List<string>();
        internal static string DefaultPath { get { return Path.Combine(AppPaths.Settings, "recording-setup.json"); } }

        internal static RecordingSetupPreferences Load(string file)
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length <= 65536)
                    using (var stream = File.OpenRead(file))
                    {
                        var stored = (RecordingSetupPreferences)new DataContractJsonSerializer(typeof(RecordingSetupPreferences)).ReadObject(stream);
                        if (stored != null && stored.Version == 1)
                        {
                            stored.Apps = RecordingDiscovery.Apps.Intersect(stored.Apps ?? new List<string>()).ToList();
                            stored.WatchFolders = MergePaths(stored.WatchFolders ?? new List<string>(), new string[0], 20);
                            return stored;
                        }
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is System.Xml.XmlException) { }
            return new RecordingSetupPreferences();
        }

        internal void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                    new DataContractJsonSerializer(typeof(RecordingSetupPreferences)).WriteObject(stream, this);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static void Commit(IEnumerable<KeyValuePair<string, Action<string>>> writes)
        {
            var staging = new List<PendingWrite>();
            bool committed = false;
            try
            {
                foreach (var write in writes)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(write.Key));
                    var pending = new PendingWrite(write.Key);
                    staging.Add(pending);
                    write.Value(pending.Staged);
                }
                try
                {
                    foreach (var pending in staging)
                    {
                        if (File.Exists(pending.Target)) File.Replace(pending.Staged, pending.Target, pending.Backup);
                        else File.Move(pending.Staged, pending.Target);
                        pending.Applied = true;
                    }
                    committed = true;
                }
                catch
                {
                    foreach (var pending in staging.Where(w => w.Applied).Reverse())
                    {
                        if (File.Exists(pending.Backup)) File.Replace(pending.Backup, pending.Target, null);
                        else File.Delete(pending.Target);
                    }
                    throw;
                }
            }
            finally
            {
                foreach (var pending in staging)
                {
                    Clean(pending.Staged);
                    if (committed) Clean(pending.Backup);
                }
            }
        }

        private static void Clean(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private sealed class PendingWrite
        {
            internal readonly string Target, Staged, Backup;
            internal bool Applied;
            internal PendingWrite(string path)
            {
                Target = path;
                Staged = path + "." + Guid.NewGuid().ToString("N") + ".staged";
                Backup = Staged + ".backup";
            }
        }

        internal static List<string> MergePaths(IEnumerable<string> original, IEnumerable<string> approved, int limit)
        {
            return original.Concat(approved).Select(RecordingDiscovery.Canonical).Where(path => path != null)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(limit).ToList();
        }
    }
}
