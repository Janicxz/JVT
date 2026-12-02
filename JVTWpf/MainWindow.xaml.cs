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
        public MainWindow()
        {
            InitializeComponent();

            this.Loaded += MainWindow_Loaded;
            recentRecordingsButton.Click += (sender, args) => ShowRecentRecordings();
            loadNewestButton.Command = LoadNewestRecordingCommand;
            CommandBindings.Add(new CommandBinding(LoadNewestRecordingCommand,
                (sender, args) => LoadNewestRecording(true), (sender, args) =>
                { args.CanExecute = !HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject); args.Handled = true; }));
            InputBindings.Add(new KeyBinding(LoadNewestRecordingCommand, Key.R, ModifierKeys.Control));
            highlightLength.ItemsSource = HighlightSelection.Lengths.Select(seconds => seconds + " sec").ToList();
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
                if (ConfirmSessionChange()) TrySessionAction(() => OpenSessionFrom(EditingSession.RecoveryPath));
            };
            recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            recoveryTimer.Tick += (sender, args) => WriteRecovery();
            autoSaveSession.Checked += (sender, args) =>
            {
                if (File.Exists(EditingSession.RecoveryPath) && MessageBox.Show(this,
                    "Replace the existing recovery copy when autosave runs? Choose No if you want to recover it first.",
                    "JVT recovery", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    autoSaveSession.IsChecked = false;
                    return;
                }
                recoveryTimer.Start();
                sessionStatus.Text = "Recovery autosave is on.";
            };
            autoSaveSession.Unchecked += (sender, args) => recoveryTimer.Stop();
            RefreshRecoveryButton();
        }

        private bool mediaReadyToPlay = false;
        private VideoClip currentClip;
        ObservableCollection<VideoClip> videoClips;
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
            ffmePlayer.MediaOpening += FfmePlayer_MediaOpening;
            ffmePlayer.MediaReady += FfmePlayer_MediaReady;
            ffmePlayer.PositionChanged += FfmePlayer_PositionChanged;
            buttonPauseToggle.Click += ButtonPauseToggle_Click;
            this.Drop += MainWindow_Drop;
            buttonClipStart.Click += ButtonClipStart_Click;
            buttonClipEnd.Click += ButtonClipEnd_Click;
            buttonClipAdd.Click += ButtonClipAdd_Click;
            buttonMuteToggle.Click += ButtonMuteToggle_Click;
            buttonEncode.Click += ButtonEncode_Click;
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.PreviewMouseWheel += MainWindow_PreviewMouseWheel;
            this.Closing += MainWindow_Closing;
            this.AllowDrop = true;
            //playerTimeSlider.IsMoveToPointEnabled = true;
            ffmePlayer.LoopingBehavior = Unosquare.FFME.Common.MediaPlaybackState.Play;
            videoClips = new ObservableCollection<VideoClip>();
            LoadNewestRecording(false);


            //managerWindow = new ClipsManager(videoClips);


#if DEBUG
            loadVideo(Environment.CurrentDirectory + @"\test2.webm");
#endif
        }

        private void ShowRecentRecordings()
        {
            if (recordingBrowser != null) { recordingBrowser.Activate(); return; }
            recordingBrowser = new RecentRecordingsWindow(RecordingFolders.DefaultPath, path =>
            {
                loadVideo(path);
                recordingBrowser.Close();
                Activate();
            }, async path =>
            {
                await QueueRecordingAsync(path).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => ButtonEncode_Click(null, null)).Task.ConfigureAwait(false);
            }) { Owner = this };
            recordingBrowser.Closed += (sender, args) => recordingBrowser = null;
            recordingBrowser.Show();
        }

        private async void LoadNewestRecording(bool interactive)
        {
            int request = ++recordingRequest;
            var settings = RecordingFolders.Load(RecordingFolders.DefaultPath);
            if ((!interactive && !settings.LoadOnStartup) || (settings.Paths.Count == 0 && !interactive)) return;
            if (settings.Paths.Count == 0) { ShowRecentRecordings(); return; }
            if (interactive) recordingStatus.Text = "Checking recording folders…";
            try
            {
                var recording = await Task.Run(() => RecentRecordings.Scan(settings.Paths).FirstOrDefault()).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || request != recordingRequest) return;
                    if (recording != null && RecentRecordings.Ready(recording.Path))
                    {
                        loadVideo(recording.Path);
                        recordingStatus.Text = "Loaded " + recording.Name;
                    }
                    else if (interactive) recordingStatus.Text = "No finished recordings found in your folders.";
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (interactive && !closing && request == recordingRequest)
                        recordingStatus.Text = "Couldn't check recordings: " + ex.Message;
                }).Task.ConfigureAwait(false);
            }
        }

        private async Task QueueRecordingAsync(string path)
        {
            if (!RecentRecordings.Ready(path))
                throw new InvalidOperationException("The recording is still being written or is no longer available.");
            var details = await RecentRecordings.DetailsAsync(path, true, CancellationToken.None).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (closing) return;
                var clip = RecentRecordings.BuildClip(path, details, videoClips.Select(item => item.OutputName));
                videoClips.Add(clip);
                if (managerWindow != null) managerWindow.RefreshDatagrid();
                recordingStatus.Text = "Queued " + Path.GetFileName(path);
            }).Task.ConfigureAwait(false);
        }

        private void OpenSessionDialog()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "JVT session|*.jvt.json",
                CheckFileExists = true, Title = "Open JVT session" };
            if (dialog.ShowDialog(this) == true && ConfirmSessionChange())
                TrySessionAction(() => OpenSessionFrom(dialog.FileName));
        }

        private void SaveSessionDialog()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JVT session|*.jvt.json",
                AddExtension = false, OverwritePrompt = false, Title = "Save JVT session",
                FileName = currentSessionPath == null ? "Editing session.jvt.json" : Path.GetFileName(currentSessionPath) };
            if (dialog.ShowDialog(this) != true) return;
            string path = dialog.FileName.EndsWith(".jvt.json", StringComparison.OrdinalIgnoreCase)
                ? dialog.FileName : dialog.FileName + ".jvt.json";
            if (File.Exists(path) && MessageBox.Show(this, "Replace " + Path.GetFileName(path) + "?",
                "Save JVT session", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            TrySessionAction(() => SaveSessionTo(path));
        }

        private bool ConfirmSessionChange()
        {
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
            {
                sessionStatus.Text = "Wait for the current export before opening another session.";
                return false;
            }
            return ((videoClips == null || videoClips.Count == 0) && !mediaReadyToPlay && currentClip == null) ||
                MessageBox.Show(this, "Opening another session replaces the current queue and selection. Save them first if needed.",
                    "Open JVT session", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        private void TrySessionAction(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                sessionStatus.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "JVT session", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            return EditingSession.Capture(videoClips ?? new ObservableCollection<VideoClip>(), selection,
                mediaReadyToPlay ? ffmePlayer.Position : restoredPlayhead, preset);
        }

        internal void SaveSessionTo(string path)
        {
            SnapshotSession().Save(path);
            currentSessionPath = path;
            sessionStatus.Text = "Saved " + Path.GetFileName(path);
        }

        private void WriteRecovery()
        {
            if (videoClips == null || (videoClips.Count == 0 && !mediaReadyToPlay)) return;
            try { SnapshotSession().Save(EditingSession.RecoveryPath); RefreshRecoveryButton(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            { sessionStatus.Text = "Recovery copy not saved: " + ex.Message; }
        }

        internal void OpenSessionFrom(string path)
        {
            // Complete validation before touching the current editing state.
            var saved = EditingSession.Load(path);
            var queue = new ObservableCollection<VideoClip>(saved.Clips.Select(clip => clip.ToClip()));
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
                throw new InvalidOperationException("Wait for the current export before opening another session.");
            managerWindow?.Close();
            highlightManager?.Close();
            recordingRequest++;
            string previousSource = mediaReadyToPlay ? currentClip?.filePath : null;
            videoClips = queue;
            sessionPreset = saved.Preset;
            currentSessionPath = string.Equals(path, EditingSession.RecoveryPath, StringComparison.OrdinalIgnoreCase) ? null : path;
            restoredSelection = saved.Selection?.ToClip();
            restoredPlayhead = TimeSpan.FromTicks(saved.PlayheadTicks);
            currentClip = restoredSelection;
            var available = restoredSelection != null && File.Exists(restoredSelection.filePath) ? restoredSelection.filePath
                : restoredSelection == null ? queue.FirstOrDefault(clip => File.Exists(clip.filePath))?.filePath : null;
            if (available != null)
            {
                if (restoredSelection != null && string.Equals(available, previousSource, StringComparison.OrdinalIgnoreCase))
                    ApplyRestoredSelection();
                else loadVideo(available);
            }
            else
            {
                mediaReadyToPlay = false;
                if (ffmePlayer.IsOpen) ffmePlayer.Close();
            }
            ShowSessionSummary(currentSessionPath == null ? "Recovered session" : "Opened " + Path.GetFileName(path));
        }

        private string[] MissingSessionSources()
        {
            var paths = (videoClips ?? new ObservableCollection<VideoClip>()).Select(clip => clip.filePath);
            if (currentClip != null) paths = paths.Concat(new[] { currentClip.filePath });
            if (restoredSelection != null) paths = paths.Concat(new[] { restoredSelection.filePath });
            return EditingSession.Missing(paths);
        }

        private void ShowSessionSummary(string prefix)
        {
            int missing = MissingSessionSources().Length;
            sessionStatus.Text = prefix + " · " + (videoClips == null ? 0 : videoClips.Count) + " queued" +
                (missing == 0 ? "" : " · " + missing + " missing recording(s)");
        }

        private void RefreshRecoveryButton() { recoverSessionButton.IsEnabled = File.Exists(EditingSession.RecoveryPath); }

        private void RelinkSessionDialog()
        {
            var paths = MissingSessionSources();
            if (paths.Length == 0) { sessionStatus.Text = "All session recordings are available."; return; }
            var window = new RelinkSourcesWindow(paths) { Owner = this };
            window.ShowDialog();
            TrySessionAction(() => ApplySessionRelinks(window.Replacements));
        }

        internal void ApplySessionRelinks(IDictionary<string, string> replacements)
        {
            if (replacements.Count == 0) return;
            if ((managerWindow != null && managerWindow.IsExporting) || (highlightManager != null && highlightManager.IsExporting))
                throw new InvalidOperationException("Wait for the current export before relinking recordings.");
            foreach (var path in replacements.Values) EditingSession.ValidateRelink(path);
            string previousSelection = currentClip?.filePath;
            var items = (videoClips ?? new ObservableCollection<VideoClip>()).AsEnumerable();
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
            managerWindow?.RefreshDatagrid();
            ShowSessionSummary("Relinked recordings");
        }

        private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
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
            if (HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject) ||
                HighlightSelection.IsTextOrPicker(e.OriginalSource as DependencyObject)) return;

            var modifiers = Keyboard.Modifiers;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Enter && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                if (!e.IsRepeat) ExportRecentHighlight();
                e.Handled = true;
                return;
            }
            if (key == Key.H && modifiers == ModifierKeys.Alt)
            {
                if (!e.IsRepeat) MarkRecentHighlight();
                e.Handled = true;
                return;
            }
            if (key == Key.Enter && modifiers == ModifierKeys.Control)
            {
                if (!e.IsRepeat)
                {
                    ButtonEncode_Click(null, null);
                    if (managerWindow != null) managerWindow.RequestQuickExport();
                }
                e.Handled = true;
                return;
            }
            if (key == Key.R && modifiers == ModifierKeys.Control)
            {
                if (!e.IsRepeat) LoadNewestRecordingCommand.Execute(null, this);
                e.Handled = true;
                return;
            }
            if (!mediaReadyToPlay || !ffmePlayer.IsOpen || currentClip == null) return;

            if ((key == Key.Left || key == Key.Right) && (modifiers == ModifierKeys.None ||
                modifiers == ModifierKeys.Shift || modifiers == ModifierKeys.Control))
            {
                bool forward = key == Key.Right;
                if (modifiers == ModifierKeys.Shift) SeekClamped(forward ? currentClip.End : currentClip.Start);
                else if (modifiers == ModifierKeys.Control)
                {
                    if (forward) SetClipEnd(); else SetClipStart();
                }
                else StepFrame(forward);
                e.Handled = true;
                return;
            }
            if ((key == Key.Add || key == Key.OemPlus) && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
            {
                ChangeSpeed(1);
                e.Handled = true;
                return;
            }
            if (modifiers != ModifierKeys.None) return;
            switch (key)
            {
                case Key.I: SetClipStart(); break;
                case Key.O: SetClipEnd(); break;
                case Key.X: if (!e.IsRepeat) AddClip(); break;
                case Key.Home: SeekClamped(TimeSpan.Zero); break;
                case Key.End: SeekClamped(ffmePlayer.MediaInfo.Duration); break;
                case Key.Up: SeekClamped(ffmePlayer.Position + TimeSpan.FromSeconds(1)); break;
                case Key.Down: SeekClamped(ffmePlayer.Position - TimeSpan.FromSeconds(1)); break;
                case Key.Subtract:
                case Key.OemMinus: ChangeSpeed(-1); break;
                case Key.D0:
                case Key.NumPad0: ChangeSpeed(0); break;
                case Key.Space: if (!e.IsRepeat) togglePlayerPause(false); break;
                default: return;
            }
            e.Handled = true;
        }

        private void ChangeSpeed(int direction)
        {
            ffmePlayer.SpeedRatio = HighlightSelection.NextSpeed(ffmePlayer.SpeedRatio, direction);
            playbackSpeedLabel.Text = ffmePlayer.SpeedRatio.ToString("0.##", CultureInfo.InvariantCulture) + "×";
        }

        private void SeekClamped(TimeSpan position)
        {
            var duration = ffmePlayer.MediaInfo.Duration;
            if (duration > TimeSpan.Zero) ffmePlayer.Position = HighlightSelection.Clamp(position, duration);
        }

        private async void StepFrame(bool forward)
        {
            if (stepping || ffmePlayer.VideoFrameRate <= 0 ||
                (forward && ffmePlayer.Position >= ffmePlayer.MediaInfo.Duration) ||
                (!forward && ffmePlayer.Position <= TimeSpan.Zero)) return;
            stepping = true;
            try
            {
                await ffmePlayer.Pause();
                var step = await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || !ffmePlayer.IsOpen) return Task.FromResult(false).ConfigureAwait(false);
                    buttonPauseToggle.Content = "▶ Play";
                    return forward ? ffmePlayer.StepForward() : ffmePlayer.StepBackward();
                }).Task.ConfigureAwait(false);
                await step;
            }
            catch (Exception ex)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing) highlightStatus.Text = "Couldn't step a frame: " + ex.Message;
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
            if (!mediaReadyToPlay || !ffmePlayer.IsOpen || currentClip == null)
            {
                highlightStatus.Text = "Open a recording first.";
                return false;
            }
            if (!HighlightSelection.TryRange(ffmePlayer.MediaInfo.Duration, ffmePlayer.Position,
                SelectedHighlightLength, out start, out end))
            {
                highlightStatus.Text = "Move the playhead forward to mark a highlight.";
                return false;
            }
            return true;
        }

        private void MarkRecentHighlight()
        {
            TimeSpan start, end;
            if (!TryGetHighlight(out start, out end)) return;
            currentClip.Start = start;
            currentClip.End = end;
            currentClip.Length = end - start;
            currentClip.thumbnail = currentStartThumbnail;
            playerTimeSliderCustom.StartSlider.Value = start.TotalMilliseconds;
            playerTimeSliderCustom.EndSlider.Value = end.TotalMilliseconds;
            highlightStatus.Text = string.Format(CultureInfo.InvariantCulture,
                "Marked {0:0.##} seconds · X to queue, or Ctrl+Shift+Enter to export.", (end - start).TotalSeconds);
        }

        private void ExportRecentHighlight()
        {
            if (highlightManager != null)
            {
                highlightManager.Activate();
                highlightStatus.Text = "Close the current highlight export window before starting another.";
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
                thumbnail = currentStartThumbnail, forceOverwrite = false };
            if (!ffmePlayer.IsPaused) togglePlayerPause(true);
            var window = new ClipsManager(new ObservableCollection<VideoClip> { clip }, ExportPresets.DefaultPath, sessionPreset) { Owner = this, Title = "Quick highlight export" };
            highlightManager = window;
            window.Closed += (sender, args) => highlightManager = null;
            window.Show();
            window.RequestQuickExportAfterEncoderCheck();
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (autoSaveSession.IsChecked == true) WriteRecovery();
            recoveryTimer.Stop();
            closing = true;
            recordingRequest++;
            //managerWindow.closingApplication = true;
            ffmePlayer.Close();
            ffmePlayer.Dispose();
           // managerWindow.Close();
        }

        private void ButtonEncode_Click(object sender, RoutedEventArgs e)
        {
            if (managerWindow != null)
            {
                managerWindow.Activate();
                return;
            }
            //if(managerWindow == null)
            if(!ffmePlayer.IsPaused)
                togglePlayerPause(true);

            managerWindow = new ClipsManager(videoClips, ExportPresets.DefaultPath, sessionPreset) { QueueRecording = QueueRecordingAsync };
            managerWindow.Closed += ManagerWindow_Closed;
            managerWindow.dataGridClips.SelectionChanged += DataGridClips_SelectionChanged;
            managerWindow.OnEncodingBegin += ManagerWindow_OnEncodingBegin;
            managerWindow.Show();
        }

        private void ManagerWindow_OnEncodingBegin(object sender, EventArgs e)
        {
            Console.WriteLine("Received encoding begin event, pausing video.");
            ffmePlayer.Pause();
        }

        private void ButtonEncode_Click1(object sender, RoutedEventArgs e)
        {
            ffmePlayer.Pause();
        }

        private bool requestClipLoad = false;
        private void DataGridClips_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            foreach(VideoClip selectedClip in e.AddedItems)
            {
                // FIXME: Clicking on same clip that we added and adding new identical clip causes duplicate file check to get stuck in infinite loop
                Console.WriteLine("Selected: " + selectedClip.OutputName);
                loadVideo(selectedClip.filePath);
                requestClipLoad = true;
                currentClip = selectedClip;
                // Update UI here for the selected clip
                //currentClip = selectedClip;
                //loadvid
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
            if(ffmePlayer.Volume == 1)
            {
                buttonMuteToggle.Content = "🔊 Unmute";
                ffmePlayer.Volume = 0;
            }
            else
            {
                buttonMuteToggle.Content = "🔇 Mute";
                ffmePlayer.Volume = 1;
            }
        }

        private void FfmePlayer_MediaOpening(object sender, Unosquare.FFME.Common.MediaOpeningEventArgs e)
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
            if (!mediaReadyToPlay)
            {
                Console.WriteLine("No media loaded yet. Can't add clip");
                return;
            }
            // Create new reference so we don't compare to our current clip already on the list
            VideoClip newClip = new VideoClip();
            newClip.Encode = currentClip.Encode;
            newClip.End = currentClip.End;
            newClip.filePath = currentClip.filePath;
            newClip.Length = currentClip.Length;
            newClip.Merge = currentClip.Merge;
            newClip.MergeAudioTracks = currentClip.MergeAudioTracks;
            newClip.MultiTrackAudio = currentClip.MultiTrackAudio;
            newClip.HasAudio = currentClip.HasAudio;
            newClip.forceOverwrite = currentClip.forceOverwrite;
            newClip.inputFileCodec = currentClip.inputFileCodec;
            newClip.OutputName = currentClip.OutputName;
            newClip.Start = currentClip.Start;
            newClip.thumbnail = currentClip.thumbnail;
            newClip.Volume = currentClip.Volume;
            currentClip = null;
            currentClip = newClip;

            Console.WriteLine("Adding clip {0}-{1} ", currentClip.Start, currentClip.End);
            checkFileForDuplicate();
            currentClip.Length = currentClip.End - currentClip.Start;
            // Add the first thumbnail we generated on load if we didn't grab a thumbnail at starting frame
            if(currentClip.thumbnail == null)
            {
                Console.WriteLine("No thumbnail detected on current clip, trying to add thumbnail from initial load");
                if(currentClip.filePath == currentStartThumbFilename) // Only add thumbnail from start if we're still dealing with same file
                {
                    currentClip.thumbnail = currentStartThumbnail;
                }
            }
            videoClips.Add(currentClip);
            if (managerWindow != null)
                managerWindow.RefreshDatagrid();
            // we're adding new clips, not editing current one anymore
            requestClipLoad = false;
            resetInterface();
        }

        private void ButtonClipEnd_Click(object sender, RoutedEventArgs e)
        {
            SetClipEnd();
        }

        private void SetClipEnd()
        {
            if (!mediaReadyToPlay)
            {
                Console.WriteLine("No media loaded yet. Can't select clip end");
                return;
            }
            // Check for clip end sanity
            if (ffmePlayer.Position <= currentClip.Start)
            {
                Console.WriteLine("ERROR: Clip is set to end before it starts");
                resetInterface();
                return;
            }
            currentClip.End = ffmePlayer.Position;
            currentClip.Length = currentClip.End - currentClip.Start;
            Console.WriteLine("Selecting clip end at " + currentClip.End);
            playerTimeSliderCustom.EndSlider.Value = currentClip.End.TotalMilliseconds;
        }

        private void ButtonClipStart_Click(object sender, RoutedEventArgs e)
        {
            SetClipStart();
        }
        private void SetClipStart()
        {
            if (!mediaReadyToPlay)
            {
                Console.WriteLine("No media loaded yet. Can't select clip start");
                return;
            }
            // Check for clip start sanity
            if (ffmePlayer.Position >= currentClip.End)
            {
                Console.WriteLine("ERROR: Clip is set to start after it ends");
                // add check if our reposition is valid
                //ffmePlayer.Position = currentClip.End - TimeSpan.FromSeconds(1);
                resetInterface();
                return;
            }
            // generate thumbnail for manager window
            AddThumbnailToCurrentClip(false);

            currentClip.Start = ffmePlayer.Position;
            currentClip.Length = currentClip.End - currentClip.Start;
            Console.WriteLine("Selecting clip start at " + currentClip.Start);
            playerTimeSliderCustom.StartSlider.Value = currentClip.Start.TotalMilliseconds;
            //Console.WriteLine("startslider value: " + playerTimeSliderCustom.StartSlider.Value);
        }

        private void AddThumbnailToCurrentClip(bool startThumbnail)
        {
            Size playerSize = ffmePlayer.RenderSize;
            RenderTargetBitmap bmp = new RenderTargetBitmap((int)playerSize.Width, (int)playerSize.Height, 96, 96, PixelFormats.Default);
            ffmePlayer.Measure(ffmePlayer.RenderSize);
            ffmePlayer.Arrange(new Rect(new Point(0, 0), ffmePlayer.RenderSize));
            ffmePlayer.UpdateLayout();

            bmp.Render(ffmePlayer);
            PngBitmapEncoder img = new PngBitmapEncoder();
            img.Frames.Add(BitmapFrame.Create(bmp));
            BitmapImage bmpImg = new BitmapImage();
            using (MemoryStream ms = new MemoryStream())
            {
                img.Save(ms);
                ms.Seek(0, SeekOrigin.Begin);

                bmpImg.BeginInit();
                bmpImg.CacheOption = BitmapCacheOption.OnLoad;
                bmpImg.StreamSource = ms;
                bmpImg.EndInit();
            }
            if(startThumbnail)
            {
                currentStartThumbFilename = currentClip.filePath;
                Console.WriteLine("Adding start thumbnail for file " + currentStartThumbFilename);
                currentStartThumbnail = bmpImg;
            }
            else
                currentClip.thumbnail = bmpImg;
        }

        private void MainWindow_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                Console.WriteLine("Got drag & drop: " + files[0]);
                loadVideo(files[0]);
            }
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
            if(forcePause)
            {
                buttonPauseToggle.Content = "▶️ Resume";
                ffmePlayer.Pause();
                return;
            }

            buttonPauseToggle.Content = (ffmePlayer.IsPaused) ? "⏸ Pause" : "▶️ Resume";
            if(ffmePlayer.IsPaused)
                ffmePlayer.Play();
            else
                ffmePlayer.Pause();
        }

        private void FfmePlayer_PositionChanged(object sender, Unosquare.FFME.Common.PositionChangedEventArgs e)
        {
            //Console.WriteLine("Current pos: " + e.Position.TotalMilliseconds);
            double currentPosition = 0;
            //Console.WriteLine("Media position: " + e.Position);
            if (e.Position.TotalMilliseconds > playerTimeSliderCustom.CurrentSlider.Maximum)
                currentPosition = playerTimeSliderCustom.CurrentSlider.Maximum;
            else if (e.Position.TotalMilliseconds < 0)
                currentPosition = 0;
            else
                currentPosition = e.Position.TotalMilliseconds;

            // Add a thumbnail from start of the file if we don't have a thumbnail yet
            // FIXME: Find a way to check if the player is showing any video frames yet, this method is unreliable. (results in gray/empty previews sometimes)
            //  within 10-100 ms
            if(currentPosition >= 10 && currentPosition < 100 && ffmePlayer.RenderSize.Width > 0 && ffmePlayer.RenderSize.Height > 0)
            {
                if(currentStartThumbnail == null)
                {
                    AddThumbnailToCurrentClip(true);
                }
            }

            // ignore valuechanged event for player position update
            playerTimeSliderCustom.CurrentSlider.ValueChanged -= CurrentSlider_ValueChanged;
            playerTimeSliderCustom.CurrentSlider.Value = currentPosition;
            playerTimeSliderCustom.CurrentSlider.ValueChanged += CurrentSlider_ValueChanged;
        }

        private void CurrentSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            Console.WriteLine("Slider click at {0}, changing player position..", e.NewValue);
            ffmePlayer.Position = TimeSpan.FromMilliseconds(e.NewValue);
        }
        private void FfmePlayer_MediaReady(object sender, EventArgs e)
        {
            Console.WriteLine("Media ready to play");
            mediaReadyToPlay = true;
            if (ApplyRestoredSelection()) return;

            if (requestClipLoad)
            {
                UpdateInterface();
                ffmePlayer.Position = currentClip.Start;
            }
            else
            {
                resetInterface();
                // Console.WriteLine("Codec: " + ffmePlayer.VideoCodec);
            }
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
            var duration = ffmePlayer.MediaInfo.Duration;
            restored.End = HighlightSelection.Clamp(restored.End, duration);
            restored.Start = HighlightSelection.Clamp(restored.Start, duration);
            if (restored.End > restored.Start)
            {
                restored.Length = restored.End - restored.Start;
                restored.forceOverwrite = false;
                currentClip = restored;
                UpdateInterface();
            }
            if (!ffmePlayer.IsPaused) togglePlayerPause(true);
            SeekClamped(position);
            return true;
        }

        private void UpdateInterface()
        {
            playerTimeSliderCustom.CurrentSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.CurrentSlider.Minimum = 0;
            playerTimeSliderCustom.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.Minimum = 0;
            playerTimeSliderCustom.EndSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.EndSlider.Minimum = 0;
            playerTimeSliderCustom.StartSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.StartSlider.Minimum = 0;
            playerTimeSliderCustom.EndSlider.Value = currentClip.End.TotalMilliseconds;
            playerTimeSliderCustom.StartSlider.Value = currentClip.Start.TotalMilliseconds;
        }
        // Reset clip UI and prepare clip info
        private void resetInterface()
        {
            playerTimeSliderCustom.CurrentSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.CurrentSlider.Minimum = 0;
            playerTimeSliderCustom.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.Minimum = 0;
            playerTimeSliderCustom.EndSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.EndSlider.Minimum = 0;
            playerTimeSliderCustom.StartSlider.Maximum = ffmePlayer.MediaInfo.Duration.TotalMilliseconds;
            playerTimeSliderCustom.StartSlider.Minimum = 0;
            playerTimeSliderCustom.EndSlider.Value = playerTimeSliderCustom.Maximum;
            playerTimeSliderCustom.StartSlider.Value = playerTimeSliderCustom.Minimum;
            //Console.WriteLine("Resetting slider max: " + playerTimeSliderCustom.CurrentSlider.Maximum);

            /*if(requestClipLoad)
            {
                currentClip.Start = TimeSpan.Zero;
                currentClip.End = ffmePlayer.MediaInfo.Duration;
                currentClip.Length = ffmePlayer.MediaInfo.Duration;
                Console.WriteLine("Setting clip reset len: " + currentClip.Length);
                return;
            }*/
            if(!requestClipLoad)
                currentClip = new VideoClip();
            currentClip.filePath = ffmePlayer.MediaInfo.MediaSource;
            currentClip.OutputName = System.IO.Path.GetFileName(currentClip.filePath);
            currentClip.Volume = 100;
            currentClip.Encode = true;
            currentClip.Start = TimeSpan.Zero;
            currentClip.End = ffmePlayer.MediaInfo.Duration;
            currentClip.Length = ffmePlayer.MediaInfo.Duration;

            currentClip.inputFileCodec = ffmePlayer.VideoCodec;
            Console.WriteLine("has audio : " + ffmePlayer.HasAudio);
            currentClip.HasAudio = ffmePlayer.HasAudio;
            if (ffmePlayer.MediaInfo.Streams.Count >= 3) // Has extra audio tracks/streams
            {
                currentClip.MultiTrackAudio = true;
                currentClip.MergeAudioTracks = true;
                Console.WriteLine("Multiple audio tracks detected");
            }
        }

        private void checkFileForDuplicate()
        {
            // Force mp4 output for now
            // TODO: Add proper format selection
            string outputFormat = ".mp4";

            if (System.IO.Path.GetExtension(currentClip.OutputName) != outputFormat)
            {
                Console.WriteLine("File extension not {1}, changing.. ({0})", currentClip.OutputName, outputFormat);
                currentClip.OutputName = System.IO.Path.GetFileNameWithoutExtension(currentClip.OutputName); // This does not check the path properly, should be directoryName + "\\" + currentClip.OutputName?
                currentClip.OutputName += outputFormat;
            }
            Console.WriteLine("Checking name for duplicate {0}", currentClip.OutputName);

            string directoryName = Environment.CurrentDirectory; //System.IO.Path.GetDirectoryName(currentClip.filePath);
            directoryName += "\\videos";

            int fileCount = 1;
            while(File.Exists(directoryName + "\\" + currentClip.OutputName))
            {
                Console.WriteLine("File exists: {0}, renaming to {1}", currentClip.OutputName, fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(currentClip.filePath) + outputFormat);
                currentClip.OutputName = fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(currentClip.filePath) + outputFormat;
                fileCount++;
            }
            while(videoClips.Any(item => item.OutputName == currentClip.OutputName))
            {
                Console.WriteLine("Name used in list: {0}, renaming to {1}", currentClip.OutputName, fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(currentClip.filePath) + outputFormat);
                currentClip.OutputName = fileCount + "_" + System.IO.Path.GetFileNameWithoutExtension(currentClip.filePath) + outputFormat;
                fileCount++;
            }
            Console.WriteLine("Clip new name {0}", currentClip.OutputName);
        }

        private void loadVideo(string videoPath)
        {
            if (restoredSelection != null && !string.Equals(restoredSelection.filePath, videoPath, StringComparison.OrdinalIgnoreCase))
            {
                restoredSelection = null;
                restoredPlayhead = TimeSpan.Zero;
            }
            recordingRequest++;
            Console.WriteLine("Loading video: " + videoPath);
            requestClipLoad = false;

            currentClip = new VideoClip();
            currentClip.filePath = videoPath;
            currentClip.OutputName = System.IO.Path.GetFileName(videoPath);
            currentClip.Volume = 100;
            currentClip.Encode = true;
            currentStartThumbnail = null;

            ffmePlayer.Source = new Uri(videoPath);
            ffmePlayer.Play();
        }
    }
}
