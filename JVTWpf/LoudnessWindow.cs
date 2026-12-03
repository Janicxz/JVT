using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class LoudnessWindow : Window
    {
        private readonly VideoClip[] clips;
        private readonly TextBox target;
        private readonly TextBox ceiling;
        private readonly TextBlock status;
        private readonly DataGrid results;
        private readonly Button analyze, apply, clear;
        private CancellationTokenSource request;
        private bool closed;
        internal Dictionary<VideoClip, ClipLoudness> Changes { get; private set; }

        internal LoudnessWindow(IEnumerable<VideoClip> clips)
        {
            this.clips = clips.ToArray();
            Title = UiText.Get("Analyze loudness");
            Width = 860;
            MinWidth = 570;
            Height = 470;
            MinHeight = 370;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            NameScope.SetNameScope(this, new NameScope());
            var main = new DockPanel { Margin = new Thickness(18) };
            var intro = new StackPanel();
            DockPanel.SetDock(intro, Dock.Top);
            intro.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            intro.Children.Add(new TextBlock { Text = UiText.Format("Measure the audio that will be exported from {0} selected clip(s).", this.clips.Length),
                Margin = new Thickness(0, 5, 0, 5), TextWrapping = TextWrapping.Wrap });
            var fields = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            target = Numeric(fields, "loudnessTarget", "Target (LUFS)", this.clips[0].Loudness?.Target ?? -16);
            ceiling = Numeric(fields, "loudnessCeiling", "Ceiling (dBTP)", this.clips[0].Loudness?.Ceiling ?? -1);
            analyze = MakeButton(fields, "runLoudness", "Analyze", () => { RunAnalysis(); });
            intro.Children.Add(fields);
            main.Children.Add(intro);
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            status = new TextBlock { Text = UiText.Get("The gain is limited by the true peak, with 1.5 dB of AAC headroom. It may fall short of the target."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
            footer.Children.Add(status);
            var buttons = new WrapPanel();
            apply = MakeButton(buttons, "applyLoudness", "Apply gain", () => { DialogResult = true; });
            clear = MakeButton(buttons, "clearLoudness", "Clear gain", () =>
            {
                Changes = this.clips.Where(c => c.Loudness != null).ToDictionary(c => c, c => (ClipLoudness)null);
                DialogResult = true;
            });
            clear.IsEnabled = this.clips.Any(c => c.Loudness != null);
            MakeButton(buttons, "cancelLoudness", "Cancel", () =>
            {
                if (request != null) request.Cancel(); else Close();
            });
            apply.IsEnabled = false;
            footer.Children.Add(buttons);
            main.Children.Add(footer);
            results = new DataGrid { Name = "loudnessRows", IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false };
            RegisterName(results.Name, results);
            Column("Clip", "Name", true);
            Column("Track", "Track");
            Column("Integrated LUFS", "Integrated");
            Column("True peak (dBTP)", "TruePeak");
            Column("Gain (dB)", "Gain");
            Column("Status", "Status", true);
            main.Children.Add(results);
            Content = main;
            target.TextChanged += (sender, args) => Invalidate();
            ceiling.TextChanged += (sender, args) => Invalidate();
            Closed += (sender, args) => { closed = true; request?.Cancel(); };
        }

        private void Column(string title, string property, bool fill = false)
        {
            var column = new DataGridTextColumn { Header = UiText.Get(title), Binding = new System.Windows.Data.Binding(property) };
            if (fill) column.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            results.Columns.Add(column);
        }

        private TextBox Numeric(Panel panel, string name, string label, double value)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            row.Children.Add(new TextBlock { Text = UiText.Get(label) });
            var input = new TextBox { Name = name, Width = 105, Text = value.ToString(CultureInfo.GetCultureInfo(UiText.Language)) };
            System.Windows.Automation.AutomationProperties.SetName(input, UiText.Get(label));
            RegisterName(name, input);
            row.Children.Add(input);
            panel.Children.Add(row);
            return input;
        }

        private Button MakeButton(Panel panel, string name, string label, Action click)
        {
            var button = new Button { Name = name, Content = UiText.Get(label), Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 3), VerticalAlignment = VerticalAlignment.Bottom };
            RegisterName(name, button);
            button.Click += (sender, args) => click();
            panel.Children.Add(button);
            return button;
        }

        private void Invalidate()
        {
            Changes = null;
            apply.IsEnabled = false;
            results.ItemsSource = null;
        }

        private static double ReadNumber(TextBox box)
        {
            double value;
            return double.TryParse(box.Text, NumberStyles.Float, CultureInfo.GetCultureInfo(UiText.Language), out value) ||
                double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : double.NaN;
        }

        private async void RunAnalysis()
        {
            if (request != null) return;
            Invalidate();
            double lufs = ReadNumber(target), peak = ReadNumber(ceiling);
            try { ClipLoudness.ValidateTargets(lufs, peak); }
            catch (InvalidDataException ex) { status.Text = ex.Message; return; }
            var owner = new CancellationTokenSource();
            request = owner;
            status.Text = UiText.Get("Measuring selected audio…");
            analyze.IsEnabled = clear.IsEnabled = target.IsEnabled = ceiling.IsEnabled = false;
            try
            {
                // Capture UI-owned clip settings before starting the background work.
                var snapshots = clips.Select(clip => clip.CopyForEditingOrExport()).ToArray();
                var measured = await Task.Run(() =>
                {
                    var updates = new Dictionary<VideoClip, ClipLoudness>();
                    var rows = new List<ClipLoudness.Result>();
                    for (int i = 0; i < snapshots.Length; i++)
                    {
                        owner.Token.ThrowIfCancellationRequested();
                        try
                        {
                            var setting = ClipLoudness.Analyze(snapshots[i], lufs, peak, rows, owner.Token);
                            if (setting != null) updates.Add(clips[i], setting);
                        }
                        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception || ex is System.Runtime.Serialization.SerializationException)
                        { rows.Add(new ClipLoudness.Result { Name = snapshots[i].OutputName, Status = ex.Message }); }
                    }
                    return Tuple.Create(updates, rows);
                }, owner.Token).ConfigureAwait(false);
                owner.Token.ThrowIfCancellationRequested();
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closed) return;
                    Changes = measured.Item1;
                    results.ItemsSource = measured.Item2;
                    apply.IsEnabled = Changes.Count != 0;
                    status.Text = UiText.Get(Changes.Count != 0 ? "Review the measured values. Applying gain requires re-encoding on export."
                        : "No new adjustment is available. The saved gain was not changed.");
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Dispatcher.InvokeAsync(() => { if (!closed) status.Text = UiText.Get("Analysis canceled. No settings were changed."); }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        request = null;
                        if (closed) return;
                        analyze.IsEnabled = target.IsEnabled = ceiling.IsEnabled = true;
                        clear.IsEnabled = clips.Any(c => c.Loudness != null);
                    }).Task.ConfigureAwait(false);
                owner.Dispose();
            }
        }
    }
}
