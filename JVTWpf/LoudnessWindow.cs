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
        private readonly bool reel;
        private readonly TextBox target;
        private readonly TextBox ceiling;
        private readonly TextBlock status;
        private readonly DataGrid results;
        private readonly Button analyze, apply, clear;
        private CancellationTokenSource request;
        private bool closed;
        internal Dictionary<VideoClip, ClipLoudness> Changes { get; private set; }

        internal LoudnessWindow(IEnumerable<VideoClip> clips) : this(clips, false) { }

        internal LoudnessWindow(IEnumerable<VideoClip> clips, bool reel)
        {
            this.clips = clips.ToArray();
            this.reel = reel;
            Title = UiText.Get(reel ? "Normalize reel audio" : "Analyze loudness");
            Width = reel ? 990 : 860;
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
            intro.Children.Add(new TextBlock { Text = UiText.Format(reel ? "Analyze {0} clip(s) marked Merge. Review the proposed gain before applying it."
                : "Measure the audio that will be exported from {0} selected clip(s).", this.clips.Length),
                Margin = new Thickness(0, 5, 0, 5), TextWrapping = TextWrapping.Wrap });
            if (reel) intro.Children.Add(new TextBlock
            {
                Text = UiText.Get("Gain is saved per clip and also applies if you export that clip separately."),
                Margin = new Thickness(0, 0, 0, 5), TextWrapping = TextWrapping.Wrap
            });
            var fields = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            var saved = this.clips[0].Loudness;
            if (reel && !this.clips.All(clip => clip.Loudness?.Target == saved?.Target && clip.Loudness?.Ceiling == saved?.Ceiling))
                saved = null;
            target = Numeric(fields, "loudnessTarget", "Target (LUFS)", saved?.Target ?? -16);
            ceiling = Numeric(fields, "loudnessCeiling", "Ceiling (dBTP)", saved?.Ceiling ?? -1);
            analyze = MakeButton(fields, "runLoudness", "Analyze", () => { RunAnalysis(); });
            intro.Children.Add(fields);
            main.Children.Add(intro);
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            status = new TextBlock { Text = UiText.Get("The gain is limited by the true peak, with 1.5 dB of AAC headroom. It may fall short of the target."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
            footer.Children.Add(status);
            var buttons = new WrapPanel();
            apply = MakeButton(buttons, "applyLoudness", "Apply gain", Apply);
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
            if (reel) Column("Est. after gain (LUFS)", "Estimated");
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
            if (reel && property == "Status")
            {
                var wrapping = new Style(typeof(TextBlock));
                wrapping.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
                wrapping.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 2, 4, 2)));
                column.ElementStyle = wrapping;
            }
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

        private void Apply()
        {
            if (Changes == null) return;
            if (reel)
            {
                try
                {
                    if (Changes.Any(entry => !entry.Key.Merge || ClipLoudness.Key(entry.Key) != entry.Value.SourceKey))
                        throw new InvalidDataException();
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    Invalidate();
                    status.Text = UiText.Get("The reel or its audio changed. Analyze again before applying gain.");
                    return;
                }
            }
            DialogResult = true;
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
            IProgress<int> progress = reel ? new Progress<int>(index =>
            {
                if (!closed && request == owner && results.ItemsSource == null && !owner.IsCancellationRequested)
                    status.Text = UiText.Format("Analyzing reel clip {0} of {1}…", index, clips.Length);
            }) : null;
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
                        progress?.Report(i + 1);
                        try
                        {
                            var setting = reel ? ClipLoudness.AnalyzeForReel(snapshots[i], lufs, peak, rows, owner.Token)
                                : ClipLoudness.Analyze(snapshots[i], lufs, peak, rows, owner.Token);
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
