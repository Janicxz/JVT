using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class EffectsWindow : Window
    {
        private readonly double seconds;
        private PrivacyMask[] masks;
        private ClipTransform framing;
        internal VideoEffects Result { get; private set; }

        internal EffectsWindow(CropMedia media, ExportPreset preset, VideoClip clip)
        {
            InitializeComponent();
            seconds = (clip.End - clip.Start).TotalSeconds;
            fxCanvas.Width = clip.Crop?.OutputWidth ?? preset.Width;
            fxCanvas.Height = clip.Crop?.OutputHeight ?? preset.Height;
            fxImage.Source = media.CropImage(clip.Crop);
            var previous = clip.Effects ?? new VideoEffects { TextEnd = seconds };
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
                    Position = (string)fxPosition.SelectedItem, Masks = masks, Transform = framing };
                if (fx.HasText)
                {
                    fx.TextStart = Read(fxStart);
                    fx.TextEnd = Read(fxEnd);
                    int size;
                    if (!int.TryParse(fxSize.Text, out size)) throw new InvalidDataException(UiText.Get("Enter a whole number for text size."));
                    fx.SizePercent = size;
                }
                fx.Validate();
                if (seconds <= 0) throw new InvalidDataException(UiText.Get("Trim the clip to a positive length first."));
                double output = seconds / fx.Speed;
                if (fx.HasText && fx.TextStart >= output)
                    throw new InvalidDataException(UiText.Get("Start the overlay before the end of the output clip."));
                Result = fx;
                fxPreviewTime.Maximum = output;
                fxApply.IsEnabled = true;
                fxMasks.IsEnabled = true;
                fxFraming.IsEnabled = true;
                fxStatus.Text = fx.IsIdentity ? UiText.Get("No effects applied.") : UiText.Get("Effects re-encode. Overlapping fades shorten to fit.");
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
            fxPreviewLabel.Text = UiText.Get("Still preview · ") + VideoEffects.N(t) + " / " + VideoEffects.N(end) + " s";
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
