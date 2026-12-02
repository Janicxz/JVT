using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Diagnostics;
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
        public ClipsManager(ObservableCollection<VideoClip> videoClipsList)
        {
            InitializeComponent();
            DataContext = videoClips;
            videoClips = videoClipsList;
            this.Loaded += ClipsManager_Loaded;
            dataGridClips.Unloaded += DataGridClips_Unloaded;
            // this.Closing += ClipsManager_Closing;
            //dataGridClips.DataContext = videoClips;
            dataGridClips.ItemsSource = videoClips;
            buttonEncode.Click += ButtonEncode_Click;
            dataGridContextDelete.Click += DataGridContextDelete_Click;
            buttonClearClips.Click += ButtonClearClips_Click;
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo();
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

        private async void ButtonEncode_Click(object sender, RoutedEventArgs e)
        {
            //Console.WriteLine("Clips " + videoClips);
            if(OnEncodingBegin != null)
            {
                OnEncodingBegin(this, EventArgs.Empty);
            }
            int resW, resH, bitrate, framerate, maxFileSize;
            try
            {
                resW = int.Parse(comboBoxResolution.Text.Split('x')[0]);
                resH = int.Parse(comboBoxResolution.Text.Split('x')[1]);
                bitrate = int.Parse(comboBoxBitrate.Text);
                framerate = int.Parse(comboBoxFPS.Text);
                maxFileSize = int.Parse(comboBoxFileSizeMax.Text);
            }
            catch (Exception ex)
            {
                Console.WriteLine("buttonEncode: " + ex.Message);
                System.Windows.Forms.MessageBox.Show("Invalid encoder settings detected, canceling encoding.");
                return;
            }
            if (resW <= 0 || resH <= 0 || bitrate <= 0 || framerate <= 0 || maxFileSize < 0)
            {
                System.Windows.MessageBox.Show(this, "Use positive export settings and a size limit of zero or more.",
                    "Invalid export settings", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!videoClips.Any(clip => clip.Encode || clip.Merge))
            {
                System.Windows.MessageBox.Show(this, "Select a clip to encode or merge.");
                return;
            }
            encoder = new FFmpegEncoder(videoClips);
            encoder.OnEncodingProgress += Encoder_OnEncodingProgress;
            bool preferFast = checkBoxFastExport.IsChecked == true;
            bool hwEncoding = checkBoxHardwareAccel.IsChecked == true;
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
            Opacity = 0.4;
            buttonEncode.IsEnabled = false;
            List<ExportResult> results = null;
            try
            {
                long maxBytes = maxFileSize * 1048576L;
                results = await Task.Run(() => encoder.Encode(resW, resH, bitrate, framerate, hwEncoding, maxBytes, preferFast));
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, "Encoding failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                encoder.OnEncodingProgress -= Encoder_OnEncodingProgress;
                Title = "ClipsManager";
                Opacity = 1.0;
                buttonEncode.IsEnabled = true;
                encodingProgressBar.Value = 0.0;
                TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
            }
            if (results != null && results.Count > 0)
                new ExportResultsWindow(results) { Owner = this }.ShowDialog();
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
                checkBoxHardwareAccel.Content = string.Format("Use hardware encoding ({0})", gfxCardName);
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
