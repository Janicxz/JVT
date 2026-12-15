// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace JVTWpf
{
    internal sealed class WorkspaceLayout
    {
        internal bool Unified = true;
        internal bool InspectorVisible;
        internal bool QueueVisible;
        internal bool VideoFirst = true;
        internal bool DetailedQueue;
        internal double InspectorWidth = 220;
        internal double QueueHeight = 105;

        internal static WorkspaceLayout Load(string path)
        {
            var result = new WorkspaceLayout();
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length < 6 || lines.Length > 8 || lines[0] != "JVT-workspace-1") return result;
                result.Unified = lines[1] != "separate";
                result.InspectorVisible = lines[2] != "hidden";
                result.QueueVisible = lines[3] != "hidden";
                result.InspectorWidth = ReadSize(lines[4], 250, 190, 400);
                result.QueueHeight = ReadSize(lines[5], 155, 94, 420);
                result.DetailedQueue = lines.Length >= 7 && lines[6] == "detailed";
                result.VideoFirst = lines.Length >= 8 && lines[7] == "video-first";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return result;
        }

        private static double ReadSize(string value, double fallback, double min, double max)
        {
            double size;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out size)
                || double.IsNaN(size) || double.IsInfinity(size)) return fallback;
            return Math.Max(min, Math.Min(max, size));
        }

        internal void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, new[] { "JVT-workspace-1", Unified ? "unified" : "separate",
                    InspectorVisible ? "visible" : "hidden", QueueVisible ? "visible" : "hidden",
                    InspectorWidth.ToString(CultureInfo.InvariantCulture), QueueHeight.ToString(CultureInfo.InvariantCulture),
                    DetailedQueue ? "detailed" : "compact", VideoFirst ? "video-first" : "classic-controls" });
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    public partial class MainWindow
    {
        private WorkspaceLayout workspaceLayout;
        private string workspaceSettingsPath;
        private string simpleWorkspaceSettingsPath;
        private string workspaceModePreferencePath;
        private WorkspaceMode workspaceMode;
        private bool updatingMode;
        private SequencePreviewWindow dockedSequence;
        private StackPanel workspaceClipTools;
        private Border workspaceInspector;
        private double? separateWidth, separateHeight, unifiedWidth, unifiedHeight;
        private bool switchingPreview;
        private bool? compactSourceChrome;
        private string preferredUiLanguage;
        private readonly Dictionary<string, MenuItem> uiLanguageItems = new Dictionary<string, MenuItem>(StringComparer.Ordinal);
        private readonly Dictionary<string, RadioButton> uiLanguageSettings = new Dictionary<string, RadioButton>(StringComparer.Ordinal);
        private TextBlock uiLanguageStatus;
        internal string LanguagePreferenceFile { get; set; }
        private Task sequenceRelease = Task.CompletedTask;

        private void InitializeWorkspace(string settingsPath, WorkspaceMode initialMode)
        {
            workspaceSettingsPath = settingsPath ?? Path.Combine(AppPaths.Settings, "workspace.txt");
            simpleWorkspaceSettingsPath = Path.Combine(Path.GetDirectoryName(workspaceSettingsPath),
                Path.GetFileNameWithoutExtension(workspaceSettingsPath) + "-simple.txt");
            workspaceModePreferencePath = Path.Combine(Path.GetDirectoryName(workspaceSettingsPath), "workspace-mode.txt");
            workspaceMode = initialMode;
            workspaceLayout = ReadModeLayout(workspaceMode, WorkspaceLayout.Load(workspaceSettingsPath).Unified);
            InitializeAdvancedDestinations();
            simpleModeButton.Checked += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Simple);
            advancedModeButton.Checked += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Advanced);
            simpleModeView.Click += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Simple);
            advancedModeView.Click += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Advanced);
            simpleModeSettings.Click += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Simple);
            advancedModeSettings.Click += (s, e) => ChangeWorkspaceMode(WorkspaceMode.Advanced);
            separateWidth = Width;
            separateHeight = Height;
            unifiedWidth = 1200;
            unifiedHeight = 740;

            workspaceClipTools = new StackPanel();
            var inspector = new StackPanel { Margin = new Thickness(12, 9, 12, 8) };
            inspector.Children.Add(new TextBlock { Text = UiText.Get("Clip inspector"), FontSize = 17, FontWeight = FontWeights.SemiBold });
            var selection = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
            selection.SetBinding(TextBlock.TextProperty, new Binding("OutputName")
            { TargetNullValue = UiText.Get("Select a clip in the queue."), FallbackValue = UiText.Get("Select a clip in the queue.") });
            inspector.Children.Add(selection);
            foreach (var field in new[] { new[] { "In", "Start" }, new[] { "Out", "End" }, new[] { "Duration", "Length" },
                new[] { "Crop", "CropSummary" }, new[] { "Effects", "EffectsSummary" }, new[] { "Audio", "AudioMixSummary" } })
            {
                var line = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4) };
                line.SetBinding(TextBlock.TextProperty, new Binding(field[1]) { StringFormat = UiText.Get(field[0]) + "  {0}", FallbackValue = "",
                    Converter = new UiTextConverter() });
                inspector.Children.Add(line);
            }
            workspaceClipTools.Margin = new Thickness(0, 10, 0, 0);
            inspector.Children.Add(workspaceClipTools);
            workspaceInspector = new Border
            {
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = inspector }
            };
            workspaceInspector.SetResourceReference(Border.BackgroundProperty, "UiSurface");
            workspaceInspector.SetResourceReference(Border.BorderBrushProperty, "UiBorder");
            workspaceInspector.BorderThickness = new Thickness(1, 0, 0, 0);
            inspectorHost.Content = workspaceInspector;

            Action openRecording = () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = UiText.Get("Open recording"),
                    Filter = UiText.Get("Video files") + "|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.wmv;*.flv;*.ts|" + UiText.Get("All files") + "|*.*" };
                if (picker.ShowDialog(this) == true) OpenProjectSource(picker.FileName);
            };
            openRecordingMenu.Click += (s, e) => openRecording();
            openSessionMenu.Click += (s, e) => openSessionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            saveSessionMenu.Click += (s, e) => saveSessionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            explicitMarkedExportMenu.Click += (s, e) => StartExplicitSourceExport(false);
            explicitFullExportMenu.Click += (s, e) => StartExplicitSourceExport(true);
            fileMenu.SubmenuOpened += (s, e) =>
            {
                explicitMarkedExportMenu.IsEnabled = MarkedRangeForQuickExport() != null;
                explicitFullExportMenu.IsEnabled = FullRecordingForExport() != null;
            };
            relinkSessionMenu.Click += (s, e) => relinkSessionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            recoverSessionMenu.Click += (s, e) => recoverSessionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            emptyOpenVideo.Click += (s, e) => openRecording();
            emptyLoadNewest.Command = LoadNewestRecordingCommand;
            quickQueueToggle.Click += (s, e) =>
            {
                workspaceLayout.QueueVisible = !workspaceLayout.QueueVisible;
                ApplyWorkspaceGeometry();
                SaveWorkspaceLayout();
            };
            workspaceAdvancedEdits.Click += (s, e) =>
            {
                ChangeWorkspaceMode(WorkspaceMode.Advanced);
                if (workspaceMode != WorkspaceMode.Advanced) return;
                ShowDestination(WorkspaceDestination.Editor);
                workspaceLayout.QueueVisible = workspaceLayout.InspectorVisible = true;
                var first = videoClips.FirstOrDefault(HasAdvancedEdits);
                if (first != null) managerWindow.dataGridClips.SelectedItem = first;
                ApplyWorkspaceGeometry();
                SaveWorkspaceLayout();
            };
            editHistory.Changed += RefreshEditorModeChrome;
            projectSourcePicker.ItemsSource = projectSources;
            projectSourcePicker.SelectionChanged += OpenPickedProjectSource;
            detachSourceMenu.Click += (s, e) => ToggleDetachedPreview();
            dockSourceButton.Click += (s, e) => DockSourcePreview();
            unifiedLayoutMenu.Click += (s, e) => RequestWorkspaceLayout(true, true);
            separateLayoutMenu.Click += (s, e) => RequestWorkspaceLayout(false, true);
            recordingSetupMenu.Click += (s, e) =>
            {
                var wizard = new RecordingSetupWizard { Owner = this };
                if (wizard.ShowDialog() == true) RefreshRecordingWatchers();
            };
            aboutLicenseMenu.Click += (s, e) => ShowLicense();
            quickStartGuideMenu.Click += (s, e) => ShowQuickStartGuide();
            interactiveTourMenu.Click += (s, e) => ShowEditorTour();
            ffmpegSetupMenu.Click += (s, e) => new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot) { Owner = this }.ShowDialog();
            preferredUiLanguage = UiText.Language;
            InitializeLanguageMenu();
            sourceTab.Checked += (s, e) => ShowSourcePreview();
            sequenceTab.Checked += (s, e) => ShowDockedSequence();
            workspaceRenderedPreview.Click += (s, e) => { EnsureWorkspaceManager(); managerWindow.OpenRenderedPreview(); };
            toggleInspectorMenu.Click += (s, e) =>
            {
                workspaceLayout.InspectorVisible = toggleInspectorMenu.IsChecked;
                ApplyWorkspaceGeometry();
                SaveWorkspaceLayout();
            };
            toggleQueueMenu.Click += (s, e) =>
            {
                workspaceLayout.QueueVisible = toggleQueueMenu.IsChecked;
                ApplyWorkspaceGeometry();
                SaveWorkspaceLayout();
            };
            detailedQueueMenu.Click += (s, e) =>
            {
                if (!CommitQueueEdit())
                {
                    UpdateWorkspaceMenu();
                    return;
                }
                workspaceLayout.DetailedQueue = detailedQueueMenu.IsChecked;
                managerWindow?.SetCompactColumns(!workspaceLayout.DetailedQueue);
                SaveWorkspaceLayout();
            };
            sourceDetailsToggle.Checked += (s, e) => ApplySourceChrome();
            sourceDetailsToggle.Unchecked += (s, e) => ApplySourceChrome();
            resetWorkspaceMenu.Click += (s, e) =>
            {
                var defaults = new WorkspaceLayout();
                workspaceLayout.InspectorWidth = defaults.InspectorWidth;
                workspaceLayout.QueueHeight = defaults.QueueHeight;
                workspaceLayout.InspectorVisible = defaults.InspectorVisible;
                workspaceLayout.QueueVisible = defaults.QueueVisible;
                workspaceLayout.DetailedQueue = defaults.DetailedQueue;
                workspaceLayout.VideoFirst = defaults.VideoFirst;
                compactSourceChrome = null;
                managerWindow?.SetCompactColumns(true);
                ApplyWorkspaceGeometry();
                SaveWorkspaceLayout();
            };
            inspectorSplitter.DragCompleted += (s, e) =>
            {
                workspaceLayout.InspectorWidth = Math.Max(190, Math.Min(400, inspectorColumn.ActualWidth));
                SaveWorkspaceLayout();
            };
            queueSplitter.DragCompleted += (s, e) =>
            {
                workspaceLayout.QueueHeight = Math.Max(94, Math.Min(420, queueRow.ActualHeight));
                SaveWorkspaceLayout();
            };

            // Instantiate only the wanted host. The source playback surface never moves.
            if (workspaceLayout.Unified)
            {
                ResizeWorkspaceWindow(true);
                EnsureWorkspaceManager();
            }
            SizeChanged += (sender, args) => UpdatePreviewMinimum();
            RestoreTimelineVisibility();
            ApplyWorkspaceGeometry();
        }

        private WorkspaceLayout ReadModeLayout(WorkspaceMode mode, bool unified)
        {
            var layout = WorkspaceLayout.Load(mode == WorkspaceMode.Simple ? simpleWorkspaceSettingsPath : workspaceSettingsPath);
            layout.Unified = unified;
            return layout;
        }

        private void ChangeWorkspaceMode(WorkspaceMode next)
        {
            if (updatingMode) return;
            if (next != workspaceMode &&
                ((managerWindow != null && !managerWindow.CanChangeHost) || !CommitQueueEdit()))
            {
                workspaceStatus.Text = sessionStatus.Text = UiText.Get("Finish editing the clip before switching modes.");
                RefreshModeChoices();
                return;
            }
            try { WorkspaceModePreference.Save(workspaceModePreferencePath, next); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                workspaceStatus.Text = sessionStatus.Text = UiText.Get("Couldn't save the workspace mode: ") + ex.Message;
                RefreshModeChoices();
                return;
            }
            if (next == workspaceMode) { RefreshModeChoices(); return; }
            bool unified = workspaceLayout.Unified;
            if (next == WorkspaceMode.Simple && currentDestination != WorkspaceDestination.Editor)
            {
                rememberedAdvancedDestination = currentDestination;
                ShowDestination(WorkspaceDestination.Editor);
            }
            workspaceMode = next;
            workspaceLayout = ReadModeLayout(next, unified);
            compactSourceChrome = null;
            RestoreTimelineVisibility();
            if (unified) managerWindow?.SetCompactColumns(!workspaceLayout.DetailedQueue);
            ApplyWorkspaceGeometry();
            if (unified && next == WorkspaceMode.Advanced && rememberedAdvancedDestination != WorkspaceDestination.Editor)
                ShowDestination(rememberedAdvancedDestination);
        }

        private void RefreshModeChoices()
        {
            updatingMode = true;
            bool simple = workspaceMode == WorkspaceMode.Simple;
            simpleModeButton.IsChecked = simpleModeView.IsChecked = simpleModeSettings.IsChecked = simple;
            advancedModeButton.IsChecked = advancedModeView.IsChecked = advancedModeSettings.IsChecked = !simple;
            updatingMode = false;
        }

        private void EnsureWorkspaceManager()
        {
            if (managerWindow == null) CreateWorkspaceManager();
            managerWindow.DockIn(this, queueHost, exportHost, workspaceClipTools);
            managerWindow.ShowDockedSequence = ShowDockedSequence;
            managerWindow.ShowDockedExports = () => TryShowAdvancedDestination(WorkspaceDestination.Exports);
            managerWindow.SetCompactColumns(!workspaceLayout.DetailedQueue);
            workspaceInspector.SetBinding(FrameworkElement.DataContextProperty,
                new Binding("SelectedItem") { Source = managerWindow.dataGridClips });
        }

        private bool RequestWorkspaceLayout(bool unified, bool persist)
        {
            if (workspaceLayout.Unified == unified)
            {
                UpdateWorkspaceMenu();
                return true;
            }
            if (ExportQueue.Shared.HasWork || (managerWindow != null &&
                (managerWindow.IsExporting || !managerWindow.CanChangeHost)) || dockedSequence != null || !sequenceRelease.IsCompleted)
            {
                string message = UiText.Get("Finish exports or return from the open clip tool or sequence preview, then switch layouts.");
                workspaceStatus.Text = message;
                sessionStatus.Text = message;
                if (persist) MessageBox.Show(this, message, UiText.Get("Workspace layout"), MessageBoxButton.OK, MessageBoxImage.Information);
                UpdateWorkspaceMenu();
                return false;
            }
            if (!CommitQueueEdit())
            {
                UpdateWorkspaceMenu();
                return false;
            }

            if (!unified) ShowDestination(WorkspaceDestination.Editor);
            ResizeWorkspaceWindow(unified);
            workspaceLayout.Unified = unified;
            if (unified) EnsureWorkspaceManager();
            else if (managerWindow != null)
            {
                BindingOperations.ClearBinding(workspaceInspector, FrameworkElement.DataContextProperty);
                managerWindow.ReleaseDock();
                managerWindow.Show();
                Activate();
            }
            ApplyWorkspaceGeometry();
            workspaceStatus.Text = "";
            if (persist) SaveWorkspaceLayout();
            return true;
        }

        private void ResizeWorkspaceWindow(bool unified)
        {
            if (unified) { separateWidth = Width; separateHeight = Height; }
            else { unifiedWidth = Width; unifiedHeight = Height; }
            var work = SystemParameters.WorkArea;
            MinHeight = unified ? Math.Min(490, work.Height) : 250;
            Width = Math.Min(work.Width, (unified ? unifiedWidth : separateWidth) ?? 900);
            Height = Math.Min(work.Height, (unified ? unifiedHeight : separateHeight) ?? 565);
        }

        private void UpdateWorkspaceMinimums()
        {
            if (workspaceLayout == null) return;
            MinHeight = workspaceLayout.Unified ? Math.Min(SystemParameters.WorkArea.Height, visualTimelineToggle.IsChecked == true ? 550 : 490)
                : visualTimelineToggle.IsChecked == true ? 430 : 250;
        }

        private void UpdatePreviewMinimum()
        {
            if (workspaceLayout == null) return;
            double height = ActualHeight > 0 ? ActualHeight : Height;
            previewRow.MinHeight = !workspaceLayout.Unified ? 0 : height < 575 ? 172 : 262;
        }

        private void ApplyWorkspaceGeometry()
        {
            bool unified = workspaceLayout.Unified;
            bool inspector = unified && workspaceMode == WorkspaceMode.Advanced && workspaceLayout.InspectorVisible;
            bool queue = unified && workspaceLayout.QueueVisible;
            previewTabs.Visibility = unified ? Visibility.Visible : Visibility.Collapsed;
            inspectorHost.Visibility = inspectorSplitter.Visibility = inspector ? Visibility.Visible : Visibility.Collapsed;
            queueHost.Visibility = queueSplitter.Visibility = queue ? Visibility.Visible : Visibility.Collapsed;
            exportHost.Visibility = unified ? Visibility.Visible : Visibility.Collapsed;
            inspectorColumn.MinWidth = inspector ? 190 : 0;
            inspectorColumn.MaxWidth = inspector ? 400 : double.PositiveInfinity;
            inspectorColumn.Width = new GridLength(inspector ? workspaceLayout.InspectorWidth : 0);
            inspectorDividerColumn.Width = new GridLength(inspector ? 6 : 0);
            UpdatePreviewMinimum();
            queueRow.MinHeight = queue ? 94 : 0;
            queueRow.MaxHeight = queue ? Math.Min(420, Math.Max(110, SystemParameters.WorkArea.Height * 0.39)) : double.PositiveInfinity;
            queueRow.Height = new GridLength(queue ? workspaceLayout.QueueHeight : 0);
            queueDividerRow.Height = new GridLength(queue ? 6 : 0);
            buttonEncode.Content = unified ? UiText.Get("Queue") : UiText.Get("Encode");
            bool compact = unified && (workspaceMode == WorkspaceMode.Simple || workspaceLayout.VideoFirst);
            if (compactSourceChrome != compact)
            {
                compactSourceChrome = compact;
                sourceDetailsToggle.Visibility = compact && workspaceMode == WorkspaceMode.Advanced ? Visibility.Visible : Visibility.Collapsed;
                sourceDetailsToggle.IsChecked = !compact;
                ApplySourceChrome();
            }
            var simple = workspaceMode == WorkspaceMode.Simple && unified;
            managerWindow?.SetCompactExportToolbar(unified);
            sourceDetailsToggle.Visibility = compact && !simple ? Visibility.Visible : Visibility.Collapsed;
            if (simple) sourceDetailsToggle.IsChecked = false;
            workspaceRenderedPreview.Visibility = simple ? Visibility.Collapsed : Visibility.Visible;
            recentRecordingsButton.Visibility = explorerSetupButton.Visibility =
                sourceProxyButton.Visibility = simple ? Visibility.Collapsed : Visibility.Visible;
            RefreshEditorModeChrome();
            RefreshAdvancedDestinations();
            UpdateWorkspaceMinimums();
            UpdateWorkspaceMenu();
        }

        private void ApplySourceChrome()
        {
            var visibility = sourceDetailsToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            highlightToolbar.Visibility = sessionToolbar.Visibility = visibility;
            precisionToolbar.Visibility = fastStatus.Visibility = precisionCut.Visibility = visibility;
        }

        private void UpdateWorkspaceMenu()
        {
            unifiedLayoutMenu.IsChecked = workspaceLayout.Unified;
            separateLayoutMenu.IsChecked = !workspaceLayout.Unified;
            resetWorkspaceMenu.IsEnabled = toggleQueueMenu.IsEnabled = workspaceLayout.Unified;
            toggleInspectorMenu.IsEnabled = workspaceLayout.Unified && workspaceMode == WorkspaceMode.Advanced;
            RefreshModeChoices();
            toggleInspectorMenu.IsChecked = workspaceLayout.InspectorVisible;
            toggleQueueMenu.IsChecked = workspaceLayout.QueueVisible;
            detailedQueueMenu.IsEnabled = workspaceLayout.Unified;
            detailedQueueMenu.IsChecked = workspaceLayout.DetailedQueue;
        }

        private void InitializeLanguageMenu()
        {
            foreach (var language in UiText.AvailableLanguages)
            {
                var menu = language.Code == UiText.English ? englishLanguageMenu
                    : language.Code == UiText.Finnish ? finnishLanguageMenu : new MenuItem { IsCheckable = true };
                menu.Header = language.NativeName;
                AutomationProperties.SetAutomationId(menu, "uiLanguage-" + language.Code);
                menu.Click += (s, e) => SelectLanguage(language.Code);
                uiLanguageItems.Add(language.Code, menu);
                if (menu != englishLanguageMenu && menu != finnishLanguageMenu) viewLanguageMenu.Items.Add(menu);
            }
            UpdateLanguageMenu();
        }

        private void UpdateLanguageMenu()
        {
            foreach (var choice in uiLanguageItems) choice.Value.IsChecked = choice.Key == preferredUiLanguage;
            foreach (var choice in uiLanguageSettings) choice.Value.IsChecked = choice.Key == preferredUiLanguage;
        }

        private void SelectLanguage(string language)
        {
            try
            {
                if (preferredUiLanguage != language)
                {
                    UiText.SavePreference(language, LanguagePreferenceFile);
                    preferredUiLanguage = language;
                }
                SetUiLanguageStatus(UiText.Get(language == UiText.Language
                    ? "The selected language is already in use."
                    : "Restart JVT to apply the selected language."));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetUiLanguageStatus(UiText.Get("Couldn't save the language preference: ") + ex.Message);
            }
            finally { UpdateLanguageMenu(); }
        }

        private void SetUiLanguageStatus(string value)
        {
            workspaceStatus.Text = sessionStatus.Text = value;
            if (uiLanguageStatus != null) uiLanguageStatus.Text = value;
        }

        private void SaveWorkspaceLayout()
        {
            try
            {
                if (workspaceMode == WorkspaceMode.Simple)
                {
                    workspaceLayout.Save(simpleWorkspaceSettingsPath);
                    // The separate-window preference belongs to the host, not to one mode.
                    var advanced = WorkspaceLayout.Load(workspaceSettingsPath);
                    if (advanced.Unified != workspaceLayout.Unified)
                    {
                        advanced.Unified = workspaceLayout.Unified;
                        advanced.Save(workspaceSettingsPath);
                    }
                }
                else workspaceLayout.Save(workspaceSettingsPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                workspaceStatus.Text = sessionStatus.Text = UiText.Get("Couldn't save the workspace layout: ") + ex.Message;
            }
        }

        private void ShowDockedSequence()
        {
            if (switchingPreview || dockedSequence != null || !workspaceLayout.Unified) return;
            if (!sequenceRelease.IsCompleted)
            {
                sourceTab.IsChecked = true;
                workspaceStatus.Text = UiText.Get("Finishing the previous preview. Try Sequence preview again in a moment.");
                return;
            }
            if (videoClips.Count == 0 || !CommitQueueEdit())
            {
                sourceTab.IsChecked = true;
                workspaceStatus.Text = UiText.Get("Add a clip to preview a sequence.");
                return;
            }
            DockSourcePreview();
            CancelSourceScrub();
            if (sourcePlayback.IsOpen) sourcePlayback.PauseAsync();
            dockedSequence = new SequencePreviewWindow(videoClips);
            managerWindow?.SetStoryboardSequence(dockedSequence);
            sequenceHost.Content = dockedSequence.TakeContentForDock();
            sourcePanel.Visibility = Visibility.Hidden;
            sequenceHost.Visibility = Visibility.Visible;
            sequenceTab.IsChecked = true;
            RefreshDetachMenu();
            workspaceStatus.Text = "";
        }

        private void ShowSourcePreview()
        {
            if (switchingPreview || dockedSequence == null) return;
            switchingPreview = true;
            try
            {
                // Keep the sequence surface attached until the native player has stopped.
                var sequence = dockedSequence;
                dockedSequence = null;
                RefreshDetachMenu();
                managerWindow?.SetStoryboardSequence(null);
                sequenceRelease = ReleaseSequenceAsync(sequence);
                sequenceHost.Visibility = Visibility.Collapsed;
                sourcePanel.Visibility = Visibility.Visible;
                sourceTab.IsChecked = true;
            }
            finally { switchingPreview = false; }
        }

        private async Task ReleaseSequenceAsync(SequencePreviewWindow sequence)
        {
            try { await sequence.StopPlayback().ConfigureAwait(false); }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        sequence.Close();
                        sequenceHost.Content = null;
                    }).Task.ConfigureAwait(false);
            }
        }
    }
}
