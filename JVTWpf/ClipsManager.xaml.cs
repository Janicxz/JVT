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
using System.Windows.Forms;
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
        FFmpegEncoder encoder;
        public event EventHandler OnEncodingBegin = delegate { };
        private readonly string presetPath;
        private readonly ExportPresets presets;
        private bool applyingPreset;
        private bool exporting;
        private bool loadingMixer;
        private SequencePreviewWindow sequenceWindow;
        private readonly System.Threading.CancellationTokenSource mixerLifetime = new System.Threading.CancellationTokenSource();
        internal Action PauseForMixer { get; set; }
        private ExportPreset sessionPreset;
        internal bool IsExporting { get { return exporting; } }
        internal ExportPreset SessionPreset() { return ReadCurrentPreset(); }
        internal Func<string, Task> QueueRecording { get; set; }
        private bool applyingEncoder;
        private bool probing = true;
        private bool quickAfterProbe;
        private bool cpuReady = true; // Software is the default until detection reports otherwise.
        private H264EncoderOption[] detected = new H264EncoderOption[0];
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
            Loaded += ClipsManager_Loaded;
            Closing += (sender, args) => { if (exporting) args.Cancel = true; };
            dataGridClips.Unloaded += DataGridClips_Unloaded;
            dataGridClips.ItemsSource = videoClips;
            audioMixerButton.Click += async (sender, args) => await ShowAudioMixerAsync();
            dataGridClips.SelectionChanged += (sender, args) => RefreshAudioMixerButton();
            Closed += (sender, args) => { mixerLifetime.Cancel(); mixerLifetime.Dispose(); };
            RefreshAudioMixerButton();
            dataGridClips.AllowDrop = true;
            dataGridClips.AddHandler(System.Windows.DragDrop.PreviewDragOverEvent, new System.Windows.DragEventHandler(RecordingDragOver), true);
            dataGridClips.AddHandler(System.Windows.DragDrop.PreviewDropEvent, new System.Windows.DragEventHandler(RecordingDrop), true);
            buttonEncode.Click += ButtonEncode_Click;
            sequencePreviewButton.Click += (sender, args) => ShowSequence();
            videoClips.CollectionChanged += SequenceQueueChanged;
            Closed += (sender, args) => videoClips.CollectionChanged -= SequenceQueueChanged;
            SequenceQueueChanged(null, null);
            dataGridContextDelete.Click += DataGridContextDelete_Click;
            buttonClearClips.Click += ButtonClearClips_Click;
            GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(dataGridClips, new QueueDropHandler(this));
            if (editHistory == null)
                historyBar.Visibility = Visibility.Collapsed;
            else
            {
                undoQueueButton.Click += (sender, args) => ReplayHistory(true);
                redoQueueButton.Click += (sender, args) => ReplayHistory(false);
                moveClipUpButton.Click += (sender, args) => MoveSelectedClip(-1);
                moveClipDownButton.Click += (sender, args) => MoveSelectedClip(1);
                dataGridClips.SelectionChanged += (sender, args) => RefreshQueueActions();
                PreviewKeyDown += QueuePreviewKeyDown;
                editHistory.Changed += RefreshQueueActions;
                Closed += (sender, args) => editHistory.Changed -= RefreshQueueActions;
                RefreshQueueActions();
            }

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
            outputNamingButton.Click += (sender, args) => ShowOutputNaming();
            RefreshNamingButton();
            foreach (var box in new[] { comboBoxResolution, comboBoxFPS, comboBoxBitrate, comboBoxFileSizeMax })
                box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((sender, args) =>
                    Dispatcher.BeginInvoke(new Action(RefreshEffectiveSettings))));
            codecPicker.SelectionChanged += (sender, args) => RefreshEffectiveSettings();
            checkBoxFastExport.Checked += (sender, args) => RefreshEffectiveSettings();
            checkBoxFastExport.Unchecked += (sender, args) => RefreshEffectiveSettings();
            h264EncoderPicker.SelectionChanged += (sender, args) =>
            {
                if (applyingEncoder) return;
                var selected = h264EncoderPicker.SelectedItem as H264EncoderOption;
                if (selected == null) return;
                presets.PreferredH264Encoder = selected.Id;
                Persist("");
                RefreshEffectiveSettings();
            };
            retryH264OnCpu.Checked += (sender, args) => SaveRetryPreference();
            retryH264OnCpu.Unchecked += (sender, args) => SaveRetryPreference();

            CommandBindings.Add(new CommandBinding(QuickExportCommand,
                (sender, args) => RequestQuickExport(),
                (sender, args) =>
                { args.CanExecute = !exporting && !loadingMixer && !HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject); args.Handled = true; }));
            InputBindings.Add(new KeyBinding(QuickExportCommand, Key.Enter, ModifierKeys.Control));
            quickExportButton.Command = QuickExportCommand;
        }

        private void ApplyPreset()
        {
            applyingPreset = true;
            var preset = sessionPreset ?? presets.Items.Single(item => item.Name == presets.Active);
            comboBoxResolution.Text = preset.Width + "x" + preset.Height;
            comboBoxFPS.Text = preset.Fps.ToString(CultureInfo.InvariantCulture);
            comboBoxBitrate.Text = preset.Bitrate.ToString(CultureInfo.InvariantCulture);
            comboBoxFileSizeMax.Text = preset.LimitMiB.ToString(CultureInfo.InvariantCulture);
            codecPicker.SelectedIndex = preset.Codec == "HEVC" ? 1 : 0;
            checkBoxFastExport.IsChecked = preset.Fast;
            applyingPreset = false;
            RefreshEffectiveSettings();
        }

        private ExportPreset ReadCurrentPreset()
        {
            var resolution = comboBoxResolution.Text.Split(new[] { 'x', 'X', '×' });
            int width, height, fps, bitrate, limit;
            if (resolution.Length != 2 || !int.TryParse(resolution[0], out width) ||
                !int.TryParse(resolution[1], out height) || !int.TryParse(comboBoxFPS.Text, out fps) ||
                !int.TryParse(comboBoxBitrate.Text, out bitrate) || !int.TryParse(comboBoxFileSizeMax.Text, out limit))
                throw new InvalidDataException("Enter a resolution such as 1280x720 and whole numbers for FPS, bitrate, and size.");
            var preset = new ExportPreset { Name = presets.Active, Width = width, Height = height, Fps = fps,
                Bitrate = bitrate, LimitMiB = limit, Codec = codecPicker.SelectedIndex == 1 ? "HEVC" : "H.264",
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
                Persist("Saved " + preset.Name + ".");
            }
            catch (InvalidDataException ex) { presetStatus.Text = ex.Message; }
        }

        private void Persist(string success)
        {
            try { presets.Save(presetPath); presetStatus.Text = success; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { presetStatus.Text = "Couldn't save presets: " + ex.Message; }
        }

        private void SequenceQueueChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
        {
            sequencePreviewButton.IsEnabled = !exporting && videoClips.Count != 0;
        }

        private void ShowSequence()
        {
            if (exporting || !CommitClipEdit()) return;
            if (sequenceWindow != null) { sequenceWindow.Activate(); return; }
            PauseForMixer?.Invoke();
            sequenceWindow = new SequencePreviewWindow(videoClips) { Owner = this };
            sequenceWindow.Closed += (sender, args) => sequenceWindow = null;
            sequenceWindow.Show();
        }

        private void RefreshAudioMixerButton()
        {
            audioMixerButton.IsEnabled = !exporting && !loadingMixer && dataGridClips.SelectedItem is VideoClip;
        }

        private async Task ShowAudioMixerAsync()
        {
            if (exporting || loadingMixer || !CommitClipEdit()) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (clip == null) return;
            var snapshot = clip.CopyForEditingOrExport();
            var token = mixerLifetime.Token;
            loadingMixer = true;
            RefreshAudioMixerButton();
            CommandManager.InvalidateRequerySuggested();
            try
            {
                presetStatus.Text = "Reading audio tracks…";
                var streams = await Task.Run(() => AudioMixer.Probe(snapshot.filePath, token), token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                    PauseForMixer?.Invoke();
                    presetStatus.Text = "";
                    var mixer = new AudioMixerWindow(snapshot, streams) { Owner = this };
                    if (mixer.ShowDialog() != true || !videoClips.Contains(clip) || clip.filePath != snapshot.filePath) return;
                    clip.CustomAudio = mixer.Result;
                    presetStatus.Text = clip.CustomAudio == null ? "Legacy audio settings restored." : "Audio mix applied to the selected clip.";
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

        private void ShowOutputNaming()
        {
            if (exporting || !CommitClipEdit()) return;
            var dialog = new ExportNamingWindow(presets.Naming, videoClips, ExportPlan.OutputFolder) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            presets.Naming = dialog.Options;
            Persist("Output naming saved.");
            RefreshNamingButton();
        }

        private void RefreshNamingButton()
        {
            outputNamingButton.Content = presets.Naming?.Enabled == true ? "Names: template…" : "Output names…";
        }

        private void RefreshEffectiveSettings()
        {
            if (applyingPreset) return;
            try
            {
                var preset = ReadCurrentPreset();
                bool h264 = preset.Codec == "H.264";
                h264EncoderPicker.IsEnabled = h264 && !probing;
                retryH264OnCpu.IsEnabled = h264 && cpuReady;
                var active = h264EncoderPicker.SelectedItem as H264EncoderOption;
                string label = !h264 ? "Software (libx265)" : active == null ? null : active.Label;
                if (h264 && active != null && !active.Ready && active.Id != H264EncoderProbe.Cpu && cpuReady &&
                    retryH264OnCpu.IsChecked == true)
                    label = H264EncoderProbe.Label(H264EncoderProbe.Cpu) + " (saved hardware unavailable)";
                effectiveSettings.Text = presets.Active + "  |  " + preset.Describe(label);
            }
            catch (InvalidDataException ex) { effectiveSettings.Text = ex.Message; }
        }

        private void SaveRetryPreference()
        {
            if (applyingEncoder) return;
            presets.RetryH264OnCpu = retryH264OnCpu.IsChecked == true;
            Persist("");
            RefreshEffectiveSettings();
        }

        private string ResolveH264(ExportPreset preset, out string notice)
        {
            notice = null;
            if (preset.Codec != "H.264") return null;
            var chosen = h264EncoderPicker.SelectedItem as H264EncoderOption;
            if (probing && presets.PreferredH264Encoder != null && presets.PreferredH264Encoder != H264EncoderProbe.Cpu)
                throw new InvalidOperationException("JVT is still checking the saved hardware encoder. Try again when the check finishes.");
            if (chosen == null) throw new InvalidOperationException("Choose a working H.264 encoder.");
            if (chosen.Ready) return chosen.Id == H264EncoderProbe.Cpu ? null : chosen.Id;
            if (chosen.Id != H264EncoderProbe.Cpu && cpuReady && retryH264OnCpu.IsChecked == true)
            {
                notice = "CPU fallback (" + H264EncoderProbe.Label(chosen.Id) + " unavailable)";
                return null;
            }
            throw new InvalidOperationException(chosen.Label + " cannot be used. Choose a working encoder or enable CPU fallback, if available. " + chosen.Detail);
        }

        private void RecordingDragOver(object sender, System.Windows.DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            e.Effects = QueueRecording != null && !exporting && paths != null && paths.Any(RecentRecordings.Supported)
                ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
            e.Handled = true;
        }

        private async void RecordingDrop(object sender, System.Windows.DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            e.Handled = true;
            if (QueueRecording == null || exporting) return;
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
            if (HighlightSelection.IsTextOrPicker(Keyboard.FocusedElement as DependencyObject) ||
                HighlightSelection.IsTextOrPicker(e.OriginalSource as DependencyObject)) return;
            var undo = ClipEditHistory.IsUndo(e.Key, Keyboard.Modifiers);
            if (!undo && !ClipEditHistory.IsRedo(e.Key, Keyboard.Modifiers)) return;
            if (!e.IsRepeat) ReplayHistory(undo);
            e.Handled = true;
        }

        private void ReplayHistory(bool undo)
        {
            if (exporting || !CommitClipEdit()) return;
            if (undo) editHistory.Undo();
            else editHistory.Redo();
        }

        private void RefreshQueueActions()
        {
            if (editHistory == null) return;
            MainWindow.UpdateHistoryButton(undoQueueButton, "Undo", exporting ? null : editHistory.UndoName, "Ctrl+Z");
            MainWindow.UpdateHistoryButton(redoQueueButton, "Redo", exporting ? null : editHistory.RedoName, "Ctrl+Y / Ctrl+Shift+Z");
            queueHistoryStatus.Text = editHistory.UndoName == null
                ? (editHistory.RedoName == null ? "No edits yet" : "Next redo: " + editHistory.RedoName)
                : "Last edit: " + editHistory.UndoName;
            var index = videoClips.IndexOf(dataGridClips.SelectedItem as VideoClip);
            moveClipUpButton.IsEnabled = !exporting && index > 0;
            moveClipDownButton.IsEnabled = !exporting && index >= 0 && index < videoClips.Count - 1;
        }

        private void MoveSelectedClip(int offset)
        {
            var clip = dataGridClips.SelectedItem as VideoClip;
            MoveClip(clip, videoClips.IndexOf(clip) + offset);
        }

        private void MoveClip(VideoClip clip, int destination)
        {
            var source = videoClips.IndexOf(clip);
            if (exporting || source < 0 || destination < 0 || destination >= videoClips.Count ||
                source == destination || !CommitClipEdit()) return;
            videoClips.Move(source, destination);
            dataGridClips.SelectedItem = clip;
            dataGridClips.ScrollIntoView(clip);
            RefreshQueueActions();
        }

        private sealed class QueueDropHandler : DefaultDropHandler
        {
            private readonly ClipsManager owner;
            internal QueueDropHandler(ClipsManager owner) { this.owner = owner; }

            public override void DragOver(IDropInfo drop)
            {
                if (!owner.exporting && drop.Data is VideoClip clip && owner.videoClips.Contains(clip))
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
            if (exporting || dataGridClips.SelectedItem == null || !CommitClipEdit()) return;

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
            if (exporting || !CommitClipEdit()) return;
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
            StartExport(true);
        }

        private async void StartExport(bool quick)
        {
            if (exporting || loadingMixer) return;
            if (!CommitClipEdit()) return;
            try
            {
                var results = await ExportCurrentAsync(quick).ConfigureAwait(false);
                if (results.Count > 0)
                    await Dispatcher.InvokeAsync(new Action(() =>
                        new ExportResultsWindow(results) { Owner = this }.ShowDialog())).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // In Quick mode a collision is an inline stop, never a hidden overwrite or confirmation.
                await Dispatcher.InvokeAsync(() =>
                {
                    presetStatus.Text = ex.Message;
                    if (!quick)
                        System.Windows.MessageBox.Show(this, ex.Message, "Encoding failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }).Task.ConfigureAwait(false);
            }
        }

        internal async Task<List<ExportResult>> ExportCurrentAsync(bool quick)
        {
            sequenceWindow?.Close();
            var preset = ReadCurrentPreset();
            var exportClips = new ObservableCollection<VideoClip>(videoClips.Select(clip => clip.CopyForEditingOrExport()));
            var enabled = exportClips.Where(clip => clip.Encode || clip.Merge).ToList();
            if (enabled.Count == 0) throw new InvalidDataException("Add a clip and select it for export or merge.");
            var missing = enabled.FirstOrDefault(clip => !File.Exists(clip.filePath));
            if (missing != null)
                throw new InvalidDataException("Source is missing: " + missing.filePath + ". Relink it in the main window.");
            var plan = ExportPlan.Create(exportClips, presets.Naming, ExportPlan.OutputFolder, DateTime.Now);
            var existing = presets.Naming?.Enabled == true ? new List<string>() : plan.Paths.Where(File.Exists).ToList();
            if (existing.Count > 0 && quick)
                throw new IOException("Quick export stopped: " + Path.GetFileName(existing[0]) +
                    " already exists. Rename the clip or use Export… to approve replacement.");
            bool replace = false;
            if (existing.Count > 0)
            {
                replace = System.Windows.MessageBox.Show(this, "Replace " + existing.Count +
                    " existing output file(s)?", "Confirm replacement",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
                if (!replace) throw new OperationCanceledException();
            }

            string notice;
            string hardwareCodec = ResolveH264(preset, out notice);
            bool hardware = hardwareCodec != null;
            encoder = new FFmpegEncoder(exportClips)
            {
                SoftwareCodec = preset.Codec == "HEVC" ? "libx265" : "libx264",
                HardwareCodec = hardwareCodec,
                RetryOnCpu = cpuReady && retryH264OnCpu.IsChecked == true,
                EncoderNotice = notice,
                ApprovedOverwrites = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase),
                OutputPlan = plan
            };
            encoder.OnEncodingProgress += Encoder_OnEncodingProgress;
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
            exporting = true;
            SequenceQueueChanged(null, null);
            RefreshAudioMixerButton();
            RefreshQueueActions();
            CommandManager.InvalidateRequerySuggested();
            buttonEncode.IsEnabled = dataGridClips.IsEnabled = buttonClearClips.IsEnabled = outputNamingButton.IsEnabled = false;
            presetStatus.Text = "Exporting with " + preset.Name + "…";
            try
            {
                OnEncodingBegin(this, EventArgs.Empty);
                var results = await Task.Run(() => encoder.Encode(preset.Width, preset.Height, preset.Bitrate,
                    preset.Fps, hardware, preset.LimitMiB * 1048576L, preset.Fast)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(new Action(() =>
                    presetStatus.Text = results.Count + " output(s) saved.")).Task.ConfigureAwait(false);
                return results;
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    exporting = false;
                    SequenceQueueChanged(null, null);
                    RefreshAudioMixerButton();
                    RefreshQueueActions();
                    CommandManager.InvalidateRequerySuggested();
                    encoder.OnEncodingProgress -= Encoder_OnEncodingProgress;
                    Title = "Clip Manager";
                    buttonEncode.IsEnabled = dataGridClips.IsEnabled = buttonClearClips.IsEnabled = outputNamingButton.IsEnabled = true;
                    encodingProgressBar.Value = 0.0;
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                }).Task.ConfigureAwait(false);
            }
        }

        private void Encoder_OnEncodingProgress(object sender, EncoderProgressEventArgs e)
        {
            Console.WriteLine("Event: Encoding progress: Current encode: {0}%. Clips encoded: {1}/{2}", e.CurrentClipProcess, e.ClipsEncoded, e.ClipsTotal);
            this.Dispatcher.Invoke(() =>
            {
                this.Title = string.Format("ClipsManager - Clips encoded: {1}/{2}", e.CurrentClipProcess, e.ClipsEncoded, e.ClipsTotal);
                this.encodingProgressBar.Value = (double)e.ClipsEncoded / (double)e.ClipsTotal;
                this.TaskbarItemInfo.ProgressValue = (double)e.ClipsEncoded / (double)e.ClipsTotal;
            });
        }

        private async void ClipsManager_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= ClipsManager_Loaded;
            RefreshDatagrid();
            string problem = null;
            try
            {
                detected = await H264EncoderProbe.DetectAsync(FFmpegRuntime.GetEncoderPath()).ConfigureAwait(false);
            }
            catch (Exception ex) { problem = ex.Message; }
            await Dispatcher.InvokeAsync(() => ApplyDetectedEncoders(problem)).Task.ConfigureAwait(false);
        }

        private void ApplyDetectedEncoders(string problem)
        {
            probing = false;
            var cpu = detected.FirstOrDefault(x => x.Id == H264EncoderProbe.Cpu) ??
                new H264EncoderOption(H264EncoderProbe.Cpu, H264EncoderProbe.Label(H264EncoderProbe.Cpu), false, problem);
            cpuReady = cpu.Ready;
            var available = new List<H264EncoderOption> { cpu };
            available.AddRange(detected.Where(option => option.Id != H264EncoderProbe.Cpu && option.Ready));
            var selected = available.FirstOrDefault(option => option.Id == presets.PreferredH264Encoder);
            if (selected == null && presets.PreferredH264Encoder != null && presets.PreferredH264Encoder != H264EncoderProbe.Cpu)
            {
                var old = detected.FirstOrDefault(option => option.Id == presets.PreferredH264Encoder);
                selected = new H264EncoderOption(presets.PreferredH264Encoder,
                    H264EncoderProbe.Label(presets.PreferredH264Encoder) + " (unavailable)", false, old == null ? problem : old.Detail);
                available.Add(selected);
            }
            applyingEncoder = true;
            h264EncoderPicker.ItemsSource = available;
            h264EncoderPicker.SelectedItem = selected ?? cpu;
            applyingEncoder = false;
            string[] vendors = detected.Where(option => option.Id != H264EncoderProbe.Cpu)
                .Select(option => option.Label + ": " + (option.Ready ? "ready" : "unavailable")).ToArray();
            hardwareStatus.Text = problem ?? ((cpuReady ? "" : "CPU unavailable · ") + string.Join(" · ", vendors));
            hardwareStatus.ToolTip = problem ?? string.Join(Environment.NewLine + Environment.NewLine,
                detected.Select(option => option.Label + ": " + option.Detail));
            RefreshEffectiveSettings();
            if (quickAfterProbe)
            {
                quickAfterProbe = false;
                if (IsLoaded && IsVisible) RequestQuickExport();
            }
        }
    }
}
