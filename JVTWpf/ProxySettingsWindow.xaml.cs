using System;
using System.Globalization;
using System.IO;
using System.Windows;

namespace JVTWpf
{
    internal sealed class ProxyChoice
    {
        internal readonly int Value;
        private readonly string label;
        internal ProxyChoice(int value, string label) { Value = value; this.label = label; }
        public override string ToString() { return label; }
    }

    public partial class ProxySettingsWindow : Window
    {
        private readonly MainWindow main;
        private readonly ProxyChoice[] qualities =
        {
            new ProxyChoice(20, UiText.Get("Higher quality")), new ProxyChoice(24, UiText.Get("Balanced")),
            new ProxyChoice(28, UiText.Get("Smaller files"))
        };

        internal ProxySettingsWindow(MainWindow main)
        {
            InitializeComponent();
            this.main = main;
            Owner = main;
            proxyHeight.ItemsSource = new[] { "360p", "540p", "720p" };
            proxyQuality.ItemsSource = qualities;
            var options = main.PlaybackProxyOptions;
            proxyHeight.SelectedItem = options.Height + "p";
            proxyQuality.SelectedItem = Array.Find(qualities, q => q.Value == options.Crf);
            proxyBudget.Text = options.GiB.ToString(CultureInfo.InvariantCulture);
            proxyFolder.Text = options.Root;
            proxyBrowse.Click += (s, e) =>
            {
                using (var picker = new System.Windows.Forms.FolderBrowserDialog())
                {
                    picker.Description = UiText.Get("Cache folder");
                    if (Directory.Exists(proxyFolder.Text)) picker.SelectedPath = proxyFolder.Text;
                    if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK) proxyFolder.Text = picker.SelectedPath;
                }
            };
            proxyGenerate.Click += (s, e) => { if (Apply()) main.GenerateCurrentProxy(); };
            proxyCancel.Click += (s, e) => main.CancelCurrentProxy();
            proxySwitch.Click += (s, e) => main.ToggleCurrentProxy();
            proxySave.Click += (s, e) => Apply();
            proxyClear.Click += (s, e) =>
            {
                if (MessageBox.Show(this, UiText.Get("Remove unused JVT proxies from this cache? Recordings are not deleted."),
                    Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    main.ClearCurrentProxyCache();
            };
            main.ProxyStateChanged += Refresh;
            Closed += (s, e) => main.ProxyStateChanged -= Refresh;
            Refresh();
        }

        private bool Apply()
        {
            try
            {
                int budget;
                if (!int.TryParse(proxyBudget.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out budget))
                    throw new InvalidDataException("Use a local cache folder and a budget of 1–64 GiB.");
                var resolution = (string)proxyHeight.SelectedItem;
                int height = int.Parse(resolution.TrimEnd('p'), CultureInfo.InvariantCulture);
                var options = new ProxyOptions(proxyFolder.Text, height, ((ProxyChoice)proxyQuality.SelectedItem).Value, budget);
                main.ApplyProxyOptions(options);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                proxyState.Text = UiText.Get(ex.Message);
                return false;
            }
        }

        private void Refresh()
        {
            proxySourceName.Text = main.ProxySourceLabel;
            proxyState.Text = main.ProxyStateText;
            proxyProgress.Visibility = main.ProxyGenerating ? Visibility.Visible : Visibility.Collapsed;
            bool available = main.CanChangeProxy;
            proxyGenerate.IsEnabled = available;
            proxySwitch.IsEnabled = available && main.ProxyAvailable;
            proxySwitch.Content = UiText.Get(main.ProxyActive ? "Use original" : "Use proxy");
            proxyCancel.IsEnabled = main.ProxyGenerating;
            proxySave.IsEnabled = proxyClear.IsEnabled = !main.ProxyBusy;
        }
    }
}
