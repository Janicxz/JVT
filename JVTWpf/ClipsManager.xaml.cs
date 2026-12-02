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
using System.Management;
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


namespace JVTWpf
{
    /// <summary>
    /// Interaction logic for ClipsManager.xaml
    /// </summary>
    public partial class ClipsManager : Window
    {
        ObservableCollection<VideoClip> videoClips;
        FFmpegEncoder encoder;
        public event EventHandler OnEncodingBegin = delegate { };
        private readonly string presetPath;
        private readonly ExportPresets presets;
        private bool applyingPreset;
        private bool exporting;
        internal static readonly RoutedUICommand QuickExportCommand = new RoutedUICommand("Quick export", "QuickExport", typeof(ClipsManager));

        public ClipsManager(ObservableCollection<VideoClip> videoClipsList) : this(videoClipsList, ExportPresets.DefaultPath)
        {
        }

        internal ClipsManager(ObservableCollection<VideoClip> videoClipsList, string presetPath)
        {
            InitializeComponent();
            videoClips = videoClipsList;
            this.presetPath = presetPath;
            string warning;
            presets = ExportPresets.Load(presetPath, out warning);
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo();
            Loaded += ClipsManager_Loaded;
            Closing += (sender, args) => { if (exporting) args.Cancel = true; };
            dataGridClips.Unloaded += DataGridClips_Unloaded;
            dataGridClips.ItemsSource = videoClips;
            buttonEncode.Click += ButtonEncode_Click;
            dataGridContextDelete.Click += DataGridContextDelete_Click;
            buttonClearClips.Click += ButtonClearClips_Click;

            presetPicker.ItemsSource = presets.Items.Select(item => item.Name).ToList();
            presetPicker.SelectedItem = presets.Active;
            ApplyPreset();
            presetStatus.Text = warning;
            presetPicker.SelectionChanged += (sender, args) =>
            {
                if (presetPicker.SelectedItem == null) return;
                presets.Active = (string)presetPicker.SelectedItem;
                ApplyPreset();
                Persist("");
            };
            savePresetButton.Click += (sender, args) => SaveCurrentPreset();
            foreach (var box in new[] { comboBoxResolution, comboBoxFPS, comboBoxBitrate, comboBoxFileSizeMax })
                box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((sender, args) =>
                    Dispatcher.BeginInvoke(new Action(RefreshEffectiveSettings))));
            codecPicker.SelectionChanged += (sender, args) => RefreshEffectiveSettings();
            checkBoxFastExport.Checked += (sender, args) => RefreshEffectiveSettings();
            checkBoxFastExport.Unchecked += (sender, args) => RefreshEffectiveSettings();
            checkBoxHardwareAccel.Checked += (sender, args) => RefreshEffectiveSettings();
            checkBoxHardwareAccel.Unchecked += (sender, args) => RefreshEffectiveSettings();

            CommandBindings.Add(new CommandBinding(QuickExportCommand,
                (sender, args) => RequestQuickExport(),
                (sender, args) => { args.CanExecute = !exporting; args.Handled = true; }));
            InputBindings.Add(new KeyBinding(QuickExportCommand, Key.Enter, ModifierKeys.Control));
            quickExportButton.Command = QuickExportCommand;
        }

        private void ApplyPreset()
        {
            applyingPreset = true;
            var preset = presets.Items.Single(item => item.Name == presets.Active);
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

        private void RefreshEffectiveSettings()
        {
            if (applyingPreset) return;
            try
            {
                var preset = ReadCurrentPreset();
                effectiveSettings.Text = presets.Active + "  |  " + preset.Describe(UsesHardware(preset));
            }
            catch (InvalidDataException ex) { effectiveSettings.Text = ex.Message; }
        }

        private bool UsesHardware(ExportPreset preset)
        {
            return checkBoxHardwareAccel.IsEnabled && checkBoxHardwareAccel.IsChecked == true && preset.Codec == "H.264";
        }

        private void DataGridContextDelete_Click(object sender, RoutedEventArgs e)
        {
            if (dataGridClips.SelectedItem == null) return;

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
            videoClips.Clear();
            RefreshDatagrid();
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

        internal void RequestQuickExport()
        {
            StartExport(true);
        }

        private async void StartExport(bool quick)
        {
            if (exporting) return;
            dataGridClips.CommitEdit(DataGridEditingUnit.Cell, true);
            dataGridClips.CommitEdit(DataGridEditingUnit.Row, true);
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
            var preset = ReadCurrentPreset();
            var destinations = ExportDestinations(videoClips);
            var existing = destinations.Where(File.Exists).ToList();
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

            bool hardware = UsesHardware(preset);
            encoder = new FFmpegEncoder(new ObservableCollection<VideoClip>(videoClips))
            {
                SoftwareCodec = preset.Codec == "HEVC" ? "libx265" : "libx264",
                AllowOverwrite = replace, ExplicitOverwrite = replace,
                ApprovedOverwrites = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase)
            };
            encoder.OnEncodingProgress += Encoder_OnEncodingProgress;
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
            exporting = true;
            CommandManager.InvalidateRequerySuggested();
            buttonEncode.IsEnabled = dataGridClips.IsEnabled = buttonClearClips.IsEnabled = false;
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
                    CommandManager.InvalidateRequerySuggested();
                    encoder.OnEncodingProgress -= Encoder_OnEncodingProgress;
                    Title = "Clip Manager";
                    buttonEncode.IsEnabled = dataGridClips.IsEnabled = buttonClearClips.IsEnabled = true;
                    encodingProgressBar.Value = 0.0;
                    TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                }).Task.ConfigureAwait(false);
            }
        }

        private static List<string> ExportDestinations(IEnumerable<VideoClip> clips)
        {
            var queued = clips.Where(clip => clip.Encode || clip.Merge).ToList();
            if (queued.Count == 0) throw new InvalidDataException("Add a clip and select it for export or merge.");
            string folder = Path.Combine(Environment.CurrentDirectory, "videos");
            foreach (var clip in queued)
                if (string.IsNullOrWhiteSpace(clip.OutputName) || clip.OutputName != Path.GetFileName(clip.OutputName) ||
                    clip.OutputName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !clip.OutputName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Use a simple MP4 filename for every queued clip.");
            var names = queued.Where(clip => clip.Encode).Select(clip => clip.OutputName).ToList();
            var merged = queued.FirstOrDefault(clip => clip.Merge);
            if (merged != null) names.Add(merged.OutputName + "_merged.mp4");
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
                throw new InvalidDataException("Two outputs have the same filename. Rename one before exporting.");
            return names.Select(name => Path.Combine(folder, name)).ToList();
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

        private string GetGraphicsCardName()
        {
            ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT * FROM Win32_DisplayConfiguration");
            string graphicsCard = "";
            foreach(ManagementObject obj in searcher.Get())
            {
                foreach(PropertyData property in obj.Properties)
                {
                    if(property.Name == "Description")
                    {
                        graphicsCard = property.Value.ToString();
                    }
                }
            }
            Console.WriteLine("Found graphics card: " + graphicsCard);
            return graphicsCard;
        }

        private void ClipsManager_Loaded(object sender, RoutedEventArgs e)
        {
            string gfxCardName = GetGraphicsCardName();
            if (gfxCardName.ToLower().Contains("nvidia"))
            {
                checkBoxHardwareAccel.IsEnabled = true;
                checkBoxHardwareAccel.ToolTip = gfxCardName + " (H.264 only)";
            }

            RefreshDatagrid();
            /*foreach (VideoClip clip in videoClips)
            {
                Console.WriteLine("adding clip to datagrid");
                dataGridClips.Items.Add(clip);
            }*/
        }
    }
}
