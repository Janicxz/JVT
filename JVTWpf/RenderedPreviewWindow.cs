using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Unosquare.FFME.Common;

namespace JVTWpf
{
    internal sealed class RenderedPreviewWindow : Window
    {
        private readonly Func<double, double, bool, RenderedPreview> prepare;
        private readonly Func<bool, string> sourceName;
        private readonly Unosquare.FFME.MediaElement player = new Unosquare.FFME.MediaElement
        {
            LoadedBehavior = MediaPlaybackState.Pause, UnloadedBehavior = MediaPlaybackState.Manual
        };
        private readonly TextBox start = new TextBox { Text = "0", Width = 48 };
        private readonly TextBox length = new TextBox { Text = "6", Width = 48 };
        private readonly ComboBox mode = new ComboBox { Width = 146 };
        private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
        private readonly TextBlock selection = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        private readonly Button render, cancel, play;
        private readonly ProgressBar progress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1 };
        private readonly DispatcherTimer monitor;
        private CancellationTokenSource request;
        private string currentFolder;
        private string currentFingerprint;
        private bool closing;
        private bool stale;
        private Task renderTask = Task.CompletedTask;

        internal RenderedPreviewWindow(Func<double, double, bool, RenderedPreview> prepare, Func<bool, string> sourceName)
        {
            this.prepare = prepare;
            this.sourceName = sourceName;
            Width = 800; Height = 540; MinWidth = 550; MinHeight = 400;
            Title = UiText.Get("Rendered preview");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");

            var root = new DockPanel { Margin = new Thickness(14) };
            var title = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            title.Children.Add(new TextBlock { Text = Title, FontSize = 21, FontWeight = FontWeights.SemiBold });
            title.Children.Add(new TextBlock { Text = UiText.Get("Compare this short render with the source preview. Effects, framing and audio use the export pipeline."),
                TextWrapping = TextWrapping.Wrap });
            title.Children.Add(selection);
            DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);

            var controls = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var toolbar = new WrapPanel();
            mode.Items.Add(UiText.Get("Selected clip"));
            mode.Items.Add(UiText.Get("Cut to next clip"));
            mode.SelectedIndex = 0;
            toolbar.Children.Add(mode);
            toolbar.Children.Add(new TextBlock { Text = UiText.Get("Start (s)"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) });
            toolbar.Children.Add(start);
            toolbar.Children.Add(new TextBlock { Text = UiText.Get("Length / side (s)"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) });
            toolbar.Children.Add(length);
            toolbar.Children.Add(render = ButtonFor("Render preview", () => { if (renderTask.IsCompleted) renderTask = StartRender(); }));
            toolbar.Children.Add(cancel = ButtonFor("Cancel", () => request?.Cancel()));
            toolbar.Children.Add(play = ButtonFor("Play / pause", () =>
            {
                if (player.IsPlaying) player.Pause();
                else if (player.IsOpen) player.Play();
            }));
            cancel.IsEnabled = play.IsEnabled = false;
            controls.Children.Add(toolbar);
            controls.Children.Add(status);
            controls.Children.Add(progress);
            controls.Children.Add(new TextBlock { Text = UiText.Get("Temporary accurate encode. Fast stream copy and size caps are not previewed."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            DockPanel.SetDock(controls, Dock.Bottom); root.Children.Add(controls);

            var video = new Border { CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = player };
            video.SetResourceReference(Border.BackgroundProperty, "UiVideo");
            root.Children.Add(video);
            Content = root;

            NameScope.SetNameScope(this, new NameScope());
            RegisterName("renderedPreviewStart", start);
            RegisterName("renderedPreviewLength", length);
            RegisterName("renderedPreviewMode", mode);
            RegisterName("renderedPreviewRender", render);
            RegisterName("renderedPreviewStatus", status);
            RegisterName("renderedPreviewPlayer", player);

            monitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            monitor.Tick += (s, e) => CheckCurrent();
            mode.SelectionChanged += (s, e) =>
            {
                start.IsEnabled = !IsCut;
                length.Text = IsCut ? "3" : "6";
                CheckCurrent();
            };
            start.TextChanged += (s, e) => CheckCurrent();
            length.TextChanged += (s, e) => CheckCurrent();
            CheckCurrent();
            monitor.Start();
            Closed += async (s, e) =>
            {
                closing = true; monitor.Stop(); request?.Cancel();
                try { await renderTask.ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is OperationCanceledException) { }
                if (!Dispatcher.HasShutdownStarted)
                {
                    try { await NativeCommand(() => player.Close()).ConfigureAwait(false); }
                    catch (InvalidOperationException) { }
                    await Dispatcher.InvokeAsync(() => player.Dispose()).Task.ConfigureAwait(false);
                }
                RenderedPreview.Clean(currentFolder);
            };
        }

        private bool IsCut { get { return mode.SelectedIndex == 1; } }

        private static Button ButtonFor(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(6, 0, 0, 0) };
            button.Click += (s, e) => handler();
            return button;
        }

        private RenderedPreview CreateSnapshot()
        {
            double at = 0, span;
            if ((!IsCut && !double.TryParse(start.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out at)) ||
                !double.TryParse(length.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out span))
                throw new InvalidDataException(UiText.Get("Enter preview times using a decimal point."));
            return prepare(at, span, IsCut);
        }

        private void CheckCurrent()
        {
            if (closing) return;
            selection.Text = UiText.Get("Source: ") + sourceName(IsCut);
            if (currentFingerprint == null || request != null) return;
            bool changed;
            try { changed = CreateSnapshot().Fingerprint != currentFingerprint; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException || ex is UnauthorizedAccessException)
            { changed = true; }
            if (changed && !stale)
            {
                stale = true;
                status.Text = UiText.Get("Preview is stale. Render again to include the latest edits or settings.");
            }
        }

        private async Task<bool> NativeCommand(Func<ConfiguredTaskAwaitable<bool>> command)
        {
            var operation = await Dispatcher.InvokeAsync(command).Task.ConfigureAwait(false);
            return await operation;
        }

        private async Task<bool> OpenReady(string path, CancellationToken token)
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler handler = (s, e) => ready.TrySetResult(true);
            await Dispatcher.InvokeAsync(() => player.MediaReady += handler).Task.ConfigureAwait(false);
            try
            {
                if (!await NativeCommand(() => player.Open(new Uri(path, UriKind.Absolute))).ConfigureAwait(false)) return false;
                return await Task.WhenAny(ready.Task, Task.Delay(6000, token)).ConfigureAwait(false) == ready.Task;
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => player.MediaReady -= handler).Task.ConfigureAwait(false);
            }
        }

        private async Task StartRender()
        {
            RenderedPreview snapshot;
            try { snapshot = CreateSnapshot(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException || ex is UnauthorizedAccessException)
            { status.Text = ex.Message; return; }
            string folder = null;
            var own = new CancellationTokenSource();
            request = own; own.CancelAfter(TimeSpan.FromSeconds(45));
            render.IsEnabled = play.IsEnabled = false;
            cancel.IsEnabled = true; progress.Value = 0;
            status.Text = UiText.Get("Rendering preview…");
            string message = null;
            try
            {
                if (player.IsOpen) await NativeCommand(() => player.Close()).ConfigureAwait(false);
                RenderedPreview.Clean(currentFolder);
                currentFolder = null;
                folder = RenderedPreview.CreateFolder();
                var path = await Task.Run(() => snapshot.Run(folder, own.Token, value => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!closing && request == own) progress.Value = Math.Max(0, Math.Min(1, value));
                }))), own.Token).ConfigureAwait(false);
                own.Token.ThrowIfCancellationRequested();
                bool opened = await OpenReady(path, own.Token).ConfigureAwait(false);
                // Keep the staging folder while the player owns an open file handle even if MediaReady times out.
                currentFolder = folder; folder = null;
                own.Token.ThrowIfCancellationRequested();
                if (!opened) throw new IOException(UiText.Get("The preview player could not open the rendered file."));
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (closing) return;
                        currentFingerprint = snapshot.Fingerprint;
                        stale = false; play.IsEnabled = true; progress.Value = 1;
                        status.Text = UiText.Get("Ready · rendered using the saved settings snapshot");
                    }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { message = UiText.Get("Preview cancelled or timed out."); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException || ex is UnauthorizedAccessException ||
                ex is System.ComponentModel.Win32Exception || ex is NotSupportedException)
            { message = ex.Message; }
            finally
            {
                RenderedPreview.Clean(folder);
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        request = null;
                        if (!closing)
                        {
                            if (message != null) { status.Text = message; currentFingerprint = null; }
                            render.IsEnabled = true; cancel.IsEnabled = false; CheckCurrent();
                        }
                    }).Task.ConfigureAwait(false);
                own.Dispose();
            }
        }
    }

    public partial class ClipsManager
    {
        private RenderedPreviewWindow renderedPreview;
        internal void OpenRenderedPreview()
        {
            if (!CommitClipEdit()) return;
            if (renderedPreview != null) { renderedPreview.Activate(); return; }
            renderedPreview = new RenderedPreviewWindow(PrepareRenderedPreview, DescribePreviewSource) { Owner = DialogOwner };
            renderedPreview.Closed += (s, e) => renderedPreview = null;
            renderedPreview.Show();
        }

        private VideoClip[] PreviewSelection(bool cut)
        {
            var selected = dataGridClips.SelectedItem as VideoClip;
            if (selected == null) return new VideoClip[0];
            int i = videoClips.IndexOf(selected);
            if (cut && i >= 0 && i < videoClips.Count - 1) return new[] { selected, videoClips[i + 1] };
            return new[] { selected };
        }

        private string DescribePreviewSource(bool cut)
        {
            var selected = PreviewSelection(cut);
            return selected.Length == 0 ? UiText.Get("No clip selected.") : string.Join(" → ", selected.Select(clip => clip.OutputName));
        }

        private RenderedPreview PrepareRenderedPreview(double from, double length, bool cut)
        {
            var preset = ReadCurrentPreset();
            string notice;
            string hardware = ResolveEncoder(preset, out notice);
            return new RenderedPreview(PreviewSelection(cut), preset, hardware, cpuReady && retryH264OnCpu.IsChecked == true,
                notice, from, length, cut);
        }
    }
}
