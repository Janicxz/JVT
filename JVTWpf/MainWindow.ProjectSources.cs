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
            ShowSourcePreview();
            loadVideo(source.Path);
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
            ShowSourcePreview();
            if (!StringComparer.OrdinalIgnoreCase.Equals(valid[0], currentClip?.filePath) || !mediaReadyToPlay)
                loadVideo(valid[0]);
            workspaceStatus.Text = UiText.Format("{0} recording(s) added to project media.", valid.Length);
        }

        private void RefreshEditorModeChrome()
        {
            if (workspaceLayout == null) return;
            bool simple = workspaceLayout.Unified && workspaceMode == WorkspaceMode.Simple;
            quickQueueToggle.Visibility = workspaceLayout.Unified ? Visibility.Visible : Visibility.Collapsed;
            quickQueueToggle.Content = UiText.Format(workspaceLayout.QueueVisible ? "Hide queue ({0})" : "Show queue ({0})",
                videoClips?.Count ?? 0);
            emptyDropSurface.Visibility = workspaceLayout.Unified && !mediaReadyToPlay ? Visibility.Visible : Visibility.Collapsed;
            projectSourcePicker.Visibility = workspaceLayout.Unified && !simple && projectSources.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
