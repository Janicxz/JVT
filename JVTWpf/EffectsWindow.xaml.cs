using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class EffectsWindow : Window
    {
        private readonly double seconds;
        private readonly VideoClip clipSnapshot;
        private readonly ExportPreset previewPreset;
        private readonly System.Windows.Media.Imaging.BitmapSource still;
        private readonly ISet<string> supportedFilters;
        private readonly List<VideoEffectEntry> entries;
        private bool updatingStack;
        private CancellationTokenSource previewRender;
        private sealed class AvailableEffect
        {
            internal VideoEffectKind Kind;
            public string Label { get { return UiText.Get(VideoEffectEntry.Name(Kind)); } }
        }
        private PrivacyMask[] masks;
        private ClipTransform framing;
        internal VideoEffects Result { get; private set; }

        internal EffectsWindow(CropMedia media, ExportPreset preset, VideoClip clip, ISet<string> supported)
        {
            InitializeComponent();
            seconds = (clip.End - clip.Start).TotalSeconds;
            fxCanvas.Width = clip.Crop?.OutputWidth ?? preset.Width;
            fxCanvas.Height = clip.Crop?.OutputHeight ?? preset.Height;
            clipSnapshot = clip;
            previewPreset = preset;
            supportedFilters = supported;
            still = media.CropImage(clip.Crop);
            fxImage.Source = still;
            var previous = clip.Effects ?? new VideoEffects { TextEnd = seconds };
            entries = previous.Stack.ToList();
            var available = VideoEffectEntry.Kinds.Where(kind => supported.Contains(VideoEffectEntry.FilterName(kind)))
                .Select(kind => new AvailableEffect { Kind = kind }).ToArray();
            fxAvailable.ItemsSource = available;
            fxAvailable.DisplayMemberPath = "Label";
            fxAvailable.SelectedIndex = available.Length == 0 ? -1 : 0;
            fxAvailability.Text = available.Length == 0 ? UiText.Get("No stack filters detected in the selected FFmpeg build.") :
                available.Length < VideoEffectEntry.Kinds.Length ? UiText.Get("Only filters supported by this FFmpeg build are listed.") : "";
            fxAvailable.SelectionChanged += (s, e) => fxAdd.IsEnabled = fxAvailable.SelectedItem != null && entries.Count < VideoEffectEntry.Maximum;
            fxAdd.Click += (s, e) =>
            {
                var selected = fxAvailable.SelectedItem as AvailableEffect;
                if (selected == null || entries.Count >= VideoEffectEntry.Maximum) return;
                entries.Add(new VideoEffectEntry(selected.Kind, VideoEffectEntry.Default(selected.Kind)));
                ShowStack(entries.Count - 1);
                Refresh();
            };
            fxStack.SelectionChanged += (s, e) => { if (!updatingStack) ShowStackEditor(); };
            fxUp.Click += (s, e) => MoveEffect(-1);
            fxDown.Click += (s, e) => MoveEffect(1);
            fxRemove.Click += (s, e) =>
            {
                int i = fxStack.SelectedIndex;
                if (i < 0) return;
                entries.RemoveAt(i);
                ShowStack(Math.Min(i, entries.Count - 1));
                Refresh();
            };
            fxEnabled.Checked += (s, e) => UpdateSelected(true, null);
            fxEnabled.Unchecked += (s, e) => UpdateSelected(false, null);
            fxAmount.ValueChanged += (s, e) => UpdateSelected(null, Math.Round(e.NewValue, 2));
            fxRender.Click += async (s, e) => await RenderFrameAsync();
            Closed += (s, e) => previewRender?.Cancel();
            ShowStack(entries.Count == 0 ? -1 : 0);
            masks = previous.Masks;
            framing = previous.Transform;
            fxSpeed.Text = VideoEffects.N(previous.Speed);
            fxVideoIn.Text = VideoEffects.N(previous.VideoIn);
            fxVideoOut.Text = VideoEffects.N(previous.VideoOut);
            fxAudioIn.Text = VideoEffects.N(previous.AudioIn);
            fxAudioOut.Text = VideoEffects.N(previous.AudioOut);
            fxText.Text = previous.Text ?? "";
            fxPosition.ItemsSource = VideoEffects.Positions;
            fxPosition.SelectedItem = previous.Position;
            fxSize.Text = previous.SizePercent.ToString(CultureInfo.InvariantCulture);
            fxStart.Text = VideoEffects.N(previous.TextStart);
            fxEnd.Text = VideoEffects.N(previous.TextEnd);
            foreach (var box in new[] { fxSpeed, fxVideoIn, fxVideoOut, fxAudioIn, fxAudioOut, fxText, fxSize, fxStart, fxEnd })
                box.TextChanged += (s, e) => Refresh();
            fxPosition.SelectionChanged += (s, e) => Refresh();
            fxPreviewTime.ValueChanged += (s, e) => Draw();
            fxMasks.Click += (s, e) =>
            {
                var dialog = new PrivacyMaskWindow((System.Windows.Media.Imaging.BitmapSource)fxImage.Source, (int)fxCanvas.Width,
                    (int)fxCanvas.Height, fxPreviewTime.Maximum, masks, framing) { Owner = this };
                if (dialog.ShowDialog() == true) { masks = dialog.Result; Refresh(); }
            };
            fxFraming.Click += (s, e) =>
            {
                var dialog = new ClipTransformWindow((System.Windows.Media.Imaging.BitmapSource)fxImage.Source, (int)fxCanvas.Width,
                    (int)fxCanvas.Height, fxPreviewTime.Maximum, framing) { Owner = this };
                if (dialog.ShowDialog() == true) { framing = dialog.Result; Refresh(); }
            };
            fxApply.Click += (s, e) => { if (Result != null) { if (Result.IsIdentity) Result = null; DialogResult = true; } };
            fxClear.IsEnabled = clip.Effects != null;
            fxClear.Click += (s, e) => { Result = null; DialogResult = true; };
            Refresh();
            if (seconds > 0) fxPreviewTime.Value = fxPreviewTime.Maximum / 2;
        }

        private void ShowStack(int index)
        {
            updatingStack = true;
            fxStack.ItemsSource = entries.Select(entry => UiText.Get(VideoEffectEntry.Name(entry.Kind)) +
                (!supportedFilters.Contains(VideoEffectEntry.FilterName(entry.Kind)) ? " (" + UiText.Get("Unavailable") + ")" :
                    !entry.Enabled ? " (" + UiText.Get("Bypassed") + ")" : "")).ToArray();
            fxStack.SelectedIndex = index;
            updatingStack = false;
            ShowStackEditor();
        }

        private void ShowStackEditor()
        {
            int i = fxStack.SelectedIndex;
            var entry = i < 0 ? null : entries[i];
            updatingStack = true;
            fxAdd.IsEnabled = fxAvailable.SelectedItem != null && entries.Count < VideoEffectEntry.Maximum;
            fxUp.IsEnabled = i > 0;
            fxDown.IsEnabled = i >= 0 && i < entries.Count - 1;
            fxRemove.IsEnabled = entry != null;
            fxEnabled.IsEnabled = entry != null && (entry.Enabled || supportedFilters.Contains(VideoEffectEntry.FilterName(entry.Kind)));
            fxEnabled.IsChecked = entry?.Enabled == true;
            fxAmountPanel.Visibility = entry != null && VideoEffectEntry.HasAmount(entry.Kind) ? Visibility.Visible : Visibility.Collapsed;
            if (entry != null)
            {
                fxAmount.Maximum = VideoEffectEntry.Max(entry.Kind);
                fxAmount.Minimum = VideoEffectEntry.Min(entry.Kind);
                fxAmount.Value = entry.Amount;
                fxAmountValue.Text = VideoEffects.N(entry.Amount);
            }
            updatingStack = false;
        }

        private void MoveEffect(int offset)
        {
            int index = fxStack.SelectedIndex, destination = index + offset;
            if (index < 0 || destination < 0 || destination >= entries.Count) return;
            var entry = entries[index];
            entries.RemoveAt(index);
            entries.Insert(destination, entry);
            ShowStack(destination);
            Refresh();
        }

        private void UpdateSelected(bool? enabled, double? amount)
        {
            int i = fxStack.SelectedIndex;
            if (updatingStack || i < 0) return;
            var old = entries[i];
            entries[i] = new VideoEffectEntry(old.Kind, amount ?? old.Amount, enabled ?? old.Enabled);
            if (enabled.HasValue) ShowStack(i);
            else fxAmountValue.Text = VideoEffects.N(entries[i].Amount);
            Refresh();
        }

        private async Task RenderFrameAsync()
        {
            if (Result == null || previewRender != null) return;
            var owner = new CancellationTokenSource();
            previewRender = owner;
            fxRender.IsEnabled = false;
            var draft = clipSnapshot.CopyForEditingOrExport();
            draft.Effects = Result;
            var selected = Math.Min(clipSnapshot.End.Ticks - 1,
                clipSnapshot.Start.Ticks + TimeSpan.FromSeconds(fxPreviewTime.Value * Result.Speed).Ticks);
            fxPreviewLabel.Text = UiText.Get("Rendering frame…");
            try
            {
                var frame = await Task.Run(() => FrameCapture.Read(draft, TimeSpan.FromTicks(selected), previewPreset, owner.Token), owner.Token);
                if (owner.IsCancellationRequested) return;
                fxImage.Source = frame.Image;
                fxOverlay.Visibility = Visibility.Collapsed;
                fxImage.Opacity = 1;
                fxPreviewLabel.Text = UiText.Get("Rendered frame · ") + VideoEffects.N(fxPreviewTime.Value) + " s";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception ||
                ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                if (!owner.IsCancellationRequested) fxPreviewLabel.Text = ex.Message;
            }
            finally
            {
                previewRender = null;
                fxRender.IsEnabled = Result != null && IsLoaded;
                owner.Dispose();
            }
        }

        private static double Read(TextBox box)
        {
            double value;
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
            throw new InvalidDataException(UiText.Get("Enter times and speed as numbers, using a decimal point."));
        }

        private void Refresh()
        {
            try
            {
                var fx = new VideoEffects { Speed = Read(fxSpeed), VideoIn = Read(fxVideoIn), VideoOut = Read(fxVideoOut),
                    AudioIn = Read(fxAudioIn), AudioOut = Read(fxAudioOut), Text = fxText.Text.Replace("\r\n", "\n").Replace('\r', '\n'),
                    Position = (string)fxPosition.SelectedItem, Masks = masks, Transform = framing, Stack = entries.ToArray() };
                if (fx.HasText)
                {
                    fx.TextStart = Read(fxStart);
                    fx.TextEnd = Read(fxEnd);
                    int size;
                    if (!int.TryParse(fxSize.Text, out size)) throw new InvalidDataException(UiText.Get("Enter a whole number for text size."));
                    fx.SizePercent = size;
                }
                fx.Validate();
                VideoEffectEntry.RequireSupported(fx.Stack, supportedFilters);
                if (seconds <= 0) throw new InvalidDataException(UiText.Get("Trim the clip to a positive length first."));
                double output = seconds / fx.Speed;
                if (fx.HasText && fx.TextStart >= output)
                    throw new InvalidDataException(UiText.Get("Start the overlay before the end of the output clip."));
                Result = fx;
                fxPreviewTime.Maximum = output;
                fxApply.IsEnabled = true;
                fxMasks.IsEnabled = true;
                fxFraming.IsEnabled = true;
                fxStatus.Text = fx.RequiresEncoding ? UiText.Get("Enabled effects require encoding. Overlapping fades shorten to fit.") :
                    UiText.Get("No enabled effects require encoding.");
                Draw();
            }
            catch (InvalidDataException ex)
            {
                Result = null;
                fxApply.IsEnabled = false;
                fxMasks.IsEnabled = false;
                fxFraming.IsEnabled = false;
                fxStatus.Text = UiText.Get(ex.Message);
                Draw();
            }
        }

        private void Draw()
        {
            previewRender?.Cancel();
            fxImage.Source = still;
            fxRender.IsEnabled = Result != null && previewRender == null;
            fxPreviewLabel.Text = "";
            var fx = Result;
            fxOverlay.Visibility = Visibility.Collapsed;
            fxImage.Opacity = 1;
            if (fx == null) return;
            double t = fxPreviewTime.Value, end = fxPreviewTime.Maximum;
            var fadeIn = fx.VideoIn;
            var fadeOut = fx.VideoOut;
            VideoEffects.FitFades(ref fadeIn, ref fadeOut, end);
            fxImage.Opacity = Math.Max(0, Math.Min(1, Math.Min(fadeIn > 0 ? t / fadeIn : 1,
                fadeOut > 0 ? (end - t) / fadeOut : 1)));
            fxPreviewLabel.Text = UiText.Get("Still preview (without stack) · ") + VideoEffects.N(t) + " / " + VideoEffects.N(end) + " s";
            if (!fx.HasText || t < fx.TextStart || t > fx.TextEnd) return;
            fxOverlay.Visibility = Visibility.Visible;
            fxOverlay.Text = fx.Text;
            fxOverlay.FontSize = Math.Max(2, Math.Floor(fxCanvas.Height * fx.SizePercent / 100));
            fxOverlay.HorizontalAlignment = fx.Position.EndsWith("left", StringComparison.Ordinal) ? HorizontalAlignment.Left :
                fx.Position.EndsWith("right", StringComparison.Ordinal) ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            fxOverlay.VerticalAlignment = fx.Position.StartsWith("Top", StringComparison.Ordinal) ? VerticalAlignment.Top :
                fx.Position.StartsWith("Bottom", StringComparison.Ordinal) ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            fxOverlay.Margin = new Thickness(fxCanvas.Width * 0.04, fxCanvas.Height * 0.06,
                fxCanvas.Width * 0.04, fxCanvas.Height * 0.06);
        }
    }
}
