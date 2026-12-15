using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Globalization;
using System.Windows.Threading;
using Path = System.IO.Path;
using System.Threading;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;



namespace JVTWpf
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // TODO: FIXME: random crashing on close due to child window (ClipsManager)
        // Add encoder progress bar instead of freezing the UI while ffmpeg is busy.
        // Add support for adding custom audio tracks into the clips (based on audio merging feature)
        // Check if we're rendering same files with same settings again in clipmanager, skip unnecessary encoding jobs.
        public MainWindow() : this(null) { }

        internal MainWindow(string layoutSettingsPath) : this(layoutSettingsPath, WorkspaceMode.Advanced) { }

        internal MainWindow(string layoutSettingsPath, WorkspaceMode initialMode)
        {
            InitializeComponent();
            sourcePlayback = EditorPlayback.Create(false);
            sourceVideoSurface.Child = sourcePlayback.View;
            RegisterName("sourcePlayer", sourcePlayback.View);
            sourcePlayback.BindNativeInput(MainWindow_PreviewKeyDown, MainWindow_Drop, () =>
            {
                detachedSourcePlaceholder.Visibility = Visibility.Collapsed;
                RefreshDetachMenu();
            });
            InitializeVisualTimeline();
            InitializeSourceScrubbing();
            InitializePrecision();
            InitializeProxy();
            explorerSetupButton.Click += (sender, args) => new ExplorerSetupWindow { Owner = this }.ShowDialog();
            videoClips = new EditingQueue(editHistory, Enumerable.Empty<VideoClip>());
            editHistory.Changed += RefreshEditHistory;
            undoEditButton.Click += (sender, args) => { if (CommitQueueEdit()) editHistory.Undo(); };
            redoEditButton.Click += (sender, args) => { if (CommitQueueEdit()) editHistory.Redo(); };
            RefreshEditHistory();

            this.Loaded += MainWindow_Loaded;
            recentRecordingsButton.Click += (sender, args) => ShowRecentRecordings();
            loadNewestButton.Command = LoadNewestRecordingCommand;
            CommandBindings.Add(new CommandBinding(LoadNewestRecordingCommand,
                (sender, args) => LoadNewestRecording(true), (sender, args) =>
                { args.CanExecute = !HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject); args.Handled = true; }));
            highlightLength.ItemsSource = HighlightSelection.Lengths.Select(seconds => UiText.Format("{0} sec", seconds)).ToList();
            highlightLength.SelectedIndex = Array.IndexOf(HighlightSelection.Lengths, HighlightSelection.LoadLength());
            highlightLength.SelectionChanged += (sender, args) =>
            {
                if (highlightLength.SelectedIndex >= 0) HighlightSelection.SaveLength(SelectedHighlightLength);
            };
            markHighlightButton.Click += (sender, args) => MarkRecentHighlight();
            exportHighlightButton.Click += (sender, args) => ExportRecentHighlight();
            openSessionButton.Click += (sender, args) => OpenSessionDialog();
            saveSessionButton.Click += (sender, args) => SaveSessionDialog();
            relinkSessionButton.Click += (sender, args) => RelinkSessionDialog();
            recoverSessionButton.Click += (sender, args) =>
            {
                if (ConfirmSessionChange()) OfferRecovery();
            };
            recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            recoveryTimer.Tick += (sender, args) => AutosaveRecovery(false);
            autoSaveSession.Checked += (sender, args) => SetRecoveryPreference(true);
            autoSaveSession.Unchecked += (sender, args) => SetRecoveryPreference(false);
            editHistory.Changed += () => recoveryNeedsWrite = recoveryHasEdits = true;
            Closed += (sender, args) => recoveryLock?.Dispose();
            RefreshRecoveryButton();
            InitializeExportNotifications(layoutSettingsPath == null ? AppPaths.Settings : Path.GetDirectoryName(Path.GetFullPath(layoutSettingsPath)));
            InitializeWorkspace(layoutSettingsPath, initialMode);
            keyboardShortcutsMenu.Click += (sender, args) =>
                new ShortcutWindow(ShortcutMap.Current, ShortcutMap.PreferencePath) { Owner = this }.ShowDialog();
            ShortcutMap.Changed += RefreshShortcutLabels;
            Closed += (sender, args) => ShortcutMap.Changed -= RefreshShortcutLabels;
            RefreshShortcutLabels();
            InitializeUpdateChecks();
        }

        internal string InitialRecording { get; set; }
        internal string EncoderWarning { get; set; }

        private readonly IEditorPlayback sourcePlayback;
        private Task sourceRelease;
        private bool sourceReleaseWait;
        private bool mediaReadyToPlay = false;
        private VideoClip currentClip;
        private readonly ClipEditHistory editHistory = new ClipEditHistory();
        private EditingQueue videoClips;
        ClipsManager managerWindow;
        private RecentRecordingsWindow recordingBrowser;
        private int recordingRequest;
        private bool closing;
        private ClipsManager highlightManager;
        private bool stepping;
        private readonly DispatcherTimer recoveryTimer;
        private ExportPreset sessionPreset;
        private VideoClip restoredSelection;
        private TimeSpan restoredPlayhead;
        private string currentSessionPath;
        private int SelectedHighlightLength
        {
            get { return HighlightSelection.Lengths[Math.Max(0, highlightLength.SelectedIndex)]; }
        }
        internal static readonly RoutedUICommand LoadNewestRecordingCommand =
            new RoutedUICommand("Load newest recording", "LoadNewestRecording", typeof(MainWindow));

        private string currentStartThumbFilename = "";
        private BitmapSource currentStartThumbnail;

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            /*
#if RELEASE
            FileStream fs = new FileStream("consolelog.log", FileMode.Create);
            StreamWriter sw = new StreamWriter(fs);
            sw.AutoFlush = true;
            Console.SetOut(sw);
            Console.SetError(sw);
#endif
*/
            sourcePlayback.Opening += SourcePlayback_MediaOpening;
            sourcePlayback.Ready += SourcePlayback_MediaReady;
            sourcePlayback.PositionChanged += SourcePlayback_PositionChanged;
            sourcePlayback.Failed += (source, failure) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closing) return;
                recordingStatus.Text = UiText.Get("Preview could not open this recording. The older playback runtime may not support its codec.");
                if (!mediaReadyToPlay) RefreshEditorModeChrome();
            }));
            buttonPauseToggle.Click += ButtonPauseToggle_Click;
            this.Drop += MainWindow_Drop;
            buttonClipStart.Click += ButtonClipStart_Click;
            buttonClipEnd.Click += ButtonClipEnd_Click;
            buttonClipAdd.Click += ButtonClipAdd_Click;
            captureFrameButton.Click += (s, args) => OpenFrameCapture();
            buttonMuteToggle.Click += ButtonMuteToggle_Click;
            buttonEncode.Click += ButtonEncode_Click;
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.PreviewMouseWheel += MainWindow_PreviewMouseWheel;
            this.Closing += MainWindow_Closing;
            this.AllowDrop = true;
            RefreshRecordingWatchers();
            Closed += (s, args) => DisposeRecordingWatchers();
            //playerTimeSlider.IsMoveToPointEnabled = true;
            sourcePlayback.EnableSourceLoop();
            if (StartupRecoveryEnabled && InitialRecording == null && File.Exists(EditingSession.RecoveryPath))
            {
                // Loaded can run before WPF has presented the owner. Defer the
                // modal until its main window can be activated and found by UIA.
                ContentRendered += RecoverOnFirstRender;
            }
            else InitializeInitialRecording();
            if (!string.IsNullOrEmpty(EncoderWarning))
            {
                recordingStatus.Text = UiText.Get("Encoder setup needed. Preview still works.");
                recordingStatus.ToolTip = EncoderWarning;
            }


            //managerWindow = new ClipsManager(videoClips);



        }

        private void ShowRecentRecordings()
        {
            if (recordingBrowser != null) { recordingBrowser.Activate(); return; }
            recordingBrowser = new RecentRecordingsWindow(RecordingFolders.DefaultPath, path =>
            {
                OpenProjectSource(path);
                recordingBrowser.Close();
                Activate();
            }, async path =>
            {
                await QueueRecordingAsync(path).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => ButtonEncode_Click(null, null)).Task.ConfigureAwait(false);
            }) { Owner = this };
            recordingBrowser.EnableBatchExport(BatchRecentRecordingsAsync);
            recordingBrowser.Closed += (sender, args) => recordingBrowser = null;
            recordingBrowser.Show();
        }

        private async Task BatchRecentRecordingsAsync(string[] paths)
        {
            if (paths.Length > 32) throw new InvalidOperationException(UiText.Get("Select at most 32 recordings per batch."));
            var origin = recordingBrowser;
            var clips = new List<VideoClip>();
            foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!RecentRecordings.Ready(path))
                    throw new InvalidOperationException(UiText.Get("The recording is still being written or is no longer available."));
                var details = await RecentRecordings.DetailsAsync(path, true, CancellationToken.None).ConfigureAwait(false);
                if (!RecentRecordings.Ready(path))
                    throw new InvalidOperationException(UiText.Get("The recording is still being written or is no longer available."));
                clips.Add(RecentRecordings.BuildClip(path, details, clips.Select(item => item.OutputName)));
            }
            await Dispatcher.InvokeAsync(() =>
            {
                if (closing || recordingBrowser != origin) return Task.CompletedTask;
                ButtonEncode_Click(null, null);
                return managerWindow.ShowBatchAsync(clips.ToArray(), origin);
            }).Task.Unwrap().ConfigureAwait(false);
        }

        private async void LoadNewestRecording(bool interactive)
        {
            int request = ++recordingRequest;
            var settings = RecordingFolders.Load(RecordingFolders.DefaultPath);
            if ((!interactive && !settings.LoadOnStartup) || (settings.Paths.Count == 0 && !interactive)) return;
            if (settings.Paths.Count == 0) { ShowRecentRecordings(); return; }
            if (interactive) recordingStatus.Text = UiText.Get("Checking recording folders…");
            try
            {
                var recording = await Task.Run(() => RecentRecordings.Scan(settings.Paths).FirstOrDefault()).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || request != recordingRequest) return;
                    if (recording != null && RecentRecordings.Ready(recording.Path))
                    {
                        OpenProjectSource(recording.Path);
                        recordingStatus.Text = UiText.Format("Loaded {0}", recording.Name);
                    }
                    else if (interactive) recordingStatus.Text = UiText.Get("No finished recordings found in your folders.");
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (interactive && !closing && request == recordingRequest)
                        recordingStatus.Text = UiText.Get("Couldn't check recordings: ") + ex.Message;
                }).Task.ConfigureAwait(false);
            }
        }

        private void RecoverOnFirstRender(object sender, EventArgs e)
        {
            ContentRendered -= RecoverOnFirstRender;
            InitializeInitialRecording();
        }

        private void InitializeInitialRecording()
        {
            InitializeRecovery();
            if (InitialRecording != null) loadVideo(InitialRecording);
            else if (!recoveryRestoredAtLaunch) LoadNewestRecording(false);
        }

        private async Task QueueRecordingAsync(string path)
        {
            if (!RecentRecordings.Ready(path))
                throw new InvalidOperationException(UiText.Get("The recording is still being written or is no longer available."));
            var queueAtRequest = videoClips;
            var details = await RecentRecordings.DetailsAsync(path, true, CancellationToken.None).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (closing || !ReferenceEquals(videoClips, queueAtRequest)) return;
                var clip = RecentRecordings.BuildClip(path, details, videoClips.Select(item => item.OutputName));
                videoClips.Add(clip);
                recordingStatus.Text = UiText.Format("Queued {0}", Path.GetFileName(path));
            }).Task.ConfigureAwait(false);
        }

        private void OpenSessionDialog()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = UiText.Get("JVT session") + "|*.jvt.json",
                CheckFileExists = true, Title = UiText.Get("Open JVT session") };
            if (dialog.ShowDialog(this) == true && ConfirmSessionChange())
                TrySessionAction(() => OpenSessionFrom(dialog.FileName));
        }

        private void SaveSessionDialog()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = UiText.Get("JVT session") + "|*.jvt.json",
                AddExtension = false, OverwritePrompt = false, Title = UiText.Get("Save JVT session"),
                FileName = currentSessionPath == null ? "Editing session.jvt.json" : Path.GetFileName(currentSessionPath) };
            if (dialog.ShowDialog(this) != true) return;
            string path = dialog.FileName.EndsWith(".jvt.json", StringComparison.OrdinalIgnoreCase)
                ? dialog.FileName : dialog.FileName + ".jvt.json";
            if (File.Exists(path) && MessageBox.Show(this, UiText.Format("Replace {0}?", Path.GetFileName(path)),
                UiText.Get("Save JVT session"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            TrySessionAction(() => SaveSessionTo(path));
        }

        private bool ConfirmSessionChange()
        {
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
            {
                sessionStatus.Text = UiText.Get("Wait for the current export before opening another session.");
                return false;
            }
            return ((videoClips == null || videoClips.Count == 0) && !mediaReadyToPlay && currentClip == null) ||
                MessageBox.Show(this, UiText.Get("Opening another session replaces the current queue and selection. Save them first if needed."),
                    UiText.Get("Open JVT session"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        private void TrySessionAction(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                sessionStatus.Text = ex.Message;
                MessageBox.Show(this, ex.Message, UiText.Get("JVT session"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private EditingSession SnapshotSession()
        {
            string warning;
            var preset = managerWindow == null ? sessionPreset : managerWindow.SessionPreset();
            if (preset == null)
            {
                var defaults = ExportPresets.Load(ExportPresets.DefaultPath, out warning);
                preset = defaults.Items.Single(item => item.Name == defaults.Active);
            }
            VideoClip selection = restoredSelection ?? (currentClip != null && !string.IsNullOrEmpty(currentClip.filePath) &&
                currentClip.End > currentClip.Start ? currentClip : null);
            var snapshot = EditingSession.Capture(videoClips, selection,
                mediaReadyToPlay ? sourcePlayback.ActualPosition : restoredPlayhead, preset);
            snapshot.ProjectSources = projectSources.Select(source => source.Path).ToList();
            return snapshot;
        }

        internal void SaveSessionTo(string path)
        {
            if (string.Equals(Path.GetFullPath(path), EditingSession.RecoveryPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("Choose a different filename for a saved session."));
            SnapshotSession().Save(path);
            updateChangesUnsaved = false;
            currentSessionPath = path;
            MarkRecoverySaved();
            sessionStatus.Text = UiText.Format("Saved {0}", Path.GetFileName(path));
        }

        internal void OpenSessionFrom(string path)
        {
            // Complete validation before touching the current editing state.
            OpenValidatedSession(EditingSession.Load(path), path);
        }

        private void OpenValidatedSession(EditingSession saved, string path)
        {
            bool isRecovery = string.Equals(path, EditingSession.RecoveryPath, StringComparison.OrdinalIgnoreCase);
            var queue = new EditingQueue(editHistory, saved.Clips.Select(clip => clip.ToClip()));
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
                throw new InvalidOperationException(UiText.Get("Wait for the current export before opening another session."));
            ShowSourcePreview();
            managerWindow?.Close();
            highlightManager?.Close();
            recordingRequest++;
            recoveryPlaybackPending = false;
            string previousSource = mediaReadyToPlay ? currentClip?.filePath : null;
            videoClips = queue;
            sourceDrafts.Clear();
            restoringProjectDraft = isRecovery && saved.Selection != null;
            SetProjectSources((saved.ProjectSources ?? new List<string>()).Concat(saved.AllClips().Select(clip => clip.Source)));
            editHistory.Clear();
            sessionPreset = saved.Preset;
            currentSessionPath = isRecovery ? null : path;
            restoredSelection = saved.Selection?.ToClip();
            restoredPlayhead = TimeSpan.FromTicks(saved.PlayheadTicks);
            currentClip = restoredSelection;
            var available = restoredSelection != null && File.Exists(restoredSelection.filePath) ? restoredSelection.filePath
                : restoredSelection == null && !isRecovery ? queue.FirstOrDefault(clip => File.Exists(clip.filePath))?.filePath : null;
            if (available != null)
            {
                if (restoredSelection != null && string.Equals(available, previousSource, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyRestoredSelection();
                    ReadPrecisionSource();
                }
                else OpenVideo(available, pauseOnLoad: isRecovery);
            }
            else
            {
                ResetProxySource(null);
                mediaReadyToPlay = false;
                ResetPrecision();
                if (visualTimelineToggle.IsChecked == true) ResetVisualTimeline();
                if (sourcePlayback.IsOpen) _ = sourcePlayback.CloseAsync();
            }
            if (workspaceLayout.Unified) EnsureWorkspaceManager();
            updateChangesUnsaved = currentSessionPath == null;
            recoveryNeedsWrite = false;
            recoveryHasEdits = isRecovery;
            if (isRecovery) RememberRecoveryPosition(saved);
            ShowSessionSummary(currentSessionPath == null ? UiText.Get("Recovered session") : UiText.Format("Opened {0}", Path.GetFileName(path)));
        }

        private string[] MissingSessionSources()
        {
            var paths = projectSources.Select(source => source.Path).Concat(videoClips.Select(clip => clip.filePath));
            if (currentClip != null) paths = paths.Concat(new[] { currentClip.filePath });
            if (restoredSelection != null) paths = paths.Concat(new[] { restoredSelection.filePath });
            return EditingSession.Missing(paths);
        }

        private void ShowSessionSummary(string prefix)
        {
            int missing = MissingSessionSources().Length;
            sessionStatus.Text = UiText.Format("{0} · {1} queued", prefix, videoClips == null ? 0 : videoClips.Count) +
                (missing == 0 ? "" : UiText.Format(" · {0} missing recording(s)", missing));
        }

        private void RefreshRecoveryButton() { recoverSessionButton.IsEnabled = File.Exists(EditingSession.RecoveryPath); }

        private void RelinkSessionDialog()
        {
            var paths = MissingSessionSources();
            if (paths.Length == 0) { sessionStatus.Text = UiText.Get("All session recordings are available."); return; }
            var window = new RelinkSourcesWindow(paths) { Owner = this };
            window.ShowDialog();
            TrySessionAction(() => ApplySessionRelinks(window.Replacements));
        }

        internal void ApplySessionRelinks(IDictionary<string, string> replacements)
        {
            if (replacements.Count == 0) return;
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
                throw new InvalidOperationException(UiText.Get("Wait for the current export before relinking recordings."));
            foreach (var path in replacements.Values) EditingSession.ValidateRelink(path);
            foreach (var replacement in replacements)
            {
                Tuple<VideoClip, TimeSpan> draft;
                if (!sourceDrafts.TryGetValue(replacement.Key, out draft)) continue;
                sourceDrafts.Remove(replacement.Key);
                draft.Item1.filePath = replacement.Value;
                if (!sourceDrafts.ContainsKey(replacement.Value)) sourceDrafts[replacement.Value] = draft;
            }
            SetProjectSources(projectSources.Select(source =>
                replacements.ContainsKey(source.Path) ? replacements[source.Path] : source.Path).ToArray());
            string previousSelection = currentClip?.filePath;
            var items = videoClips.AsEnumerable();
            if (currentClip != null) items = items.Concat(new[] { currentClip });
            if (restoredSelection != null) items = items.Concat(new[] { restoredSelection });
            foreach (var item in items.Distinct())
            {
                string replacement;
                if (replacements.TryGetValue(item.filePath, out replacement))
                {
                    item.filePath = replacement;
                    item.forceOverwrite = false;
                }
            }
            string relinked;
            if (previousSelection != null && replacements.TryGetValue(previousSelection, out relinked))
            {
                restoredSelection = currentClip;
                loadVideo(relinked);
            }
            ShowSessionSummary(UiText.Get("Relinked recordings"));
        }

        private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (workspaceLayout.Unified || !scrollViewerControls.IsMouseOver) return;
            //Console.WriteLine("Scrolled: " + e.Delta);
            //Console.WriteLine("scrollbar: " + scrollViewerControls.ComputedHorizontalScrollBarVisibility);
            double newWidth = Math.Max((dockPanelPlayerControls.ActualWidth + e.Delta), 0);
            if (newWidth < this.MinWidth)
                newWidth = dockPanelPlayerControls.Width = Double.NaN; // Set to Auto width
            if(scrollViewerControls.ComputedHorizontalScrollBarVisibility == Visibility.Collapsed && e.Delta < 0)
                newWidth = Double.NaN; // Set to Auto width
            dockPanelPlayerControls.Width = newWidth;
           //Console.WriteLine("Width: " + dockPanelPlayerControls.Width);
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Let the waveform picker use arrows and typing without seeking or editing the source.
            if (timelineWaveformTrack.IsKeyboardFocusWithin || timelineWaveformTrack.IsDropDownOpen ||
                ReferenceEquals(e.OriginalSource, timelineWaveformTrack)) return;
            var command = ShortcutMap.Current.Find(e);
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Space && (SpaceBelongsToControl(e.OriginalSource as DependencyObject) ||
                SpaceBelongsToControl(Keyboard.FocusedElement as DependencyObject))) return;
            e.Handled = HandleEditorShortcut(command, key, e.IsRepeat);
        }

        private bool HandleEditorShortcut(EditorCommand command, Key key, bool repeat)
        {
            switch (command)
            {
                case EditorCommand.Undo:
                case EditorCommand.Redo:
                    if (!repeat && CommitQueueEdit())
                    {
                        if (command == EditorCommand.Undo) editHistory.Undo();
                        else editHistory.Redo();
                    }
                    return true;
                case EditorCommand.ExportHighlight:
                    if (!repeat) ExportRecentHighlight();
                    return true;
                case EditorCommand.MarkHighlight:
                    if (!repeat) MarkRecentHighlight();
                    return true;
                case EditorCommand.QuickExport:
                    if (!repeat)
                    {
                        if (workspaceLayout.Unified) EnsureWorkspaceManager();
                        else ButtonEncode_Click(null, null);
                        if (managerWindow != null) managerWindow.RequestQuickExport();
                    }
                    return true;
                case EditorCommand.LoadNewest:
                    if (!repeat) LoadNewestRecordingCommand.Execute(null, this);
                    return true;
            }
            if (dockedSequence != null) return false;
            if (workspaceLayout.Unified && queueHost.IsKeyboardFocusWithin &&
                (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down || key == Key.Space ||
                 key == Key.Home || key == Key.End || key == Key.Delete)) return false;
            if (!mediaReadyToPlay || !sourcePlayback.IsOpen || currentClip == null) return false;
            switch (command)
            {
                case EditorCommand.MarkIn: SetClipStart(); break;
                case EditorCommand.MarkOut: SetClipEnd(); break;
                case EditorCommand.AddClip: if (!repeat) AddClip(); break;
                case EditorCommand.JumpStart: SeekClamped(TimeSpan.Zero); break;
                case EditorCommand.JumpEnd: SeekClamped(SourceTimelineDuration); break;
                case EditorCommand.SeekForward: SeekClamped(sourcePlayback.Position + TimeSpan.FromSeconds(1)); break;
                case EditorCommand.SeekBackward: SeekClamped(sourcePlayback.Position - TimeSpan.FromSeconds(1)); break;
                case EditorCommand.JumpIn: SeekClamped(currentClip.Start); break;
                case EditorCommand.JumpOut: SeekClamped(currentClip.End); break;
                case EditorCommand.StepBack: StepFrame(false); break;
                case EditorCommand.StepForward: StepFrame(true); break;
                case EditorCommand.Faster: ChangeSpeed(1); break;
                case EditorCommand.Slower: ChangeSpeed(-1); break;
                case EditorCommand.NormalSpeed: ChangeSpeed(0); break;
                case EditorCommand.TogglePlayback: if (!repeat) togglePlayerPause(false); break;
                default: return false;
            }
            return true;
        }

        private void RefreshShortcutLabels()
        {
            var map = ShortcutMap.Current;
            buttonClipStart.Content = map.PrimaryLabel(EditorCommand.MarkIn);
            buttonClipStart.ToolTip = map.Label(EditorCommand.MarkIn);
            buttonClipEnd.Content = map.PrimaryLabel(EditorCommand.MarkOut);
            buttonClipEnd.ToolTip = map.Label(EditorCommand.MarkOut);
            buttonClipAdd.Content = map.PrimaryLabel(EditorCommand.AddClip);
            buttonClipAdd.ToolTip = map.Label(EditorCommand.AddClip);
            buttonPauseToggle.ToolTip = map.Label(EditorCommand.TogglePlayback);
            loadNewestButton.ToolTip = map.Label(EditorCommand.LoadNewest);
            markHighlightButton.ToolTip = map.Label(EditorCommand.MarkHighlight);
            exportHighlightButton.ToolTip = map.Label(EditorCommand.ExportHighlight);
            playbackShortcutHint.Text = UiText.Format("Frame: {0} · speed: {1} / {2}",
                map.Describe(EditorCommand.StepBack) + " / " + map.Describe(EditorCommand.StepForward),
                map.Describe(EditorCommand.Faster), map.Describe(EditorCommand.Slower));
            highlightStatus.Text = map.PrimaryLabel(EditorCommand.MarkHighlight) + " · " + map.PrimaryLabel(EditorCommand.ExportHighlight);
            RefreshEditHistory();
        }

        private bool CommitQueueEdit()
        {
            return managerWindow == null || managerWindow.CommitClipEdit();
        }

        private void RefreshEditHistory()
        {
            UpdateHistoryButton(undoEditButton, "Undo", editHistory.UndoName, ShortcutMap.Current.Describe(EditorCommand.Undo));
            UpdateHistoryButton(redoEditButton, "Redo", editHistory.RedoName, ShortcutMap.Current.Describe(EditorCommand.Redo));
            if (mediaReadyToPlay && currentClip != null) UpdateRangeMarkers();
        }

        internal static void UpdateHistoryButton(Button button, string verb, string label, string keys)
        {
            button.IsEnabled = label != null;
            button.ToolTip = label == null ? keys : UiText.Get(verb) + ": " + UiText.Get(label) + " (" + keys + ")";
        }

        private void UpdateRangeMarkers()
        {
            playerTimeSliderCustom.StartSlider.Value = currentClip.Start.TotalMilliseconds;
            playerTimeSliderCustom.EndSlider.Value = currentClip.End.TotalMilliseconds;
            DrawTimelineMarkers(sourcePlayback.Position);
            managerWindow?.RefreshQuickScope();
            fastCheckDelay.Stop();
            if (verifiedKeys != null) fastCheckDelay.Start();
        }

        private void RestoreTrimView(VideoClip clip)
        {
            // Replaying history restores the edit even if its recording is temporarily unavailable.
            if (mediaReadyToPlay && currentClip != null &&
                string.Equals(currentClip.filePath, clip.filePath, StringComparison.OrdinalIgnoreCase))
            {
                currentClip = clip;
                UpdateRangeMarkers();
            }
            else if (File.Exists(clip.filePath))
                SelectQueueClip(clip);
        }

        private void ChangeSpeed(int direction)
        {
            sourcePlayback.Speed = HighlightSelection.NextSpeed(sourcePlayback.Speed, direction);
            playbackSpeedLabel.Text = sourcePlayback.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";
        }

        private void SeekClamped(TimeSpan position)
        {
            var duration = SourceTimelineDuration;
            if (duration > TimeSpan.Zero) sourcePlayback.RequestSeek(HighlightSelection.Clamp(position, duration));
        }

        private async void StepFrame(bool forward)
        {
            if (stepping || sourcePlayback.FrameRate <= 0 ||
                (forward && sourcePlayback.Position >= SourceTimelineDuration) ||
                (!forward && sourcePlayback.Position <= TimeSpan.Zero)) return;
            stepping = true;
            try
            {
                await sourcePlayback.PauseAsync().ConfigureAwait(false);
                var canStep = await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || !sourcePlayback.IsOpen) return false;
                    buttonPauseToggle.Content = UiText.Get("▶ Play");
                    return true;
                }).Task.ConfigureAwait(false);
                if (canStep) await sourcePlayback.StepAsync(forward).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing) highlightStatus.Text = UiText.Get("Couldn't step a frame: ") + ex.Message;
                    }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(new Action(() => stepping = false)).Task.ConfigureAwait(false);
            }
        }

        private bool TryGetHighlight(out TimeSpan start, out TimeSpan end)
        {
            start = end = TimeSpan.Zero;
            if (!mediaReadyToPlay || !CheckActiveProxy() || !sourcePlayback.IsOpen || currentClip == null)
            {
                highlightStatus.Text = UiText.Get("Open a recording first.");
                return false;
            }
            if (!HighlightSelection.TryRange(SourceTimelineDuration, sourcePlayback.Position,
                SelectedHighlightLength, out start, out end))
            {
                highlightStatus.Text = UiText.Get("Move the playhead forward to mark a highlight.");
                return false;
            }
            return true;
        }

        private void MarkRecentHighlight()
        {
            TimeSpan start, end;
            if (!TryGetHighlight(out start, out end)) return;
            currentClip.EditRange(start, end, currentStartThumbnail, editHistory, RestoreTrimView);
            UpdateRangeMarkers();
            highlightStatus.Text = UiText.Format("Marked {0:0.##} seconds.", (end - start).TotalSeconds) + " · "
                + ShortcutMap.Current.PrimaryLabel(EditorCommand.AddClip) + " · " + ShortcutMap.Current.PrimaryLabel(EditorCommand.ExportHighlight);
        }

        private void ExportRecentHighlight()
        {
            if (highlightManager != null)
            {
                highlightManager.Activate();
                highlightStatus.Text = UiText.Get("Close the current highlight export window before starting another.");
                return;
            }
            TimeSpan start, end;
            if (!TryGetHighlight(out start, out end)) return;
            var path = currentClip.filePath;
            string name = string.Format(CultureInfo.InvariantCulture, "{0} - highlight {1}-{2}ms.mp4",
                Path.GetFileNameWithoutExtension(path), (long)start.TotalMilliseconds, (long)end.TotalMilliseconds);
            var clip = new VideoClip { filePath = path, Start = start, End = end, Length = end - start,
                OutputName = name, Encode = true, Volume = 100, HasAudio = currentClip.HasAudio,
                MultiTrackAudio = currentClip.MultiTrackAudio, inputFileCodec = currentClip.inputFileCodec,
                thumbnail = currentStartThumbnail, CustomAudio = currentClip.CustomAudio, Crop = currentClip.Crop, Effects = currentClip.Effects, forceOverwrite = false };
            if (!sourcePlayback.IsPaused) togglePlayerPause(true);
            if (workspaceLayout.Unified)
            {
                EnsureWorkspaceManager();
                managerWindow.ExportHighlight(clip);
                return;
            }
            var window = new ClipsManager(new ObservableCollection<VideoClip> { clip }, ExportPresets.DefaultPath, sessionPreset) { Owner = this, Title = UiText.Get("Quick highlight export") };
            highlightManager = window;
            window.Closed += (sender, args) => highlightManager = null;
            window.Show();
            window.RequestQuickExportAfterEncoderCheck();
        }

        private bool exitingAfterExports;

        private async void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (ExportQueue.Shared.HasWork)
            {
                e.Cancel = true;
                if (exitingAfterExports) return;
                if (MessageBox.Show(this, UiText.Get("Cancel pending and running exports and exit? Completed files are kept."),
                    UiText.Get("JVT exports"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                exitingAfterExports = true;
                recordingStatus.Text = UiText.Get("Stopping exports before closing…");
                await ExportQueue.Shared.CancelAll().ConfigureAwait(false);
                await Dispatcher.InvokeAsync(new Action(Close)).Task.ConfigureAwait(false);
                return;
            }
            ShowSourcePreview();
            if (!sequenceRelease.IsCompleted)
            {
                e.Cancel = true;
                await sequenceRelease.ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => { if (!closing) Close(); }).Task.ConfigureAwait(false);
                return;
            }
            if (sourceRelease == null)
            {
                AutosaveRecovery(true);
                managerWindow?.Close();
                DockSourcePreview();
                StopTimelineRequest();
                ResetProxySource(null);
                ResetPrecision();
                loopTimer.Stop();
                recoveryTimer.Stop();
                closing = true;
                recordingRequest++;
                sourceRelease = sourcePlayback.ReleaseAsync();
            }
            if (!sourceRelease.IsCompleted)
            {
                e.Cancel = true;
                if (sourceReleaseWait) return;
                sourceReleaseWait = true;
                await sourceRelease.ConfigureAwait(false);
                await Dispatcher.InvokeAsync(new Action(Close)).Task.ConfigureAwait(false);
            }
        }

        private void ButtonEncode_Click(object sender, RoutedEventArgs e)
        {
            if (workspaceLayout.Unified)
            {
                EnsureWorkspaceManager();
                if (sender != null)
                {
                    if (!workspaceLayout.QueueVisible)
                    {
                        workspaceLayout.QueueVisible = true;
                        ApplyWorkspaceGeometry();
                        SaveWorkspaceLayout();
                    }
                    managerWindow?.dataGridClips.Focus();
                }
                return;
            }
            if (managerWindow != null)
            {
                managerWindow.Activate();
                return;
            }
            if (!sourcePlayback.IsPaused) togglePlayerPause(true);
            CreateWorkspaceManager();
            managerWindow.Show();
        }

        internal VideoClip MarkedRangeForQuickExport()
        {
            if (!workspaceLayout.Unified || currentDestination != WorkspaceDestination.Editor ||
                !mediaReadyToPlay || dockedSequence != null || currentClip == null || !File.Exists(currentClip.filePath))
                return null;
            var duration = SourceTimelineDuration;
            var from = currentClip.Start;
            var to = currentClip.End;
            // Do not mistake the default 0-to-end handles for an explicit export selection.
            if (from < TimeSpan.Zero || to > duration || to <= from || (from == TimeSpan.Zero && to == duration)) return null;
            var clip = currentClip.CopyForEditingOrExport();
            clip.Encode = true;
            clip.Merge = false;
            clip.Length = to - from;
            clip.forceOverwrite = false;
            clip.OutputName = string.Format(CultureInfo.InvariantCulture, "{0} - selection {1}-{2}ms.mp4",
                Path.GetFileNameWithoutExtension(clip.filePath), (long)from.TotalMilliseconds, (long)to.TotalMilliseconds);
            return clip;
        }

        internal VideoClip FullRecordingForExport()
        {
            if (!workspaceLayout.Unified || currentDestination != WorkspaceDestination.Editor ||
                !mediaReadyToPlay || dockedSequence != null || currentClip == null || !File.Exists(currentClip.filePath))
                return null;
            var duration = SourceTimelineDuration;
            if (duration <= TimeSpan.Zero) return null;
            return new VideoClip
            {
                filePath = currentClip.filePath, Start = TimeSpan.Zero, End = duration, Length = duration,
                OutputName = Path.GetFileNameWithoutExtension(currentClip.filePath) + " - full recording.mp4",
                Volume = 100, Encode = true, HasAudio = originalSourceAudio, MultiTrackAudio = originalSourceStreams >= 3,
                inputFileCodec = originalSourceCodec, forceOverwrite = false
            };
        }

        private void StartExplicitSourceExport(bool entireRecording)
        {
            var clip = entireRecording ? FullRecordingForExport() : MarkedRangeForQuickExport();
            if (clip == null) return;
            if (entireRecording && clip.Length >= TimeSpan.FromMinutes(10) &&
                MessageBox.Show(this, UiText.Format("Export all {0} of this recording using the active preset?",
                    SequencePreviewWindow.Clock(clip.Length)), UiText.Get("Export entire recording…"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            EnsureWorkspaceManager();
            managerWindow.ExportHighlight(clip);
        }

        private void CreateWorkspaceManager()
        {
            managerWindow = new ClipsManager(videoClips, ExportPresets.DefaultPath, sessionPreset)
            {
                QueueRecording = QueueRecordingAsync,
                PauseForMixer = () => sourcePlayback.PauseAsync(),
                StoryboardSourceSeek = SeekStoryboardSource,
                MarkedRangeProvider = MarkedRangeForQuickExport,
                SourcePlayhead = clip => dockedSequence == null && mediaReadyToPlay && sourcePlayback.IsOpen &&
                    string.Equals(currentClip?.filePath, clip.filePath, StringComparison.OrdinalIgnoreCase)
                    ? sourcePlayback.ActualPosition : (TimeSpan?)null
            };
            managerWindow.Closed += ManagerWindow_Closed;
            managerWindow.dataGridClips.SelectionChanged += DataGridClips_SelectionChanged;
            managerWindow.OnEncodingBegin += ManagerWindow_OnEncodingBegin;
        }

        private void ManagerWindow_OnEncodingBegin(object sender, EventArgs e)
        {
            Console.WriteLine("Received encoding begin event, pausing video.");
            sourcePlayback.PauseAsync();
        }

        private void ButtonEncode_Click1(object sender, RoutedEventArgs e)
        {
            sourcePlayback.PauseAsync();
        }

        private bool requestClipLoad = false;
        private void DataGridClips_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid?.SelectedItems.Count != 1) return;
            var selectedClip = grid.SelectedItem as VideoClip;
            if (dockedSequence == null && managerWindow?.HasStoryboardSequence != true && selectedClip != null && !ReferenceEquals(currentClip, selectedClip) && File.Exists(selectedClip.filePath))
                SelectQueueClip(selectedClip);
        }

        private VideoClip storyboardPendingClip;
        private TimeSpan storyboardPendingPosition;

        private void SeekStoryboardSource(VideoClip clip, TimeSpan position)
        {
            if (!ReferenceEquals(currentClip, clip)) SelectQueueClip(clip);
            if (mediaReadyToPlay && sourcePlayback.IsOpen)
            {
                storyboardPendingClip = null;
                SeekClamped(position);
            }
            else
            {
                storyboardPendingClip = clip;
                storyboardPendingPosition = position;
            }
        }

        private void SelectQueueClip(VideoClip clip)
        {
            var sameSource = mediaReadyToPlay && currentClip != null &&
                string.Equals(currentClip.filePath, clip.filePath, StringComparison.OrdinalIgnoreCase);
            if (!sameSource) loadVideo(clip.filePath);
            currentClip = clip;
            requestClipLoad = true;
            if (sameSource)
            {
                UpdateInterface();
                SeekClamped(clip.Start);
            }
        }

        private void ManagerWindow_Closed(object sender, EventArgs e)
        {
            try { if (managerWindow != null) sessionPreset = managerWindow.SessionPreset(); }
            catch (InvalidDataException) { }
            managerWindow.Closed -= ManagerWindow_Closed;
            managerWindow.dataGridClips.SelectionChanged -= DataGridClips_SelectionChanged;
            managerWindow.OnEncodingBegin -= ManagerWindow_OnEncodingBegin;
            managerWindow = null;
        }

        private void ButtonMuteToggle_Click(object sender, RoutedEventArgs e)
        {
            if(sourcePlayback.Volume == 1)
            {
                buttonMuteToggle.Content = UiText.Get("🔊 Unmute");
                sourcePlayback.Volume = 0;
            }
            else
            {
                buttonMuteToggle.Content = UiText.Get("🔇 Mute");
                sourcePlayback.Volume = 1;
            }
        }

        private void SourcePlayback_MediaOpening(object sender, EventArgs e)
        {
            Console.WriteLine("Opening media");
            mediaReadyToPlay = false;
        }

        private void ButtonClipAdd_Click(object sender, RoutedEventArgs e)
        {
            AddClip();
        }

        private void AddClip()
        {
            if (!mediaReadyToPlay || !CheckActiveProxy())
            {
                Console.WriteLine("No media loaded yet. Can't add clip");
                return;
            }
            // The queued clip and the next draft must have independent state.
            var newClip = currentClip.CopyForEditingOrExport();
            checkFileForDuplicate(newClip);
            newClip.Length = newClip.End - newClip.Start;
            if (newClip.thumbnail == null && newClip.filePath == currentStartThumbFilename)
                newClip.thumbnail = currentStartThumbnail;
            videoClips.Add(newClip);
            requestClipLoad = false;
            resetInterface();
        }

        private void ButtonClipEnd_Click(object sender, RoutedEventArgs e)
        {
            SetClipEnd();
        }

        private void SetClipEnd()
        {
            if (!mediaReadyToPlay || !CheckActiveProxy())
            {
                Console.WriteLine("No media loaded yet. Can't select clip end");
                return;
            }
            var end = sourcePlayback.Position;
            if (end <= currentClip.Start) return;
            end = ResolveCut(end, false);
            currentClip.EditRange(currentClip.Start, end, currentClip.thumbnail, editHistory, RestoreTrimView);
            UpdateRangeMarkers();
        }

        private void ButtonClipStart_Click(object sender, RoutedEventArgs e)
        {
            SetClipStart();
        }
        private void SetClipStart()
        {
            if (!mediaReadyToPlay || !CheckActiveProxy())
            {
                Console.WriteLine("No media loaded yet. Can't select clip start");
                return;
            }
            var start = sourcePlayback.Position;
            if (start >= currentClip.End) return;
            start = ResolveCut(start, true);
            if (start == currentClip.Start) return;
            var thumbnail = CapturePlayerThumbnail() ?? currentClip.thumbnail;
            currentClip.EditRange(start, currentClip.End, thumbnail, editHistory, RestoreTrimView);
            UpdateRangeMarkers();
        }

        private BitmapSource CapturePlayerThumbnail()
        {
            if (activeProxy != null || proxySwitching != null) return null;
            if (!sourcePlayback.CanMirrorVisual) return sourcePlayback.Snapshot(320);
            Size playerSize = sourcePlayback.View.RenderSize;
            if (playerSize.Width < 1 || playerSize.Height < 1) return null;
            double scale = Math.Min(1, 200 / playerSize.Width);
            var bmp = new RenderTargetBitmap(Math.Max(1, (int)(playerSize.Width * scale)),
                Math.Max(1, (int)(playerSize.Height * scale)), 96, 96, PixelFormats.Pbgra32);
            var thumbnailVisual = new DrawingVisual();
            using (var drawing = thumbnailVisual.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(sourcePlayback.View), null,
                    new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
            bmp.Render(thumbnailVisual);
            bmp.Freeze();
            return bmp;
        }

        private void StoreSourceThumbnail()
        {
            currentStartThumbFilename = currentClip.filePath;
            currentStartThumbnail = CapturePlayerThumbnail();
        }

        private void MainWindow_Drop(object sender, DragEventArgs e)
        {
            if (e.Handled || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            e.Handled = true;
            if (currentDestination == WorkspaceDestination.Media)
                ImportIntoProjectMedia(files);
            else OpenDroppedProjectSources(files);
        }

        private void ButtonPauseToggle_Click(object sender, RoutedEventArgs e)
        {
            if (!mediaReadyToPlay)
            {
                Console.WriteLine("No media loaded yet. Can't toggle pause");
                return;
            }
            Console.WriteLine("Pause toggle clicked!");
            togglePlayerPause(false);
        }

        private void togglePlayerPause(bool forcePause)
        {
            if (sourceScrub != null) return;
            if(forcePause)
            {
                buttonPauseToggle.Content = UiText.Get("▶️ Resume");
                sourcePlayback.PauseAsync();
                return;
            }

            buttonPauseToggle.Content = (sourcePlayback.IsPaused) ? UiText.Get("⏸ Pause") : UiText.Get("▶️ Resume");
            if(sourcePlayback.IsPaused)
                sourcePlayback.PlayAsync();
            else
                sourcePlayback.PauseAsync();
        }

        private void SourcePlayback_PositionChanged(TimeSpan position)
        {
            //Console.WriteLine("Current pos: " + position.TotalMilliseconds);
            double currentPosition = 0;
            //Console.WriteLine("Media position: " + position);
            if (position.TotalMilliseconds > playerTimeSliderCustom.CurrentSlider.Maximum)
                currentPosition = playerTimeSliderCustom.CurrentSlider.Maximum;
            else if (position.TotalMilliseconds < 0)
                currentPosition = 0;
            else
                currentPosition = position.TotalMilliseconds;

            // Add a thumbnail from start of the file if we don't have a thumbnail yet
            // FIXME: Find a way to check if the player is showing any video frames yet, this method is unreliable. (results in gray/empty previews sometimes)
            //  within 10-100 ms
            if(currentPosition >= 10 && currentPosition < 100 && sourcePlayback.View.RenderSize.Width > 0 && sourcePlayback.View.RenderSize.Height > 0)
            {
                if(currentStartThumbnail == null && currentClip != null)
                {
                    StoreSourceThumbnail();
                }
            }

            if (sourceScrub == null)
                DisplaySourcePlayhead(TimeSpan.FromMilliseconds(currentPosition));
            managerWindow?.UpdateStoryboardSource(currentClip?.filePath, position);
        }

        private void SourcePlayback_MediaReady(object sender, EventArgs e)
        {
            if (HandleProxyMediaReady()) return;
            Console.WriteLine("Media ready to play");
            mediaReadyToPlay = true;
            UpdateProjectSourcePicker(currentClip?.filePath);
            RefreshEditorModeChrome();
            ReadOriginalSource();
            PauseSourceIfNotInEditor();
            RefreshDetachMenu();
            if (currentClip?.filePath != null) Title = "JVT WPF · " + Path.GetFileName(currentClip.filePath);
            if (ApplyRestoredSelection()) { ReadVisualTimelineSource(); ReadPrecisionSource(); return; }

            if (requestClipLoad)
            {
                UpdateInterface();
                sourcePlayback.RequestSeek(ReferenceEquals(storyboardPendingClip, currentClip) ? storyboardPendingPosition : currentClip.Start);
                storyboardPendingClip = null;
            }
            else
            {
                resetInterface();
                // Console.WriteLine("Codec: " + sourcePlayback.VideoCodec);
            }
            ReadVisualTimelineSource();
            ReadPrecisionSource();
        }

        private bool ApplyRestoredSelection()
        {
            if (restoredSelection == null || currentClip == null ||
                !string.Equals(restoredSelection.filePath, currentClip.filePath, StringComparison.OrdinalIgnoreCase))
                return false;
            var restored = restoredSelection;
            var position = restoredPlayhead;
            restoredSelection = null;
            restoredPlayhead = TimeSpan.Zero;
            resetInterface();
            var duration = SourceTimelineDuration;
            var end = HighlightSelection.Clamp(restored.End, duration);
            var start = HighlightSelection.Clamp(restored.Start, duration);
            if (end > start)
            {
                restored.SetRange(start, end, restored.thumbnail);
                restored.forceOverwrite = false;
                currentClip = restored;
                UpdateInterface();
            }
            if (restoringProjectDraft)
            {
                restoringProjectDraft = false;
                RestoreProjectDraftPlayback(currentClip, position);
            }
            else
            {
                if (!sourcePlayback.IsPaused) togglePlayerPause(true);
                SeekClamped(position);
            }
            return true;
        }

        private void UpdateInterface()
        {
            UpdateSourceSliderBounds();
            playerTimeSliderCustom.EndSlider.Value = currentClip.End.TotalMilliseconds;
            playerTimeSliderCustom.StartSlider.Value = currentClip.Start.TotalMilliseconds;
            DrawTimelineMarkers(sourcePlayback.Position);
            managerWindow?.RefreshQuickScope();
        }
        // Reset clip UI and prepare clip info
        private void resetInterface()
        {
            UpdateSourceSliderBounds();
            playerTimeSliderCustom.EndSlider.Value = playerTimeSliderCustom.Maximum;
            playerTimeSliderCustom.StartSlider.Value = playerTimeSliderCustom.Minimum;
            currentClip = new VideoClip();
            currentClip.filePath = originalSourcePath;
            currentClip.OutputName = System.IO.Path.GetFileName(currentClip.filePath);
            currentClip.Volume = 100;
            currentClip.Encode = true;
            currentClip.Start = TimeSpan.Zero;
            currentClip.End = SourceTimelineDuration;
            currentClip.Length = SourceTimelineDuration;
            managerWindow?.RefreshQuickScope();

            currentClip.inputFileCodec = originalSourceCodec;
            Console.WriteLine("has audio : " + originalSourceAudio);
            currentClip.HasAudio = originalSourceAudio;
            if (originalSourceStreams >= 3) // Has extra audio tracks/streams
            {
                currentClip.MultiTrackAudio = true;
                currentClip.MergeAudioTracks = true;
                Console.WriteLine("Multiple audio tracks detected");
            }
            DrawTimelineMarkers(sourcePlayback.Position);
        }

        private void checkFileForDuplicate(VideoClip clip)
        {
            // Force mp4 output for now
            // TODO: Add proper format selection
            string outputFormat = ".mp4";

            if (System.IO.Path.GetExtension(clip.OutputName) != outputFormat)
            {
                Console.WriteLine("File extension not {1}, changing.. ({0})", clip.OutputName, outputFormat);
                clip.OutputName = System.IO.Path.GetFileNameWithoutExtension(clip.OutputName); // This does not check the path properly, should be directoryName + "\\" + clip.OutputName?
                clip.OutputName += outputFormat;
            }
            Console.WriteLine("Checking name for duplicate {0}", clip.OutputName);

            string directoryName = AppPaths.Output;

            int fileCount = 1;
            while(File.Exists(Path.Combine(directoryName, clip.OutputName)))
            {
                Console.WriteLine("File exists: {0}, renaming to {1}", clip.OutputName, fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(clip.filePath) + outputFormat);
                clip.OutputName = fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(clip.filePath) + outputFormat;
                fileCount++;
            }
            while(videoClips.Any(item => item.OutputName == clip.OutputName))
            {
                Console.WriteLine("Name used in list: {0}, renaming to {1}", clip.OutputName, fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(clip.filePath) + outputFormat);
                clip.OutputName = fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(clip.filePath) + outputFormat;
                fileCount++;
            }
            Console.WriteLine("Clip new name {0}", clip.OutputName);
        }

        private void loadVideo(string videoPath)
        {
            OpenVideo(videoPath, pauseOnLoad: false);
        }

        private void OpenVideo(string videoPath, bool pauseOnLoad)
        {
            if (currentDestination != WorkspaceDestination.Editor)
            {
                resumeSourceAfterNavigation = false;
                ShowDestination(WorkspaceDestination.Editor);
            }
            RegisterProjectSource(videoPath);
            UpdateProjectSourcePicker(videoPath);
            if (restoredSelection != null && !string.Equals(restoredSelection.filePath, videoPath, StringComparison.OrdinalIgnoreCase))
            {
                restoredSelection = null;
                restoredPlayhead = TimeSpan.Zero;
                restoringProjectDraft = false;
            }
            recordingRequest++;
            recoveryPlaybackPending = false;
            Console.WriteLine("Loading video: " + videoPath);
            mediaReadyToPlay = false;
            RefreshEditorModeChrome();
            RefreshDetachMenu();
            ResetPrecision();
            ResetProxySource(Path.GetFullPath(videoPath));
            if (visualTimelineToggle.IsChecked == true) ResetVisualTimeline();
            requestClipLoad = false;

            currentClip = new VideoClip();
            currentClip.filePath = videoPath;
            currentClip.OutputName = System.IO.Path.GetFileName(videoPath);
            currentClip.Volume = 100;
            currentClip.Encode = true;
            currentStartThumbnail = null;

            // The backend starts playback after opening. Queuing another
            // Play while the source change is opening races its native command worker.
            sourcePlayback.OpenSource(videoPath, pauseOnLoad);
        }
    }
}
