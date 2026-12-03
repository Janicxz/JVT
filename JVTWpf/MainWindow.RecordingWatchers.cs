using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private readonly List<FileSystemWatcher> recordingWatchers = new List<FileSystemWatcher>();
        private readonly Dictionary<string, DateTime> recordingCandidates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer recordingWatchTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };

        private void RefreshRecordingWatchers()
        {
            DisposeRecordingWatchers();
            foreach (var approved in RecordingSetupPreferences.Load(RecordingSetupPreferences.DefaultPath).WatchFolders)
            {
                if (approved.Length <= 3 || !Directory.Exists(approved)) continue;
                FileSystemWatcher watcher = null;
                try
                {
                    if ((File.GetAttributes(approved) & FileAttributes.ReparsePoint) != 0) continue;
                    watcher = new FileSystemWatcher(approved) { IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite, Filter = "*.*" };
                    watcher.Created += (s, e) => NoteRecordingCandidate(e.FullPath);
                    watcher.Changed += (s, e) => NoteRecordingCandidate(e.FullPath);
                    watcher.Renamed += (s, e) => NoteRecordingCandidate(e.FullPath);
                    watcher.EnableRaisingEvents = true;
                    recordingWatchers.Add(watcher);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                    ex is System.ComponentModel.Win32Exception) { watcher?.Dispose(); }
            }
            if (recordingWatchers.Count > 0) recordingWatchTick.Tick += ShowReadyRecording;
        }

        private void NoteRecordingCandidate(string path)
        {
            if (!RecentRecordings.Supported(path) || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closing || recordingCandidates.Count >= 100 && !recordingCandidates.ContainsKey(path)) return;
                recordingCandidates[path] = DateTime.UtcNow;
                if (!recordingWatchTick.IsEnabled) recordingWatchTick.Start();
            }));
        }

        private void ShowReadyRecording(object sender, EventArgs args)
        {
            foreach (var candidate in recordingCandidates.ToArray())
            {
                if (RecentRecordings.Ready(candidate.Key))
                {
                    recordingStatus.Text = UiText.Format("New recording available: {0}", Path.GetFileName(candidate.Key));
                    recordingCandidates.Remove(candidate.Key);
                }
                else if (DateTime.UtcNow - candidate.Value > TimeSpan.FromMinutes(2)) recordingCandidates.Remove(candidate.Key);
            }
            if (recordingCandidates.Count == 0) recordingWatchTick.Stop();
        }

        private void DisposeRecordingWatchers()
        {
            recordingWatchTick.Stop();
            recordingWatchTick.Tick -= ShowReadyRecording;
            foreach (var watcher in recordingWatchers) watcher.Dispose();
            recordingWatchers.Clear();
            recordingCandidates.Clear();
        }
    }
}
