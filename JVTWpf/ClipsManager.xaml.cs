using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using Path = System.IO.Path;
using System.Globalization;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;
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
using System.Windows.Shapes;
using GongSolutions.Wpf.DragDrop;


namespace JVTWpf
{
    /// <summary>
    /// Interaction logic for ClipsManager.xaml
    /// </summary>
    public partial class ClipsManager : Window
    {
        private readonly ObservableCollection<VideoClip> videoClips;
        private readonly ClipEditHistory editHistory;
        private readonly HashSet<ExportJob> ownedJobs = new HashSet<ExportJob>();
        private ExportQueueWindow exportQueueWindow;
        public event EventHandler OnEncodingBegin = delegate { };
        private readonly string presetPath;
        private readonly ExportPresets presets;
        private Window dockOwner;
        private ContentControl dockQueue;
        private ContentControl dockExport;
        private Panel dockTools;
        private int clipToolsIndex;
        private int originalFilenameIndex;
        private bool closed;
        internal Action ShowDockedSequence { get; set; }
        internal Func<bool> ShowDockedExports { get; set; }
        internal Func<VideoClip> MarkedRangeProvider { get; set; }
        private bool compactExportToolbar;
        private readonly HashSet<VideoClip> quickScopeObserved = new HashSet<VideoClip>();

        internal bool CanChangeHost { get { return !loadingMixer && sequenceWindow == null && attributesDialog == null; } }
        private Window DialogOwner { get { return dockOwner ?? this; } }
        private bool HostVisible { get { return dockOwner == null ? IsLoaded && IsVisible : dockOwner.IsVisible; } }
        private bool applyingPreset;
        private bool loadingMixer;
        private SequencePreviewWindow sequenceWindow;
        private readonly System.Threading.CancellationTokenSource mixerLifetime = new System.Threading.CancellationTokenSource();
        internal Action PauseForMixer { get; set; }
        internal Func<VideoClip, TimeSpan?> SourcePlayhead { get; set; }
        private ExportPreset sessionPreset;
        internal bool IsExporting { get { return ownedJobs.Count != 0; } }
        internal ExportPreset SessionPreset() { return ReadCurrentPreset(); }
        internal Func<string, Task> QueueRecording { get; set; }
        private bool applyingEncoder;
        private bool probing = true;
        private bool quickAfterProbe;
        private bool cpuReady = true; // Software is the default until detection reports otherwise.
        private H264EncoderOption[] detected = new H264EncoderOption[0];
        private readonly QuickExportShareRow quickShare;
        private bool updatingQuickSharePreference;
        private string QuickClipboardPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(presetPath)), "copy-quick-exports.txt");
        internal QuickExportShareRow LatestQuickExport => quickShare;
        internal static readonly RoutedUICommand QuickExportCommand = new RoutedUICommand("Quick export", "QuickExport", typeof(ClipsManager));

        public ClipsManager(ObservableCollection<VideoClip> videoClipsList) : this(videoClipsList, ExportPresets.DefaultPath)
        {
        }

        internal ClipsManager(ObservableCollection<VideoClip> videoClipsList, string presetPath)
            : this(videoClipsList, presetPath, null)
        {
        }

        internal ClipsManager(ObservableCollection<VideoClip> videoClipsList, string presetPath, ExportPreset sessionPreset)
        {
            InitializeComponent();
            videoClips = videoClipsList;
            editHistory = (videoClips as EditingQueue)?.History;
            this.presetPath = presetPath;
            string warning;
            presets = ExportPresets.Load(presetPath, out warning);
            this.sessionPreset = sessionPreset;
            if (sessionPreset != null) presets.Active = sessionPreset.Name;
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo();
            managerRoot.Loaded += ClipsManager_Loaded;
            Closing += (sender, args) =>
            {
                if (!IsExporting) return;
                args.Cancel = true;
                presetStatus.Text = UiText.Get("Exports are still queued. Wait or cancel them in Export queue.");
                ShowExportQueue();
            };
            dataGridClips.Unloaded += DataGridClips_Unloaded;
            dataGridClips.ItemsSource = videoClips;
            SetupBatchExport();
            animationClipButton.Click += async (sender, args) => await ShowAnimationAsync();
            cropClipButton.Click += async (sender, args) => await ShowVideoAdjustmentsAsync(false);
            effectsClipButton.Click += async (sender, args) => await ShowVideoAdjustmentsAsync(true);
            loudnessButton.Click += (sender, args) => ShowLoudness(false);
            loudnessQueueButton.Click += (sender, args) => ShowLoudness(true);
            normalizeReelButton.Click += (sender, args) => ShowLoudness(false, reel: true);
            audioMixerButton.Click += async (sender, args) => await ShowAudioMixerAsync();
            dataGridClips.SelectionChanged += (sender, args) => RefreshAudioMixerButton();
            Closed += (sender, args) =>
            {
                closed = true;
                ReleaseDock();
                mixerLifetime.Cancel();
                mixerLifetime.Dispose();
            };
            RefreshAudioMixerButton();
            dataGridClips.AllowDrop = true;
            dataGridClips.AddHandler(System.Windows.DragDrop.PreviewDragOverEvent, new System.Windows.DragEventHandler(RecordingDragOver), true);
            dataGridClips.AddHandler(System.Windows.DragDrop.PreviewDropEvent, new System.Windows.DragEventHandler(RecordingDrop), true);
            buttonEncode.Click += ButtonEncode_Click;
            exportQueueButton.Click += (sender, args) => ShowExportQueue();
            renderedPreviewButton.Click += (sender, args) => OpenRenderedPreview();
            Closed += (sender, args) => renderedPreview?.Close();
            sequencePreviewButton.Click += (sender, args) => ShowSequence();
            videoClips.CollectionChanged += SequenceQueueChanged;
            Closed += (sender, args) => videoClips.CollectionChanged -= SequenceQueueChanged;
            SequenceQueueChanged(null, null);
            dataGridContextDelete.Click += DataGridContextDelete_Click;
            editSelectedRange.Click += (sender, args) => ShowRangeEditor();
            openRangeEditMenu.Click += (sender, args) => ShowRangeEditor();
            splitClipMenu.Click += (sender, args) => ApplyRangeOperation("split");
            duplicateClipMenu.Click += (sender, args) => ApplyRangeOperation("duplicate");
            dataGridClips.ContextMenu.Opened += (sender, args) =>
            {
                var clip = dataGridClips.SelectedItem as VideoClip;
                openRangeEditMenu.IsEnabled = duplicateClipMenu.IsEnabled = editHistory != null && clip != null;
                splitClipMenu.IsEnabled = editHistory != null && clip != null && ClipRangeEditing.CanSplit(clip, SourcePlayhead?.Invoke(clip));
            };
            buttonClearClips.Click += ButtonClearClips_Click;
            removeWorkspaceClip.Click += DataGridContextDelete_Click;
            dataGridClips.SelectionChanged += (sender, args) => removeWorkspaceClip.IsEnabled = dataGridClips.SelectedItem != null;
            removeWorkspaceClip.IsEnabled = false;
            exportSettingsToggle.Checked += (sender, args) =>
            { exportOptions.Visibility = Visibility.Visible; UpdateExportToolbar(); };
            exportSettingsToggle.Unchecked += (sender, args) =>
            { exportOptions.Visibility = Visibility.Collapsed; UpdateExportToolbar(); };
            GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(dataGridClips, new QueueDropHandler(this));
            if (editHistory == null)
            {
                historyBar.Visibility = Visibility.Collapsed;
                editSelectedRange.IsEnabled = false;
            }
            else
            {
                undoQueueButton.Click += (sender, args) => ReplayHistory(true);
                redoQueueButton.Click += (sender, args) => ReplayHistory(false);
                moveClipUpButton.Click += (sender, args) => MoveSelectedClip(-1);
                moveClipDownButton.Click += (sender, args) => MoveSelectedClip(1);
                dataGridClips.SelectionChanged += (sender, args) => RefreshQueueActions();
                editHistory.Changed += RefreshQueueActions;
                Closed += (sender, args) => editHistory.Changed -= RefreshQueueActions;
                RefreshQueueActions();
            }

            SetupAttributes();
            InitializeStoryboard();

            presetPicker.ItemsSource = presets.Items.Select(item => item.Name).ToList();
            presetPicker.SelectedItem = presets.Active;
            applyingEncoder = true;
            retryH264OnCpu.IsChecked = presets.RetryH264OnCpu ?? true;
            h264EncoderPicker.ItemsSource = new[] { new H264EncoderOption(H264EncoderProbe.Cpu,
                H264EncoderProbe.Label(H264EncoderProbe.Cpu), true, "") };
            h264EncoderPicker.SelectedIndex = 0;
            applyingEncoder = false;
            ApplyPreset();
            presetStatus.Text = warning;
            presetPicker.SelectionChanged += (sender, args) =>
            {
                if (presetPicker.SelectedItem == null) return;
                this.sessionPreset = null;
                presets.Active = (string)presetPicker.SelectedItem;
                ApplyPreset();
                Persist("");
            };
            savePresetButton.Click += (sender, args) => SaveCurrentPreset();
            restoreDiscordDefaults.Click += (sender, args) =>
            {
                var defaults = ExportPresets.Defaults().Items.SingleOrDefault(item => item.Name == presets.Active && item.IsDiscord);
                if (defaults == null) return;
                videoFormatPicker.SelectedIndex = 0;
                ShowPresetValues(defaults);
                presetStatus.Text = UiText.Get("Discord defaults restored for this export. Save the preset to keep them.");
            };
            outputNamingButton.Click += (sender, args) => ShowOutputNaming();
            RefreshNamingButton();
            foreach (var box in new[] { comboBoxResolution, comboBoxFPS, comboBoxBitrate, comboBoxFileSizeMax })
                box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((sender, args) =>
                    Dispatcher.BeginInvoke(new Action(RefreshEffectiveSettings))));
            qualityMode.Checked += (sender, args) => RefreshEffectiveSettings();
            qualityMode.Unchecked += (sender, args) => RefreshEffectiveSettings();
            qualityValue.TextChanged += (sender, args) => RefreshEffectiveSettings();
            videoFormatPicker.SelectionChanged += (sender, args) => RefreshEffectiveSettings();
            RefreshEffectiveSettings();
            codecPicker.SelectionChanged += (sender, args) =>
            {
                if (applyingPreset) return;
                if (SelectedCodec() != "H.264") checkBoxFastExport.IsChecked = false;
                RefreshEncoderPicker(encoderProblem);
            };
            checkBoxFastExport.Checked += (sender, args) => RefreshEffectiveSettings();
            checkBoxFastExport.Unchecked += (sender, args) => RefreshEffectiveSettings();
            h264EncoderPicker.SelectionChanged += (sender, args) =>
            {
                if (applyingEncoder) return;
                var selected = h264EncoderPicker.SelectedItem as H264EncoderOption;
                if (selected == null) return;
                presets.PreferEncoder(SelectedCodec(), selected.Id);
                Persist("");
                RefreshEffectiveSettings();
            };
            retryH264OnCpu.Checked += (sender, args) => SaveRetryPreference();
            retryH264OnCpu.Unchecked += (sender, args) => SaveRetryPreference();

            var quickBinding = new CommandBinding(QuickExportCommand,
                (sender, args) => RequestQuickExport(),
                (sender, args) =>
                { args.CanExecute = !loadingMixer && !HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject); args.Handled = true; });
            // Keep the command reachable from the window and from the docked footer.
            CommandBindings.Add(quickBinding);
            if (exportPanel.CommandBindings.Count == 0)
                exportPanel.CommandBindings.Add(new CommandBinding(QuickExportCommand,
                    (sender, args) => RequestQuickExport(),
                    (sender, args) => { args.CanExecute = !loadingMixer; args.Handled = true; }));
            PreviewKeyDown += QueuePreviewKeyDown;
            ShortcutMap.Changed += RefreshShortcutLabels;
            Closed += (sender, args) => ShortcutMap.Changed -= RefreshShortcutLabels;
            quickShare = new QuickExportShareRow();
            exportPaneContent.Children.Add(quickShare);
            copyQuickExports.IsChecked = QuickExportClipboardPreference.Load(QuickClipboardPath);
            copyQuickExports.Checked += SaveQuickSharePreference;
            copyQuickExports.Unchecked += SaveQuickSharePreference;
            Activated += (sender, args) => RefreshQuickSharePreference();
            quickExportButton.Command = QuickExportCommand;
            videoClips.CollectionChanged += QuickScopeCollectionChanged;
            Closed += (s, e) =>
            {
                videoClips.CollectionChanged -= QuickScopeCollectionChanged;
                foreach (var clip in quickScopeObserved) clip.PropertyChanged -= QuickScopeClipChanged;
                quickScopeObserved.Clear();
            };
            QuickScopeCollectionChanged(null, null);
            RefreshShortcutLabels();
        }

        internal void SetCompactExportToolbar(bool compact)
        {
            compactExportToolbar = compact;
            UpdateExportToolbar();
            RefreshQuickScope();
        }

        private void UpdateExportToolbar()
        {
            var visibility = compactExportToolbar && exportSettingsToggle.IsChecked != true ? Visibility.Collapsed : Visibility.Visible;
            foreach (var button in new[] { savePresetButton, renderedPreviewButton, sequencePreviewButton, outputNamingButton, loudnessQueueButton })
                button.Visibility = visibility;
        }

        private void QuickScopeCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
        {
            var next = new HashSet<VideoClip>(videoClips);
            foreach (var clip in quickScopeObserved.Where(clip => !next.Contains(clip)).ToArray())
            { clip.PropertyChanged -= QuickScopeClipChanged; quickScopeObserved.Remove(clip); }
            foreach (var clip in next.Where(clip => !quickScopeObserved.Contains(clip)))
            { quickScopeObserved.Add(clip); clip.PropertyChanged += QuickScopeClipChanged; }
            RefreshQuickScope();
            RefreshEffectiveSettings();
        }

        private void QuickScopeClipChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(VideoClip.Encode) || args.PropertyName == nameof(VideoClip.Merge))
            {
                RefreshQuickScope();
                RefreshEffectiveSettings();
            }
            else if (args.PropertyName == nameof(VideoClip.AudioMixSummary)) RefreshEffectiveSettings();
        }

        internal void RefreshQuickScope()
        {
            RefreshNormalizeReelButton();
            if (dockOwner == null)
            {
                quickExportButton.Content = ShortcutMap.Current.PrimaryLabel(EditorCommand.QuickExport);
                quickExportButton.ToolTip = ShortcutMap.Current.Label(EditorCommand.QuickExport);
                return;
            }
            var key = ShortcutMap.Current.Describe(EditorCommand.QuickExport);
            int enabled = videoClips.Count(clip => clip.Encode || clip.Merge);
            bool marked = videoClips.Count == 0 && MarkedRangeProvider?.Invoke() != null;
            quickExportButton.Content = videoClips.Count > 0 ? UiText.Format("Quick export queue ({0})", enabled) :
                marked ? UiText.Get("Export marked range") : UiText.Get("Quick export");
            quickExportButton.ToolTip = videoClips.Count > 0 && enabled == 0 ?
                UiText.Get("Enable export or merge for a queued clip.") :
                videoClips.Count == 0 && !marked ? UiText.Get("Mark a shorter range or add a clip before exporting.") : key;
        }

        internal void DockIn(Window owner, ContentControl queue, ContentControl footer, Panel tools)
        {
            if (dockOwner != null) return;
            if (IsVisible) Hide();
            dockOwner = owner;
            dockQueue = queue;
            dockExport = footer;
            dockTools = tools;
            Content = null;
            managerRoot.Children.Remove(exportPanel);
            clipToolsIndex = exportToolbar.Children.IndexOf(clipTools);
            exportToolbar.Children.Remove(clipTools);
            exportToolbar.Children.Remove(buttonClearClips);
            historyBar.Children.Insert(historyBar.Children.IndexOf(workspaceQueueTitle), buttonClearClips);
            buttonClearClips.Margin = new Thickness(0, 0, 8, 0);
            AttachAttributeInspector(tools);
            tools.Children.Add(clipTools);
            originalFilenameIndex = Filename.DisplayIndex >= 0 ? Filename.DisplayIndex : dataGridClips.Columns.IndexOf(Filename);
            managerRoot.Margin = new Thickness(10, 4, 10, 4);
            exportPanel.Margin = new Thickness(10, 0, 10, 8);
            exportPanel.Padding = new Thickness(8, 5, 8, 5);
            exportSettingsToggle.IsChecked = false;
            exportSettingsToggle.Visibility = Visibility.Visible;
            exportOptions.Visibility = Visibility.Collapsed;
            workspaceQueueTitle.Visibility = removeWorkspaceClip.Visibility = Visibility.Visible;
            historyBar.Visibility = Visibility.Visible;
            queue.Content = managerRoot;
            footer.Content = exportPanel;
        }

        internal void SetCompactColumns(bool compact)
        {
            Visibility details = compact ? Visibility.Collapsed : Visibility.Visible;
            Volume.Visibility = MergeAudio.Visibility = EffectsColumn.Visibility = CropColumn.Visibility = AudioMixColumn.Visibility = details;
            Filename.Width = compact ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto;
            PreviewColumn.Width = compact ? new DataGridLength(70) : DataGridLength.Auto;
            Encode.Width = compact ? new DataGridLength(59) : DataGridLength.Auto;
            MergeClips.Width = compact ? new DataGridLength(64) : DataGridLength.Auto;
            ClipLength.Width = ClipStart.Width = ClipEnd.Width = compact ? new DataGridLength(62) : DataGridLength.Auto;
            MergeClips.Header = compact ? UiText.Get("Merge") : UiText.Get("Merge to single file");
            Filename.DisplayIndex = compact ? 1 : originalFilenameIndex;
        }

        internal void ReleaseDock()
        {
            if (dockOwner == null) return;
            dockQueue.Content = null;
            dockExport.Content = null;
            ReleaseAttributeInspector(dockTools);
            dockTools.Children.Remove(clipTools);
            historyBar.Children.Remove(buttonClearClips);
            buttonClearClips.Margin = new Thickness(0);
            exportToolbar.Children.Insert(clipToolsIndex, clipTools);
            exportToolbar.Children.Add(buttonClearClips);
            managerRoot.Children.Add(exportPanel);
            SetCompactColumns(false);
            if (!closed) Content = managerRoot;
            managerRoot.Margin = new Thickness(12);
            exportPanel.Margin = new Thickness(0, 10, 0, 0);
            exportPanel.Padding = new Thickness(12);
            exportSettingsToggle.Visibility = workspaceQueueTitle.Visibility = removeWorkspaceClip.Visibility = Visibility.Collapsed;
            exportOptions.Visibility = Visibility.Visible;
            dockOwner = null;
            SetCompactExportToolbar(false);
            dockQueue = dockExport = null;
            dockTools = null;
            ShowDockedSequence = null;
        }

        private void ApplyPreset()
        {
            ShowPresetValues(sessionPreset ?? presets.Items.Single(item => item.Name == presets.Active));
        }

        private void ShowPresetValues(ExportPreset preset)
        {
            applyingPreset = true;
            comboBoxResolution.Text = preset.Width + "x" + preset.Height;
            comboBoxFPS.Text = preset.Fps.ToString(CultureInfo.InvariantCulture);
            comboBoxBitrate.Text = preset.Bitrate.ToString(CultureInfo.InvariantCulture);
            qualityMode.IsChecked = preset.Quality.HasValue;
            qualityValue.Text = (preset.Quality ?? 23).ToString(CultureInfo.InvariantCulture);
            comboBoxFileSizeMax.Text = preset.LimitMiB.ToString(CultureInfo.InvariantCulture);
            codecPicker.SelectedIndex = preset.Codec == "AV1" ? 2 : preset.Codec == "HEVC" ? 1 : 0;
            checkBoxFastExport.IsChecked = preset.Fast;
            applyingPreset = false;
            RefreshEncoderPicker(encoderProblem);
        }

        private ExportPreset ReadCurrentPreset()
        {
            var resolution = comboBoxResolution.Text.Split(new[] { 'x', 'X', '×' });
            int width, height, fps, bitrate, limit;
            if (resolution.Length != 2 || !int.TryParse(resolution[0], out width) ||
                !int.TryParse(resolution[1], out height) || !int.TryParse(comboBoxFPS.Text, out fps) ||
                !int.TryParse(comboBoxBitrate.Text, out bitrate) || !int.TryParse(comboBoxFileSizeMax.Text, out limit))
                throw new InvalidDataException(UiText.Get("Enter a resolution such as 1280x720 and whole numbers for FPS, bitrate, and size."));
            int quality = 0;
            if (qualityMode.IsChecked == true && !int.TryParse(qualityValue.Text, out quality))
                throw new InvalidDataException(UiText.Get("Quality must be a whole number from 1 to 51."));
            var preset = new ExportPreset { Quality = qualityMode.IsChecked == true ? (int?)quality : null, Name = presets.Active, Width = width, Height = height, Fps = fps,
                Bitrate = bitrate, LimitMiB = limit, Codec = SelectedCodec(),
                Fast = checkBoxFastExport.IsChecked == true };
            preset.Validate();
            return preset;
        }

        private void SaveCurrentPreset()
        {
            try
            {
                var preset = ReadCurrentPreset();
                presets.Items[presets.Items.FindIndex(item => item.Name == presets.Active)] = preset;
                sessionPreset = null;
                Persist(UiText.Format("Saved {0}.", UiText.Get(preset.Name)));
            }
            catch (InvalidDataException ex) { presetStatus.Text = ex.Message; }
        }

        private void Persist(string success)
        {
            try { presets.Save(presetPath); presetStatus.Text = success; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { presetStatus.Text = UiText.Get("Couldn't save presets: ") + ex.Message; }
        }

        private void SequenceQueueChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
        {
            sequencePreviewButton.IsEnabled = videoClips.Count != 0;
            workspaceQueueTitle.Text = UiText.Format("Clip queue · {0}", videoClips.Count);
        }

        private void ShowSequence()
        {
            if (!CommitClipEdit()) return;
            if (ShowDockedSequence != null) { ShowDockedSequence(); return; }
            if (sequenceWindow != null) { sequenceWindow.Activate(); return; }
            PauseForMixer?.Invoke();
            sequenceWindow = new SequencePreviewWindow(videoClips) { Owner = DialogOwner };
            SetStoryboardSequence(sequenceWindow);
            sequenceWindow.Closed += (sender, args) => { sequenceWindow = null; SetStoryboardSequence(null); };
            sequenceWindow.Show();
        }

        private void RefreshAudioMixerButton()
        {
            audioMixerButton.IsEnabled = !loadingMixer && dataGridClips.SelectedItems.Count == 1 && dataGridClips.SelectedItem is VideoClip;
            cropClipButton.IsEnabled = effectsClipButton.IsEnabled = animationClipButton.IsEnabled = audioMixerButton.IsEnabled;
            loudnessButton.IsEnabled = !loadingMixer && dataGridClips.SelectedItems.Count > 0;
            RefreshNormalizeReelButton();
            if (multiOutputButton != null) multiOutputButton.IsEnabled = !loadingMixer && dataGridClips.SelectedItems.Count > 0;
        }

        private async Task ShowAnimationAsync()
        {
            if (loadingMixer || !CommitClipEdit()) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (clip == null) return;
            var index = videoClips.IndexOf(clip) + 1;
            var snapshot = clip.CopyForEditingOrExport();
            var token = mixerLifetime.Token;
            loadingMixer = true;
            RefreshAudioMixerButton();
            try
            {
                if (!File.Exists(snapshot.filePath)) throw new FileNotFoundException(UiText.Get("Relink the recording before exporting."));
                var webp = await Task.Run(() => AnimationOptions.SupportsWebP(token), token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    var dialog = new AnimationWindow(snapshot, webp) { Owner = DialogOwner };
                    if (dialog.ShowDialog() != true) return;
                    var queue = ExportQueue.Shared;
                    var batch = new ExportSnapshot(snapshot, index, dialog.Result, presets.Naming);
                    var plan = batch.Plan(queue.Reservations, false);
                    var submitted = queue.Enqueue(batch, plan, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    ShowExportQueue();
                    var running = ObserveExport(submitted);
                    running.ContinueWith(task => GC.KeepAlive(task.Exception), TaskContinuationOptions.OnlyOnFaulted);
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested) presetStatus.Text = ex.Message;
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    loadingMixer = false;
                    RefreshAudioMixerButton();
                    CommandManager.InvalidateRequerySuggested();
                }).Task.ConfigureAwait(false);
            }
        }

        private async Task ShowVideoAdjustmentsAsync(bool effects)
        {
            if (loadingMixer || !CommitClipEdit()) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (clip == null) return;
            var snapshot = clip.CopyForEditingOrExport();
            var token = mixerLifetime.Token;
            loadingMixer = true;
            RefreshAudioMixerButton();
            try
            {
                var preset = ReadCurrentPreset();
                presetStatus.Text = effects ? UiText.Get("Reading effects preview…") : UiText.Get("Reading crop preview…");
                var media = await Task.Run(() => CropMedia.Load(snapshot.filePath, snapshot.Start, token), token)
                    .ConfigureAwait(false);
                var supported = effects ? await Task.Run(() => VideoEffectEntry.Probe(token), token).ConfigureAwait(false) : null;
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                    PauseForMixer?.Invoke();
                    presetStatus.Text = "";
                    if (effects)
                    {
                        var dialog = new EffectsWindow(media, preset, snapshot, supported) { Owner = DialogOwner };
                        if (dialog.ShowDialog() != true || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                        clip.Effects = dialog.Result;
                        presetStatus.Text = clip.Effects == null ? UiText.Get("Effects removed.") : UiText.Get("Effects applied to the selected clip.");
                    }
                    else
                    {
                        var dialog = new CropWindow(media, preset, snapshot) { Owner = DialogOwner };
                        if (dialog.ShowDialog() != true || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                        clip.Crop = dialog.Result;
                        presetStatus.Text = clip.Crop == null ? UiText.Get("Crop removed.") : UiText.Get("Output crop applied to the selected clip.");
                    }
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception ||
                ex is OperationCanceledException || ex is ArgumentException || ex is NotSupportedException)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested) presetStatus.Text = ex.Message;
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    loadingMixer = false;
                    RefreshAudioMixerButton();
                    CommandManager.InvalidateRequerySuggested();
                }).Task.ConfigureAwait(false);
            }
        }

        private VideoClip[] GetReelClips() => videoClips.Where(clip => clip.Merge).ToArray();

        private void RefreshNormalizeReelButton()
        {
            bool hasMerge = videoClips.Any(clip => clip.Merge);
            normalizeReelButton.IsEnabled = !loadingMixer && hasMerge;
            normalizeReelButton.ToolTip = UiText.Get(hasMerge
                ? "Analyze the clips marked Merge. Nothing changes until you apply gain."
                : "Mark clips for Merge to normalize reel audio.");
        }

        private void ShowLoudness(bool queue, bool reel = false)
        {
            if (loadingMixer || !CommitClipEdit()) return;
            var selected = new HashSet<VideoClip>(dataGridClips.SelectedItems.OfType<VideoClip>());
            var clips = reel ? GetReelClips() : queue ? videoClips.Where(c => c.Encode || c.Merge).ToArray()
                : videoClips.Where(selected.Contains).ToArray();
            if (clips.Length == 0) { presetStatus.Text = UiText.Get("Add a clip and select it for export or merge."); return; }
            PauseForMixer?.Invoke();
            var dialog = new LoudnessWindow(clips, reel) { Owner = DialogOwner };
            if (dialog.ShowDialog() != true || dialog.Changes == null) return;
            var changes = dialog.Changes.Where(entry => videoClips.Contains(entry.Key)).ToArray();
            if (changes.Length == 0) return;
            var before = changes.Select(c => c.Key.Loudness).ToArray();
            Action apply = () => { foreach (var entry in changes) entry.Key.SetLoudness(entry.Value); };
            Action undo = () => { for (int i = 0; i < changes.Length; i++) changes[i].Key.SetLoudness(before[i]); };
            apply();
            editHistory?.Record("Change clip loudness", undo, apply);
            presetStatus.Text = UiText.Get("Loudness adjustments saved. Audio will be re-encoded.");
        }

        private async Task ShowAudioMixerAsync()
        {
            if (loadingMixer || !CommitClipEdit()) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (clip == null) return;
            var snapshot = clip.CopyForEditingOrExport();
            var token = mixerLifetime.Token;
            loadingMixer = true;
            RefreshAudioMixerButton();
            CommandManager.InvalidateRequerySuggested();
            try
            {
                presetStatus.Text = UiText.Get("Reading audio tracks…");
                var streams = await Task.Run(() => AudioMixer.Probe(snapshot.filePath, token), token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                    PauseForMixer?.Invoke();
                    presetStatus.Text = "";
                    var mixer = new AudioMixerWindow(snapshot, streams) { Owner = DialogOwner };
                    if (mixer.ShowDialog() != true || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                    if (mixer.LoudnessChanged) clip.ApplyMixAndLoudness(mixer.Result, mixer.LoudnessResult);
                    else clip.CustomAudio = mixer.Result;
                    presetStatus.Text = clip.CustomAudio == null ? UiText.Get("Legacy audio settings restored.") : UiText.Get("Audio mix applied to the selected clip.");
                    RefreshEffectiveSettings();
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception ||
                ex is System.Runtime.Serialization.SerializationException || ex is OperationCanceledException)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested) presetStatus.Text = ex.Message;
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    loadingMixer = false;
                    RefreshAudioMixerButton();
                    CommandManager.InvalidateRequerySuggested();
                }).Task.ConfigureAwait(false);
            }
        }

        internal void OpenDockedExportSettings() { exportSettingsToggle.IsChecked = true; }
        internal void OpenDockedOutputNaming() { ShowOutputNaming(); }

        private void ShowOutputNaming()
        {
            if (!CommitClipEdit()) return;
            var dialog = new ExportNamingWindow(presets.Naming, videoClips, ExportPlan.OutputFolder) { Owner = DialogOwner };
            if (dialog.ShowDialog() != true) return;
            presets.Naming = dialog.Options;
            Persist(UiText.Get("Output naming saved."));
            RefreshNamingButton();
        }

        private void RefreshNamingButton()
        {
            outputNamingButton.Content = presets.Naming?.Enabled == true ? UiText.Get("Names: template…") : UiText.Get("Output names…");
        }

        private string encoderProblem;
        private string SelectedCodec() { return codecPicker.SelectedIndex == 2 ? "AV1" : codecPicker.SelectedIndex == 1 ? "HEVC" : "H.264"; }

        private bool ExportWebM => videoFormatPicker.SelectedIndex == 1;

        private void RefreshEffectiveSettings()
        {
            if (applyingPreset) return;
            qualityValue.IsEnabled = qualityMode.IsChecked == true;
            codecPicker.IsEnabled = comboBoxFileSizeMax.IsEnabled = !ExportWebM;
            mp4SizeOptions.Visibility = mp4CodecOptions.Visibility = mp4FastOptions.Visibility = mp4EncoderOptions.Visibility =
                ExportWebM ? Visibility.Collapsed : Visibility.Visible;
            try
            {
                if (ExportWebM)
                {
                    h264EncoderPicker.IsEnabled = retryH264OnCpu.IsEnabled = checkBoxFastExport.IsEnabled = false;
                    qualityScale.Text = "CRF (1–51)";
                    qualityStatus.Text = "";
                    effectiveSettings.Text = UiText.Get("WebM · VP9 + Opus · software encoding · no size cap or Fast mode.");
                    RefreshDiscordCompatibility(presets.Items.Single(item => item.Name == presets.Active), true);
                    return;
                }
                var preset = ReadCurrentPreset();
                RefreshDiscordCompatibility(preset, false);
                bool h264 = preset.Codec == "H.264";
                string cpu = H264EncoderProbe.Software(preset.Codec);
                h264EncoderPicker.IsEnabled = !probing;
                retryH264OnCpu.IsEnabled = cpuReady;
                checkBoxFastExport.IsEnabled = h264;
                var active = h264EncoderPicker.SelectedItem as H264EncoderOption;
                string label = active == null ? null : UiText.Get(active.Label);
                if (active != null && !active.Ready && active.Id != cpu && cpuReady &&
                    retryH264OnCpu.IsChecked == true)
                    label = UiText.Format("{0} (saved hardware unavailable)", UiText.Get(H264EncoderProbe.Label(cpu)));
                bool qualityEnabled = preset.Quality.HasValue;
                string scale = active == null ? "CRF"
                    : active.Id.EndsWith("_nvenc", StringComparison.Ordinal) ? "CQ" : active.Id.EndsWith("_qsv", StringComparison.Ordinal) ? "ICQ" : active.Id.EndsWith("_amf", StringComparison.Ordinal) ? "QP" : "CRF";
                qualityScale.Text = scale + " (1–51)";
                qualityStatus.Text = !qualityEnabled ? "" : preset.LimitMiB > 0
                    ? UiText.Get("The size cap overrides quality and uses verified bitrate retries.")
                    : active != null && active.Ready && active.Id != cpu && !active.QualityReady
                        ? UiText.Get("The hardware quality probe failed. Choose software or enable CPU fallback.")
                        : preset.Fast ? UiText.Get("Quality applies only when encoding, not to Fast stream copy.")
                        : UiText.Get("Lower values mean higher quality. Scales are not equivalent.");
                effectiveSettings.Text = UiText.Get(presets.Active) + "  |  " + preset.Describe(label) + " · MP4" + (!h264
                    ? " · " + UiText.Get("Older players and the JVT preview may not decode this codec.") : "");
            }
            catch (InvalidDataException ex)
            {
                discordCompatibilityPanel.Visibility = Visibility.Collapsed;
                effectiveSettings.Text = ex.Message;
            }
        }

        private void RefreshDiscordCompatibility(ExportPreset preset, bool webm)
        {
            bool separate = preset.IsDiscord && videoClips.Any(clip =>
            {
                if ((!clip.Encode && !clip.Merge) || clip.CustomAudio?.Separate != true || clip.CustomAudio.Tracks == null) return false;
                var active = clip.CustomAudio.Tracks.Where(track => track != null && !track.Muted).ToArray();
                return (active.Any(track => track.Solo) ? active.Count(track => track.Solo) : active.Length) > 1;
            });
            string warning = preset.DiscordCompatibilityWarning(separate, webm);
            discordCompatibilityWarning.Text = warning;
            discordCompatibilityPanel.Visibility = warning.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            restoreDiscordDefaults.Visibility = preset.IsDiscord && (webm || preset.HasDiscordCompatibilityWarning) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SaveRetryPreference()
        {
            if (applyingEncoder) return;
            presets.RetryH264OnCpu = retryH264OnCpu.IsChecked == true;
            Persist("");
            RefreshEffectiveSettings();
        }

        private bool EncoderCpuReady(string codec)
        {
            return codec == SelectedCodec() ? cpuReady :
                detected.Any(option => option.Id == H264EncoderProbe.Software(codec) && option.Ready);
        }

        private string ResolveEncoder(ExportPreset preset, out string notice)
        {
            notice = null;
            string cpu = H264EncoderProbe.Software(preset.Codec);
            string configured = presets.PreferredEncoder(preset.Codec) ?? cpu;
            if (!H264EncoderProbe.Encoders(preset.Codec).Contains(configured)) configured = cpu;
            var chosen = preset.Codec == SelectedCodec() ? h264EncoderPicker.SelectedItem as H264EncoderOption
                : detected.FirstOrDefault(option => option.Id == configured)
                    ?? new H264EncoderOption(configured, H264EncoderProbe.Label(configured), false, encoderProblem);
            bool fallbackReady = EncoderCpuReady(preset.Codec);
            if (probing && (preset.Codec != "H.264" || (presets.PreferredEncoder(preset.Codec) ?? cpu) != cpu))
                throw new InvalidOperationException(UiText.Get("JVT is still checking the saved hardware encoder. Try again when the check finishes."));
            if (chosen == null) throw new InvalidOperationException(UiText.Get("Choose a working video encoder."));
            if (chosen.Ready)
            {
                if (chosen.Id == cpu) return null;
                if (!preset.Quality.HasValue || preset.LimitMiB > 0 || chosen.QualityReady) return chosen.Id;
                if (!fallbackReady || retryH264OnCpu.IsChecked != true)
                    throw new InvalidOperationException(UiText.Get("The hardware quality probe failed. Choose software or enable CPU fallback."));
                notice = UiText.Get("CPU fallback (hardware quality unavailable)");
                return null;
            }
            if (chosen.Id != cpu && fallbackReady && retryH264OnCpu.IsChecked == true)
            {
                notice = UiText.Format("CPU fallback ({0} unavailable)", UiText.Get(H264EncoderProbe.Label(chosen.Id)));
                return null;
            }
            throw new InvalidOperationException(UiText.Format("{0} cannot be used. Choose a working encoder or enable CPU fallback, if available. {1}", UiText.Get(chosen.Label), chosen.Detail));
        }

        private void RecordingDragOver(object sender, System.Windows.DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            e.Effects = QueueRecording != null && paths != null && paths.Any(RecentRecordings.Supported)
                ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
            e.Handled = true;
        }

        private async void RecordingDrop(object sender, System.Windows.DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            e.Handled = true;
            if (QueueRecording == null) return;
            var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (paths == null) return;
            foreach (var path in paths.Where(RecentRecordings.Supported).Take(20))
            {
                try { await QueueRecording(path).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    await Dispatcher.InvokeAsync(() => presetStatus.Text = ex.Message).Task.ConfigureAwait(false);
                    return;
                }
            }
        }

        internal bool CommitClipEdit()
        {
            return dataGridClips.CommitEdit(DataGridEditingUnit.Cell, true) &&
                dataGridClips.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private void QueuePreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            e.Handled = HandleQueueShortcut(ShortcutMap.Current.Find(e), e.IsRepeat);
        }

        private bool HandleQueueShortcut(EditorCommand command, bool repeat)
        {
            if (command == EditorCommand.QuickExport)
            {
                if (!repeat && !loadingMixer) RequestQuickExport();
                return true;
            }
            if (editHistory == null || (command != EditorCommand.Undo && command != EditorCommand.Redo)) return false;
            if (!repeat) ReplayHistory(command == EditorCommand.Undo);
            return true;
        }

        private void RefreshShortcutLabels()
        {
            RefreshQuickScope();
            RefreshQueueActions();
        }

        private void ReplayHistory(bool undo)
        {
            if (!CommitClipEdit()) return;
            if (undo) editHistory.Undo();
            else editHistory.Redo();
        }

        private void RefreshQueueActions()
        {
            if (editHistory == null) return;
            MainWindow.UpdateHistoryButton(undoQueueButton, "Undo", editHistory.UndoName, ShortcutMap.Current.Describe(EditorCommand.Undo));
            MainWindow.UpdateHistoryButton(redoQueueButton, "Redo", editHistory.RedoName, ShortcutMap.Current.Describe(EditorCommand.Redo));
            queueHistoryStatus.Text = editHistory.UndoName == null
                ? (editHistory.RedoName == null ? UiText.Get("No edits yet") : UiText.Format("Next redo: {0}", UiText.Get(editHistory.RedoName)))
                : UiText.Format("Last edit: {0}", UiText.Get(editHistory.UndoName));
            var index = videoClips.IndexOf(dataGridClips.SelectedItem as VideoClip);
            bool one = dataGridClips.SelectedItems.Count == 1;
            moveClipUpButton.IsEnabled = one && index > 0;
            moveClipDownButton.IsEnabled = one && index >= 0 && index < videoClips.Count - 1;
            editSelectedRange.IsEnabled = one && index >= 0;
        }

        internal void ShowRangeEditor()
        {
            if (dataGridClips.SelectedItems.Count != 1) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (!(videoClips is EditingQueue) || clip == null || !CommitClipEdit())
            {
                presetStatus.Text = UiText.Get("Select a clip in the queue.");
                return;
            }
            PauseForMixer?.Invoke();
            var at = SourcePlayhead?.Invoke(clip);
            var editor = new ClipRangeWindow(clip, at) { Owner = DialogOwner };
            if (editor.ShowDialog() == true)
                ApplyRangeOperation(editor.Operation, editor.From, editor.To, at);
        }

        private void ApplyRangeOperation(string operation, TimeSpan from = default(TimeSpan), TimeSpan to = default(TimeSpan),
            TimeSpan? capturedAt = null)
        {
            var queue = videoClips as EditingQueue;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (queue == null || clip == null || !CommitClipEdit()) return;
            int index = queue.IndexOf(clip);
            if (index < 0) return;
            var at = capturedAt ?? SourcePlayhead?.Invoke(clip);
            if (operation == "split" && !ClipRangeEditing.CanSplit(clip, at))
            {
                presetStatus.Text = UiText.Get("Move the source playhead inside the selected clip to split.");
                return;
            }
            if (operation == "remove" && !ClipRangeEditing.CanRemove(clip, from, to)) return;

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in queue)
            {
                names.Add(item.OutputName ?? "");
                if (!string.IsNullOrEmpty(item.filePath)) names.Add(Path.GetFileName(item.filePath));
            }
            try
            {
                if (Directory.Exists(ExportPlan.OutputFolder))
                    names.UnionWith(Directory.EnumerateFileSystemEntries(ExportPlan.OutputFolder).Select(Path.GetFileName));
                names.UnionWith(ExportQueue.Shared.Reservations.Select(Path.GetFileName));

                var fragments = operation == "duplicate" ? new[] { ClipRangeEditing.Duplicate(clip, names) }
                    : operation == "split" ? ClipRangeEditing.Split(clip, at.Value, names)
                    : ClipRangeEditing.Remove(clip, from, to, names);
                int insertIndex = operation == "duplicate" ? index + 1 : index;
                string action = operation == "duplicate" ? "Duplicate clip" : operation == "split" ? "Split clip" : "Remove marked range";
                queue.EditClip(insertIndex, operation == "duplicate" ? 0 : 1, fragments, action);
                dataGridClips.SelectedItem = fragments.FirstOrDefault();
                if (fragments.Length > 0) dataGridClips.ScrollIntoView(fragments[0]);
                presetStatus.Text = UiText.Get(action);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                presetStatus.Text = UiText.Format("Could not edit this clip: {0}", ex.Message);
            }
        }

        private void MoveSelectedClip(int offset)
        {
            var clip = dataGridClips.SelectedItem as VideoClip;
            MoveClip(clip, videoClips.IndexOf(clip) + offset);
        }

        private void MoveClip(VideoClip clip, int destination)
        {
            var source = videoClips.IndexOf(clip);
            if (source < 0 || destination < 0 || destination >= videoClips.Count ||
                source == destination || !CommitClipEdit()) return;
            videoClips.Move(source, destination);
            dataGridClips.SelectedItem = clip;
            if (queueStoryboardCards.IsVisible) queueStoryboardCards.ScrollIntoView(clip);
            else dataGridClips.ScrollIntoView(clip);
            RefreshQueueActions();
        }

        private sealed class QueueDropHandler : DefaultDropHandler
        {
            private readonly ClipsManager owner;
            internal QueueDropHandler(ClipsManager owner) { this.owner = owner; }

            public override void DragOver(IDropInfo drop)
            {
                if (drop.Data is VideoClip clip && owner.videoClips.Contains(clip))
                {
                    drop.Effects = System.Windows.DragDropEffects.Move;
                    drop.DropTargetAdorner = DropTargetAdorners.Insert;
                }
            }

            public override void Drop(IDropInfo drop)
            {
                if (!(drop.Data is VideoClip clip)) return;
                int original = owner.videoClips.IndexOf(clip);
                int destination = drop.UnfilteredInsertIndex;
                if (original < destination) destination--;
                owner.MoveClip(clip, destination);
            }
        }

        private void DataGridContextDelete_Click(object sender, RoutedEventArgs e)
        {
            if (dataGridClips.SelectedItem == null || !CommitClipEdit()) return;

            videoClips.Remove((VideoClip)dataGridClips.SelectedItem);
        }

        private void DataGridClips_Unloaded(object sender, RoutedEventArgs e)
        {
            System.Windows.Controls.DataGrid grid = (System.Windows.Controls.DataGrid)sender;
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        //public bool closingApplication = false;

        /*private void ClipsManager_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            //dataGridClips.CommitEdit();
            
            if(!closingApplication)
            {
                this.Visibility = Visibility.Hidden;
                e.Cancel = true;
            }
            else
            {
                this.Loaded -= ClipsManager_Loaded;
                dataGridClips.Unloaded -= DataGridClips_Unloaded;
                this.Closing -= ClipsManager_Closing;
                buttonEncode.Click -= ButtonEncode_Click;
                buttonClearClips.Click -= ButtonClearClips_Click;
                base.Close();
            }
        }*/

        private void ButtonClearClips_Click(object sender, RoutedEventArgs e)
        {
            if (!CommitClipEdit()) return;
            videoClips.Clear();
        }

        public void RefreshDatagrid()
        {
            // dataGridClips.ItemsSource = null;
            //dataGridClips.ItemsSource = videoClips;
            Console.WriteLine("Refreshing datagrid, clips: " + videoClips.Count);
            CollectionViewSource.GetDefaultView(dataGridClips.ItemsSource).Refresh();
           // dataGridClips.Items.Refresh();
        }

        private void ButtonEncode_Click(object sender, RoutedEventArgs e)
        {
            StartExport(false);
        }

        internal void RequestQuickExportAfterEncoderCheck()
        {
            if (probing) { quickAfterProbe = true; return; }
            RequestQuickExport();
        }

        internal void RequestQuickExport()
        {
            if (dockOwner == null || videoClips.Count != 0)
            {
                StartExport(true);
                return;
            }
            var marked = MarkedRangeProvider?.Invoke();
            if (marked != null) StartExport(true, new[] { marked });
            else presetStatus.Text = UiText.Get("Mark a shorter range or add a clip before exporting.");
        }

        private void ShowExportQueue()
        {
            if (ShowDockedExports?.Invoke() == true) return;
            if (exportQueueWindow != null) { exportQueueWindow.Activate(); return; }
            exportQueueWindow = new ExportQueueWindow(ExportQueue.Shared) { Owner = DialogOwner };
            exportQueueWindow.Closed += (sender, args) => exportQueueWindow = null;
            exportQueueWindow.Show();
        }

        internal void ExportHighlight(VideoClip clip)
        {
            StartExport(true, new[] { clip });
        }

        internal void ExportEntireSource(VideoClip clip)
        {
            StartExport(true, new[] { clip }, allowClipboard: false);
        }

        private void RefreshQuickSharePreference()
        {
            updatingQuickSharePreference = true;
            copyQuickExports.IsChecked = QuickExportClipboardPreference.Load(QuickClipboardPath);
            updatingQuickSharePreference = false;
        }

        private void SaveQuickSharePreference(object sender, RoutedEventArgs args)
        {
            if (updatingQuickSharePreference) return;
            try { QuickExportClipboardPreference.Save(QuickClipboardPath, copyQuickExports.IsChecked == true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                RefreshQuickSharePreference();
                presetStatus.Text = UiText.Get("Could not save the clipboard preference.");
            }
        }

        private async void StartExport(bool quick, IEnumerable<VideoClip> clips = null, bool allowClipboard = true)
        {
            if (loadingMixer || !CommitClipEdit()) return;
            // Do not change clipboard behavior for an already queued job if the user later opts in.
            bool copyOnFinish = quick && allowClipboard && QuickExportClipboardPreference.Load(QuickClipboardPath);
            try
            {
                var results = await ExportClipsAsync(quick, clips ?? videoClips).ConfigureAwait(false);
                if (results.Count > 0)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        var clipboard = QuickExportClipboardOutcome.NotRequested;
                        if (!closed)
                        {
                            presetStatus.Text = UiText.Format("{0} output(s) saved.", results.Count);
                            if (quick)
                                clipboard = quickShare.ShowOutputs(results, copyOnFinish && HostVisible &&
                                    QuickExportClipboardPreference.Load(QuickClipboardPath));
                        }
                        MainWindow.NotifyExportCompleted(results, clipboard == QuickExportClipboardOutcome.Copied
                            ? ExportClipboardOutcome.Copied : clipboard == QuickExportClipboardOutcome.Failed
                            ? ExportClipboardOutcome.Failed : ExportClipboardOutcome.NotRequested);
                    }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() => presetStatus.Text = ex.Message).Task.ConfigureAwait(false);
            }
        }

        internal Task<List<ExportResult>> ExportCurrentAsync(bool quick)
        {
            return ExportClipsAsync(quick, videoClips);
        }

        private async Task<List<ExportResult>> ExportClipsAsync(bool quick, IEnumerable<VideoClip> clips)
        {
            var preset = ReadCurrentPreset();
            bool webm = ExportWebM;
            var exportClips = new ObservableCollection<VideoClip>(clips.Select(clip => clip.CopyForEditingOrExport()));
            var enabled = exportClips.Where(clip => clip.Encode || clip.Merge).ToList();
            if (enabled.Count == 0) throw new InvalidDataException(UiText.Get("Add a clip and select it for export or merge."));
            var missing = enabled.FirstOrDefault(clip => !File.Exists(clip.filePath));
            if (missing != null)
                throw new InvalidDataException(UiText.Format("Source is missing: {0}. Relink it in the main window.", missing.filePath));
            string notice = null;
            string hardwareCodec = webm ? null : ResolveEncoder(preset, out notice);
            var snapshot = new ExportSnapshot(exportClips, preset, presets.Naming, hardwareCodec,
                !webm && cpuReady && retryH264OnCpu.IsChecked == true, notice, webm);
            var queue = ExportQueue.Shared;
            var plan = snapshot.Plan(queue.Reservations, false);
            var existing = snapshot.AutomaticNames ? new List<string>() : plan.Paths.Where(File.Exists).ToList();
            if (existing.Count > 0 && quick)
                throw new IOException(UiText.Format("Quick export stopped: {0} already exists. Rename the clip or use Export… to approve replacement.", Path.GetFileName(existing[0])));
            if (existing.Count > 0 && System.Windows.MessageBox.Show(DialogOwner, UiText.Format("Replace {0} existing output file(s)?", existing.Count), UiText.Get("Confirm replacement"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                throw new OperationCanceledException();

            var approved = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            var job = queue.Enqueue(snapshot, plan, approved);
            return await ObserveExport(job).ConfigureAwait(false);
        }

        private async Task<List<ExportResult>> ObserveExport(ExportJob job)
        {
            ownedJobs.Add(job);
            job.PropertyChanged += OwnedJobChanged;
            OwnedJobChanged(job, null);
            // Existing player pause behavior is limited to submitting the export, not each process.
            OnEncodingBegin(this, EventArgs.Empty);
            try
            {
                var results = await job.Completion.Task.ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => presetStatus.Text = job.Details).Task.ConfigureAwait(false);
                return results;
            }
            catch
            {
                await Dispatcher.InvokeAsync(() => presetStatus.Text = job.Details).Task.ConfigureAwait(false);
                throw;
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    job.PropertyChanged -= OwnedJobChanged;
                    ownedJobs.Remove(job);
                    OwnedJobChanged(null, null);
                }).Task.ConfigureAwait(false);
            }
        }

        private void OwnedJobChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            var active = ownedJobs.FirstOrDefault(job => job.State == "Running" || job.State == "Cancelling");
            var taskbar = DialogOwner.TaskbarItemInfo ?? (DialogOwner.TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo());
            taskbar.ProgressState = active != null ? System.Windows.Shell.TaskbarItemProgressState.Normal
                : ownedJobs.Any(job => job.State == "Pending") ? System.Windows.Shell.TaskbarItemProgressState.Indeterminate
                : System.Windows.Shell.TaskbarItemProgressState.None;
            encodingProgressBar.Value = taskbar.ProgressValue = active?.Fraction ?? 0;
            if (active != null || ownedJobs.Any(job => job.State == "Pending"))
                presetStatus.Text = active == null ? UiText.Get("Export queued.") : UiText.Format("{0} · {1} · {2} · ETA {3}", UiText.Get(active.State), active.Percent,
                    active.Speed, active.Remaining);
        }

        private async void ClipsManager_Loaded(object sender, RoutedEventArgs e)
        {
            managerRoot.Loaded -= ClipsManager_Loaded;
            RefreshDatagrid();
            string problem = null;
            try
            {
                detected = await H264EncoderProbe.DetectAllAsync(FFmpegRuntime.GetEncoderPath()).ConfigureAwait(false);
            }
            catch (Exception ex) { problem = ex.Message; }
            await Dispatcher.InvokeAsync(() => { if (!closed) ApplyDetectedEncoders(problem); }).Task.ConfigureAwait(false);
        }

        private void RefreshEncoderPicker(string problem)
        {
            string codec = SelectedCodec();
            string[] ids = H264EncoderProbe.Encoders(codec);
            string cpuId = ids[0];
            var cpu = detected.FirstOrDefault(x => x.Id == cpuId)
                ?? new H264EncoderOption(cpuId, H264EncoderProbe.Label(cpuId), probing && codec == "H.264", problem);
            cpuReady = cpu.Ready;
            var available = new List<H264EncoderOption> { cpu };
            var vendors = detected.Where(option => option.Id != cpuId && ids.Contains(option.Id)).ToList();
            available.AddRange(vendors.Where(option => option.Ready));
            string preference = presets.PreferredEncoder(codec);
            var selected = available.FirstOrDefault(option => option.Id == preference);
            if (selected == null && preference != null && ids.Contains(preference))
            {
                var old = vendors.FirstOrDefault(option => option.Id == preference);
                selected = new H264EncoderOption(preference,
                    UiText.Format("{0} (unavailable)", UiText.Get(H264EncoderProbe.Label(preference))), false, old == null ? problem : old.Detail);
                available.Add(selected);
            }
            applyingEncoder = true;
            h264EncoderPicker.ItemsSource = available;
            h264EncoderPicker.SelectedItem = selected ?? cpu;
            applyingEncoder = false;
            hardwareStatus.Text = probing ? UiText.Get("Checking available encoders…") :
                problem ?? ((cpuReady ? "" : UiText.Get("CPU unavailable · ")) + string.Join(" · ", vendors
                    .Select(option => option.Label + ": " + (option.Ready ? UiText.Get("ready") : UiText.Get("unavailable")))));
            hardwareStatus.ToolTip = problem ?? string.Join(Environment.NewLine + Environment.NewLine,
                vendors.Select(option => option.Label + ": " + option.Detail));
            RefreshEffectiveSettings();
        }

        private void ApplyDetectedEncoders(string problem)
        {
            probing = false;
            encoderProblem = problem;
            RefreshEncoderPicker(problem);
            if (quickAfterProbe)
            {
                quickAfterProbe = false;
                if (HostVisible) RequestQuickExport();
            }
        }
    }
}
