using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private sealed class ProjectSource
        {
            public string Path { get; private set; }
            public string Name { get { return System.IO.Path.GetFileName(Path); } }
            internal ProjectSource(string path) { Path = path; }
        }

        private readonly ObservableCollection<ProjectSource> projectSources = new ObservableCollection<ProjectSource>();
        private bool updatingProjectPicker;
        private bool restoringProjectDraft;
        private bool recoveryPlaybackPending;

        private readonly Dictionary<string, Tuple<VideoClip, TimeSpan>> sourceDrafts =
            new Dictionary<string, Tuple<VideoClip, TimeSpan>>(StringComparer.OrdinalIgnoreCase);

        private void OpenProjectSource(string file)
        {
            string target = Path.GetFullPath(file);
            ShowSourcePreview();
            if (mediaReadyToPlay && currentClip != null && !string.IsNullOrEmpty(currentClip.filePath))
            {
                string previous = Path.GetFullPath(currentClip.filePath);
                if (StringComparer.OrdinalIgnoreCase.Equals(previous, target))
                {
                    if (currentDestination != WorkspaceDestination.Editor) ShowDestination(WorkspaceDestination.Editor);
                    return;
                }
                if (currentClip.End > currentClip.Start && (sourceDrafts.Count < 2000 || sourceDrafts.ContainsKey(previous)))
                    sourceDrafts[previous] = Tuple.Create(currentClip.CopyForEditingOrExport(), sourcePlayback.ActualPosition);
            }
            Tuple<VideoClip, TimeSpan> draft;
            restoringProjectDraft = sourceDrafts.TryGetValue(target, out draft);
            if (restoringProjectDraft)
            {
                restoredSelection = draft.Item1.CopyForEditingOrExport();
                restoredPlayhead = draft.Item2;
            }
            loadVideo(target);
        }


        private async void RestoreProjectDraftPlayback(VideoClip draft, TimeSpan position)
        {
            int request = recordingRequest;
            recoveryPlaybackPending = true;
            Func<bool> current = () => !closing && mediaReadyToPlay && sourcePlayback.IsOpen && request == recordingRequest &&
                sourceScrub == null && ReferenceEquals(currentClip, draft);
            try
            {
                // The playback backend schedules autoplay after MediaReady. Let that initial native command
                // settle before requesting a paused position on the reopened source.
                await System.Threading.Tasks.Task.Delay(250);
                if (!current()) return;
                await AwaitScrubCommand(sourcePlayback.PauseAsync(current),
                    () => current() && sourcePlayback.IsPaused, "restore project draft pause");
                if (!current()) return;
                var target = HighlightSelection.Clamp(position, SourceTimelineDuration);
                if (target == SourceTimelineDuration && sourcePlayback.FrameRate > 0)
                    target = HighlightSelection.Clamp(target - TimeSpan.FromSeconds(1 / sourcePlayback.FrameRate), SourceTimelineDuration);
                // The WPF Position property can still equal the previous source's
                // position, suppressing its change notification even though the
                // new decoder is at zero. Send an explicit guarded native seek.
                var seek = sourcePlayback.SeekReadyAsync(target, current);
                bool reached = await System.Threading.Tasks.Task.WhenAny(seek,
                    System.Threading.Tasks.Task.Delay(3500)) == seek && await seek;
                if (!current()) return;
                if (!reached) Console.WriteLine("Restored preview did not confirm the requested position: " + target);
                if (!sourcePlayback.IsPaused)
                    await AwaitScrubCommand(sourcePlayback.PauseAsync(current),
                        () => current() && sourcePlayback.IsPaused, "keep project draft paused");
                if (current()) buttonPauseToggle.Content = sourcePlayback.IsPaused ? UiText.Get("▶️ Resume") : UiText.Get("⏸ Pause");
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            { if (!closing) Console.WriteLine("Project draft restore interrupted: " + ex.Message); }
            finally { if (request == recordingRequest) recoveryPlaybackPending = false; }
        }

        private void RegisterProjectSource(string file)
        {
            if (string.IsNullOrWhiteSpace(file) || projectSources.Count >= 2000) return;
            var normalized = Path.GetFullPath(file);
            if (!SessionClip.IsLocalSource(normalized) || projectSources.Any(x => StringComparer.OrdinalIgnoreCase.Equals(x.Path, normalized))) return;
            projectSources.Add(new ProjectSource(normalized));
            updateChangesUnsaved = true;
        }

        private void SetProjectSources(IEnumerable<string> paths)
        {
            updatingProjectPicker = true;
            try
            {
                projectSources.Clear();
                foreach (var path in paths) RegisterProjectSource(path);
            }
            finally { updatingProjectPicker = false; }
        }

        private void UpdateProjectSourcePicker(string path)
        {
            updatingProjectPicker = true;
            try { projectSourcePicker.SelectedItem = projectSources.FirstOrDefault(x => StringComparer.OrdinalIgnoreCase.Equals(x.Path, path)); }
            finally { updatingProjectPicker = false; }
        }

        private void OpenPickedProjectSource(object sender, SelectionChangedEventArgs args)
        {
            var source = projectSourcePicker.SelectedItem as ProjectSource;
            if (updatingProjectPicker || source == null || StringComparer.OrdinalIgnoreCase.Equals(source.Path, currentClip?.filePath)) return;
            if (!File.Exists(source.Path))
            {
                workspaceStatus.Text = UiText.Get("This recording is missing. Relink it from the File menu.");
                UpdateProjectSourcePicker(currentClip?.filePath);
                return;
            }
            OpenProjectSource(source.Path);
        }

        internal void OpenDroppedProjectSources(IEnumerable<string> paths)
        {
            var valid = paths.Where(path => RecentRecordings.Ready(path)).Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (valid.Length == 0)
            {
                workspaceStatus.Text = UiText.Get("No finished supported recording was dropped.");
                return;
            }
            foreach (var path in valid) RegisterProjectSource(path);
            OpenProjectSource(valid[0]);
            workspaceStatus.Text = UiText.Format("{0} recording(s) added to project media.", valid.Length);
        }

        private static bool HasAdvancedEdits(VideoClip clip)
        {
            return clip.Effects?.RequiresEncoding == true || clip.Crop != null || clip.CustomAudio != null || clip.Loudness != null ||
                clip.MergeAudioTracks || clip.Volume != 100;
        }

        private void RefreshEditorModeChrome()
        {
            if (workspaceLayout == null) return;
            bool simple = workspaceLayout.Unified && workspaceMode == WorkspaceMode.Simple;
            quickQueueToggle.Visibility = workspaceLayout.Unified ? Visibility.Visible : Visibility.Collapsed;
            workspaceAdvancedEdits.Visibility = simple && videoClips.Any(HasAdvancedEdits) ? Visibility.Visible : Visibility.Collapsed;
            quickQueueToggle.Content = UiText.Format(workspaceLayout.QueueVisible ? "Hide queue ({0})" : "Show queue ({0})",
                videoClips?.Count ?? 0);
            emptyDropSurface.Visibility = workspaceLayout.Unified && !mediaReadyToPlay ? Visibility.Visible : Visibility.Collapsed;
            projectSourcePicker.Visibility = workspaceLayout.Unified && !simple && projectSources.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
