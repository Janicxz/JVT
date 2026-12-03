using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    public partial class CropWindow : Window
    {
        private readonly CropMedia media;
        private readonly ExportPreset preset;
        private readonly bool merging;
        internal VideoCrop Result { get; private set; }

        internal CropWindow(CropMedia media, ExportPreset preset, VideoClip clip)
        {
            InitializeComponent();
            this.media = media;
            this.preset = preset;
            merging = clip.Merge;
            cropSurface.Media = media;
            var previous = clip.Crop;
            cropRatio.SelectedIndex = previous == null ? 0 : 4;
            if (previous != null)
            {
                cropCustom.Text = previous.OutputWidth + ":" + previous.OutputHeight;
                cropPad.IsChecked = true;
            }
            cropSurface.Changed += RefreshOutput;
            cropRatio.SelectionChanged += (s, e) => ChooseRatio(true);
            cropCustom.TextChanged += (s, e) => { if (cropRatio.SelectedIndex == 4) ChooseRatio(true); };
            cropPad.Checked += (s, e) => ChooseRatio(true);
            cropPad.Unchecked += (s, e) => ChooseRatio(true);
            cropCenter.Click += (s, e) => ChooseRatio(true);
            cropApply.Click += (s, e) => { if (Result != null) DialogResult = true; };
            cropRemove.IsEnabled = previous != null;
            cropRemove.Click += (s, e) => { Result = null; DialogResult = true; };
            ChooseRatio(true);
            if (previous != null && previous.X + (long)previous.Width <= media.Width &&
                previous.Y + (long)previous.Height <= media.Height)
                cropSurface.SetBounds(new Int32Rect(previous.X, previous.Y, previous.Width, previous.Height));
        }

        private bool TryRatio(out double ratio)
        {
            ratio = (double)media.Width / media.Height;
            switch (cropRatio.SelectedIndex)
            {
                case 1: ratio = 16.0 / 9; break;
                case 2: ratio = 9.0 / 16; break;
                case 3: ratio = 1; break;
                case 4:
                    var parts = cropCustom.Text.Split(':');
                    int width, height;
                    if (parts.Length != 2 || !int.TryParse(parts[0], out width) || !int.TryParse(parts[1], out height) ||
                        width <= 0 || height <= 0) return false;
                    ratio = (double)width / height;
                    break;
            }
            return ratio >= 1.0 / 16 && ratio <= 16;
        }

        private void ChooseRatio(bool reset)
        {
            cropCustom.IsEnabled = cropRatio.SelectedIndex == 4;
            double ratio;
            if (!TryRatio(out ratio))
            {
                cropStatus.Text = UiText.Get("Enter a ratio such as 4:3, from 1:16 to 16:1.");
                cropApply.IsEnabled = false;
                Result = null;
                return;
            }
            cropSurface.Ratio = ratio;
            cropSurface.Unlocked = cropPad.IsChecked == true;
            if (reset) cropSurface.SetBounds(cropSurface.Unlocked
                ? new Int32Rect(0, 0, VideoCrop.Even(media.Width), VideoCrop.Even(media.Height))
                : VideoCrop.Center(media.Width, media.Height, ratio));
        }

        private void RefreshOutput()
        {
            double ratio;
            if (!TryRatio(out ratio)) return;
            int longEdge = Math.Max(preset.Width, preset.Height), shortEdge = Math.Min(preset.Width, preset.Height);
            var output = VideoCrop.Fit(ratio >= 1 ? longEdge : shortEdge, ratio >= 1 ? shortEdge : longEdge, ratio);
            var box = cropSurface.Bounds;
            Result = new VideoCrop { X = box.X, Y = box.Y, Width = box.Width, Height = box.Height,
                OutputWidth = output.Width, OutputHeight = output.Height };
            cropApply.IsEnabled = true;
            cropCanvas.Width = output.Width;
            cropCanvas.Height = output.Height;
            int imageWidth = media.Image.PixelWidth, imageHeight = media.Image.PixelHeight;
            int x = Math.Min(imageWidth - 1, (int)((long)box.X * imageWidth / media.Width));
            int y = Math.Min(imageHeight - 1, (int)((long)box.Y * imageHeight / media.Height));
            int w = Math.Min(imageWidth - x, Math.Max(1, (int)((long)box.Width * imageWidth / media.Width)));
            int h = Math.Min(imageHeight - y, Math.Max(1, (int)((long)box.Height * imageHeight / media.Height)));
            croppedPreview.Source = new CroppedBitmap(media.Image, new Int32Rect(x, y, w, h));
            cropSize.Text = string.Format(CultureInfo.InvariantCulture, UiText.Get("Crop {0} × {1} → output {2} × {3}"),
                box.Width, box.Height, output.Width, output.Height);
            cropStatus.Text = merging ? UiText.Get("Re-encodes. Merged video uses the export preset's common resolution.")
                : UiText.Get("Re-encodes. Black edges in the output preview are padding.");
        }
    }
}
