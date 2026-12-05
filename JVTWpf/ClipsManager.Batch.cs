using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class BatchExportChoice
    {
        internal ExportPreset Mp4;
        internal ExportPreset WebM;
        internal AnimationOptions Gif;
        internal AnimationOptions WebP;
    }

    internal sealed class BatchExportWindow : Window
    {
        private sealed class AnimationFields
        {
            internal readonly CheckBox Enabled;
            private readonly TextBox[] fields;
            private readonly CheckBox loop;
            private readonly bool webp;
            internal AnimationFields(Panel panel, bool webp, bool available, Action changed)
            {
                this.webp = webp;
                Enabled = new CheckBox { Content = webp ? "WebP" : "GIF", IsEnabled = !webp || available, Margin = new Thickness(0, 7, 0, 3) };
                panel.Children.Add(Enabled);
                var row = new WrapPanel();
                var names = new[] { "Seconds", "Width", "Height", "FPS", "Quality", "Cap (MiB)" };
                var defaults = new[] { "3", "480", "270", "12", "75", "0" };
                fields = names.Select((name, i) =>
                {
                    var column = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
                    column.Children.Add(new TextBlock { Text = UiText.Get(name) });
                    var field = new TextBox { Text = defaults[i], Width = 62 };
                    column.Children.Add(field);
                    row.Children.Add(column);
                    return field;
                }).ToArray();
                loop = new CheckBox { Content = UiText.Get("Loop"), IsChecked = true, Margin = new Thickness(7, 12, 0, 0) };
                row.Children.Add(loop);
                row.IsEnabled = false;
                panel.Children.Add(row);
                Enabled.Checked += (s, e) => { row.IsEnabled = true; changed(); };
                Enabled.Unchecked += (s, e) => { row.IsEnabled = false; changed(); };
            }
            internal AnimationOptions Read()
            {
                if (Enabled.IsChecked != true) return null;
                double seconds;
                int width, height, fps, quality, cap;
                if (!double.TryParse(fields[0].Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds) ||
                    !int.TryParse(fields[1].Text, out width) || !int.TryParse(fields[2].Text, out height) ||
                    !int.TryParse(fields[3].Text, out fps) || !int.TryParse(fields[4].Text, out quality) || !int.TryParse(fields[5].Text, out cap))
                    throw new InvalidDataException(UiText.Get("Enter valid numbers; use a period for fractional seconds."));
                return new AnimationOptions { WebP = webp, Seconds = seconds, Width = width, Height = height, Fps = fps,
                    Quality = quality, LimitMiB = cap, Loop = loop.IsChecked == true };
            }
        }

        internal BatchExportChoice Choice { get; private set; }

        internal BatchExportWindow(VideoClip[] clips, ExportPresets presets, bool webp)
            : this(clips, presets, webp, false) { }

        internal BatchExportWindow(VideoClip[] clips, ExportPresets presets, bool webp, bool webmAvailable)
        {
            Title = UiText.Get("Batch export");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 620;
            Height = 535;
            MinHeight = 350;
            MinWidth = 475;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            var panel = new StackPanel { Margin = new Thickness(14) };
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
            panel.Children.Add(new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Text = Title });
            panel.Children.Add(new ListBox { Height = 86, Margin = new Thickness(0, 7, 0, 9), ItemsSource = clips.Select(clip =>
                clip.OutputName + " · " + (clip.End - clip.Start).ToString(@"hh\:mm\:ss")) });
            var mp4 = new CheckBox { IsChecked = true, Content = UiText.Get("MP4 export preset") };
            panel.Children.Add(mp4);
            var preset = new ComboBox { ItemsSource = presets.Items.Select(item => UiText.Get(item.Name)),
                SelectedIndex = presets.Items.FindIndex(item => item.Name == presets.Active), Margin = new Thickness(0, 4, 0, 3) };
            panel.Children.Add(preset);
            var webm = new CheckBox { Content = "WebM (.webm)", IsEnabled = webmAvailable, Margin = new Thickness(0, 7, 0, 3) };
            panel.Children.Add(webm);
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = UiText.Get(webmAvailable
                ? "WebM uses the selected preset’s dimensions and rate, without its size cap or Fast mode." : WebMExport.Unavailable) });
            var compatibility = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            var restoreDefaults = new Button { Content = UiText.Get("Use Discord MP4 defaults"),
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 4, 0, 0) };
            panel.Children.Add(compatibility);
            panel.Children.Add(restoreDefaults);
            ExportPreset restoredMp4 = null;
            Func<ExportPreset> selected = () => preset.SelectedIndex < 0 ? null : presets.Items[preset.SelectedIndex];
            var count = new TextBlock { Margin = new Thickness(0, 9, 0, 5), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            AnimationFields gif = null, animatedWebp = null;
            var submit = new Button { HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 5, 12, 5), IsDefault = true };
            Action update = () =>
            {
                int jobs = clips.Length * ((mp4.IsChecked == true ? 1 : 0) + (gif?.Enabled.IsChecked == true ? 1 : 0)
                    + (animatedWebp?.Enabled.IsChecked == true ? 1 : 0) + (webm.IsChecked == true ? 1 : 0));
                count.Text = UiText.Format("{0} jobs · existing files will not be overwritten", jobs);
                submit.Content = UiText.Format("Queue {0} outputs", jobs);
                submit.IsEnabled = jobs > 0;
                var profile = selected();
                bool warnWebM = webm.IsChecked == true && profile?.IsDiscord == true;
                var effectiveMp4 = restoredMp4 ?? profile;
                string mp4Warning = mp4.IsChecked == true ? effectiveMp4?.DiscordCompatibilityWarning(false) : null;
                compatibility.Text = string.Join(" ", new[] { warnWebM ? profile.DiscordCompatibilityWarning(false, true) : null, mp4Warning }
                    .Where(warning => !string.IsNullOrEmpty(warning)));
                compatibility.Visibility = compatibility.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                restoreDefaults.Visibility = compatibility.Visibility;
            };
            gif = new AnimationFields(panel, false, true, update);
            animatedWebp = new AnimationFields(panel, true, webp, update);
            if (!webp) panel.Children.Add(new TextBlock { Text = UiText.Get("Animated WebP is unavailable in this FFmpeg build.") });
            RoutedEventHandler videoChanged = (s, e) =>
            { preset.IsEnabled = mp4.IsChecked == true || webm.IsChecked == true; update(); };
            mp4.Checked += videoChanged;
            mp4.Unchecked += videoChanged;
            webm.Checked += videoChanged;
            webm.Unchecked += videoChanged;
            preset.SelectionChanged += (sender, args) => { restoredMp4 = null; update(); };
            restoreDefaults.Click += (sender, args) =>
            {
                restoredMp4 = ExportPresets.Defaults().Items.SingleOrDefault(item => item.IsDiscord && item.Name == selected()?.Name);
                if (restoredMp4 == null) return;
                mp4.IsChecked = true;
                webm.IsChecked = false;
                update();
            };
            panel.Children.Add(count);
            panel.Children.Add(new TextBlock { Text = ExportPlan.OutputFolder, TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = ExportPlan.OutputFolder });
            var status = new TextBlock { Margin = new Thickness(0, 5, 0, 5), TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(status);
            panel.Children.Add(submit);
            update();
            submit.Click += (s, e) =>
            {
                try
                {
                    if ((mp4.IsChecked == true || webm.IsChecked == true) && preset.SelectedIndex < 0) preset.SelectedIndex = 0;
                    var choice = new BatchExportChoice { Mp4 = mp4.IsChecked == true ? restoredMp4 ?? presets.Items[preset.SelectedIndex] : null,
                        WebM = webm.IsChecked == true ? presets.Items[preset.SelectedIndex] : null,
                        Gif = gif.Read(), WebP = animatedWebp.Read() };
                    ValidateBatch(clips, choice);
                    ExportQueue.Shared.VerifyCapacity(clips.Length * ((choice.Mp4 != null ? 1 : 0) +
                        (choice.Gif != null ? 1 : 0) + (choice.WebP != null ? 1 : 0) + (choice.WebM != null ? 1 : 0)));
                    Choice = choice;
                    DialogResult = true;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException)
                {
                    status.Text = UiText.Get(ex.Message);
                }
            };
        }

        internal static void ValidateBatch(VideoClip[] clips, BatchExportChoice choice)
        {
            if (clips.Length == 0 || (choice.Mp4 == null && choice.Gif == null && choice.WebP == null && choice.WebM == null))
                throw new InvalidDataException(UiText.Get("Select at least one source and output format."));
            choice.Mp4?.Validate();
            choice.WebM?.Validate();
            foreach (var clip in clips)
            {
                if (!File.Exists(clip.filePath) || clip.End <= clip.Start)
                    throw new InvalidDataException(UiText.Format("Missing or invalid source: {0}", clip.OutputName));
                choice.Gif?.Validate(clip);
                choice.WebP?.Validate(clip);
            }
        }
    }

    public partial class ClipsManager
    {
        private Button multiOutputButton;

        private void SetupBatchExport()
        {
            multiOutputButton = new Button { Content = UiText.Get("Multiple formats…"), Margin = new Thickness(0, 0, 8, 2), IsEnabled = false };
            clipTools.Children.Add(multiOutputButton);
            multiOutputButton.Click += async (sender, args) =>
            {
                if (!CommitClipEdit()) return;
                await ShowBatchAsync(dataGridClips.SelectedItems.OfType<VideoClip>().ToArray());
            };
        }

        internal async Task ShowBatchAsync(VideoClip[] clips, Window owner = null)
        {
            if (loadingMixer || clips.Length == 0) return;
            loadingMixer = true;
            RefreshAudioMixerButton();
            try
            {
                var token = mixerLifetime.Token;
                var snapshot = clips.Select(BatchClip).ToArray();
                bool webp = false;
                try { webp = await Task.Run(() => AnimationOptions.SupportsWebP(token), token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                bool webm = false;
                try { webm = await Task.Run(() => WebMExport.Supports(token), token).ConfigureAwait(false); }
                catch (Exception ex) when (FfmpegDependencyInstaller.IsInstallError(ex)) { }
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    var dialog = new BatchExportWindow(snapshot, presets, webp, webm) { Owner = owner ?? DialogOwner };
                    if (dialog.ShowDialog() != true) return;
                    try
                    {
                        var jobs = QueueBatch(snapshot, dialog.Choice);
                        _ = MainWindow.NotifyWhenExportCompletes(jobs);
                        presetStatus.Text = UiText.Format("Queued {0} outputs.", jobs.Length);
                        ShowExportQueue();
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is InvalidOperationException || ex is IOException)
                    {
                        MessageBox.Show(owner ?? DialogOwner, UiText.Get(ex.Message), UiText.Get("Batch export"));
                    }
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                await Dispatcher.InvokeAsync(() => { if (!closed) presetStatus.Text = UiText.Get(ex.Message); }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closed) return;
                    loadingMixer = false;
                    RefreshAudioMixerButton();
                }).Task.ConfigureAwait(false);
            }
        }

        private static VideoClip BatchClip(VideoClip clip)
        {
            var copy = clip.CopyForEditingOrExport();
            copy.Crop = CloneBatchSetting(copy.Crop);
            copy.CustomAudio = CloneBatchSetting(copy.CustomAudio);
            copy.Effects = CloneBatchSetting(copy.Effects);
            copy.Encode = true;
            copy.Merge = false;
            copy.forceOverwrite = false;
            return copy;
        }

        private static T CloneBatchSetting<T>(T value) where T : class
        {
            if (value == null) return null;
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, value);
                stream.Position = 0;
                return (T)serializer.ReadObject(stream);
            }
        }

        internal ExportJob[] QueueBatch(VideoClip[] clips, BatchExportChoice choice)
        {
            Dispatcher.VerifyAccess();
            BatchExportWindow.ValidateBatch(clips, choice);
            var jobs = new List<ExportSnapshot>();
            string notice = null;
            string encoder = choice.Mp4 == null ? null : ResolveEncoder(choice.Mp4, out notice);
            for (int i = 0; i < clips.Length; i++)
            {
                var clip = BatchClip(clips[i]);
                if (choice.Mp4 != null)
                    jobs.Add(new ExportSnapshot(new ObservableCollection<VideoClip> { clip },
                        choice.Mp4, presets.Naming, encoder, EncoderCpuReady(choice.Mp4.Codec) && retryH264OnCpu.IsChecked == true, notice));
                if (choice.WebM != null)
                    jobs.Add(new ExportSnapshot(new ObservableCollection<VideoClip> { clip },
                        choice.WebM, presets.Naming, null, false, null, true));
                if (choice.Gif != null) jobs.Add(new ExportSnapshot(clip, i + 1, choice.Gif, presets.Naming));
                if (choice.WebP != null) jobs.Add(new ExportSnapshot(clip, i + 1, choice.WebP, presets.Naming));
            }

            var queue = ExportQueue.Shared;
            queue.VerifyCapacity(jobs.Count);
            var reserved = new HashSet<string>(queue.Reservations, StringComparer.OrdinalIgnoreCase);
            foreach (var clip in clips) reserved.Add(Path.GetFullPath(clip.filePath));
            var plans = jobs.Select(job =>
            {
                var plan = job.Plan(reserved, true);
                reserved.UnionWith(plan.Paths);
                return plan;
            }).ToArray();
            var submitted = new List<ExportJob>();
            for (int i = 0; i < jobs.Count; i++)
            {
                var job = queue.Enqueue(jobs[i], plans[i], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                submitted.Add(job);
                ObserveExport(job).ContinueWith(task => GC.KeepAlive(task.Exception), TaskContinuationOptions.OnlyOnFaulted);
            }
            return submitted.ToArray();
        }
    }
}
