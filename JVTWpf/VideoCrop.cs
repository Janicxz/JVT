using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    [DataContract]
    internal sealed class VideoCrop
    {
        [DataMember] public int X { get; set; }
        [DataMember] public int Y { get; set; }
        [DataMember] public int Width { get; set; }
        [DataMember] public int Height { get; set; }
        [DataMember] public int OutputWidth { get; set; }
        [DataMember] public int OutputHeight { get; set; }

        internal void Validate()
        {
            if (X < 0 || Y < 0 || Width < 2 || Height < 2 || OutputWidth < 2 || OutputHeight < 2 ||
                OutputWidth > 8192 || OutputHeight > 8192 || ((X | Y | Width | Height | OutputWidth | OutputHeight) & 1) != 0)
                throw new InvalidDataException("Crop bounds and output dimensions must be aligned to even pixels.");
        }

        internal void ValidateFor(int width, int height)
        {
            Validate();
            if ((long)X + Width > width || (long)Y + Height > height)
                throw new InvalidDataException("The saved crop is outside this recording. Open Crop and adjust it.");
        }

        internal string Geometry()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "crop={0}:{1}:{2}:{3}:exact=1,setsar=1,scale={4}:{5}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={4}:{5}:(ow-iw)/2:(oh-ih)/2,setsar=1",
                Width, Height, X, Y, OutputWidth, OutputHeight);
        }

        internal static int Even(double value) { return 2 * (int)Math.Floor(value / 2); }

        internal static Int32Rect Center(int width, int height, double ratio)
        {
            width = Even(width); height = Even(height);
            int w = Math.Max(2, Math.Min(width, Even(height * ratio)));
            int h = Math.Max(2, Math.Min(height, Even(width / ratio)));
            return new Int32Rect(Even((width - w) / 2.0), Even((height - h) / 2.0), w, h);
        }

        internal static Int32Rect Fit(int width, int height, double ratio)
        {
            var box = Center(width, height, ratio);
            return new Int32Rect(0, 0, box.Width, box.Height);
        }
    }

    internal sealed class CropMedia
    {
        internal readonly int Width, Height;
        internal BitmapSource Image { get; private set; }

        private CropMedia(int width, int height) { Width = width; Height = height; }

        internal static CropMedia Probe(string path, CancellationToken token)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("The recording is missing.", path);
            string exe = FFmpegRuntime.GetEncoderPath();
            string probe = Path.Combine(Path.GetDirectoryName(exe), "ffprobe.exe");
            if (!File.Exists(probe)) throw new FileNotFoundException("Crop needs ffprobe.exe beside ffmpeg.exe.");
            var raw = RecentRecordings.Run(probe,
                "-v error -select_streams v:0 -show_entries stream=width,height:stream_side_data=rotation -of default=nw=1 \"" + path + "\"", 4096, token);
            int width = 0, height = 0, rotation = 0;
            foreach (var line in Encoding.UTF8.GetString(raw).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("width=", StringComparison.Ordinal)) int.TryParse(line.Substring(6), out width);
                if (line.StartsWith("height=", StringComparison.Ordinal)) int.TryParse(line.Substring(7), out height);
                if (line.StartsWith("rotation=", StringComparison.Ordinal)) int.TryParse(line.Substring(9), out rotation);
            }
            if (width < 2 || height < 2 || width > 32768 || height > 32768)
                throw new InvalidDataException("Couldn't read the source video dimensions.");
            return Math.Abs(rotation % 180) == 90 ? new CropMedia(height, width) : new CropMedia(width, height);
        }

        internal BitmapSource CropImage(VideoCrop crop)
        {
            if (crop == null) return Image;
            crop.ValidateFor(Width, Height);
            int imageWidth = Image.PixelWidth, imageHeight = Image.PixelHeight;
            int x = Math.Min(imageWidth - 1, (int)((long)crop.X * imageWidth / Width));
            int y = Math.Min(imageHeight - 1, (int)((long)crop.Y * imageHeight / Height));
            int w = Math.Min(imageWidth - x, Math.Max(1, (int)((long)crop.Width * imageWidth / Width)));
            int h = Math.Min(imageHeight - y, Math.Max(1, (int)((long)crop.Height * imageHeight / Height)));
            return new CroppedBitmap(Image, new Int32Rect(x, y, w, h));
        }

        internal static CropMedia Load(string path, TimeSpan when, CancellationToken token)
        {
            var media = Probe(path, token);
            var bytes = RecentRecordings.Run(FFmpegRuntime.GetEncoderPath(),
                "-nostdin -v error -ss " + Math.Max(0, when.TotalSeconds).ToString("0.000000", CultureInfo.InvariantCulture) +
                " -i \"" + path + "\" -map 0:v:0 -an -sn -dn -frames:v 1 " +
                "-vf scale=768:576:force_original_aspect_ratio=decrease -threads 1 -c:v png -f image2pipe pipe:1",
                3 * 1024 * 1024, token);
            if (bytes.Length == 0) throw new InvalidDataException("Couldn't decode a crop preview at the clip start.");
            using (var stream = new MemoryStream(bytes))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                media.Image = image;
            }
            return media;
        }
    }

    public sealed class CropSurface : FrameworkElement
    {
        private static readonly Brush Shade = Frozen("#A8000000");
        private static readonly Brush BorderBrush = Frozen("#FFDB70");
        private static readonly Pen BorderPen = new Pen(BorderBrush, 2);
        private Rect imageBounds;
        private Int32Rect origin;
        private Point originMouse;
        private bool resize, dragging;
        internal CropMedia Media;
        internal Int32Rect Bounds;
        internal double Ratio;
        internal bool Unlocked;
        internal event Action Changed = delegate { };

        internal void SetBounds(Int32Rect bounds)
        {
            Bounds = bounds;
            InvalidateVisual();
            Changed();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var full = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawRectangle(Brushes.Black, null, full);
            if (Media?.Image == null || ActualWidth <= 0 || ActualHeight <= 0) return;
            double scale = Math.Min(ActualWidth / Media.Width, ActualHeight / Media.Height);
            double w = Media.Width * scale, h = Media.Height * scale;
            imageBounds = new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
            dc.DrawImage(Media.Image, imageBounds);
            var rect = CropOverlay;
            dc.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(imageBounds), new RectangleGeometry(rect)));
            dc.DrawRectangle(null, BorderPen, rect);
            dc.DrawRectangle(BorderBrush, null, new Rect(rect.Right - 8, rect.Bottom - 8, 8, 8));
        }

        private Rect CropOverlay
        {
            get
            {
                double scale = imageBounds.Width / Media.Width;
                return new Rect(imageBounds.X + Bounds.X * scale, imageBounds.Y + Bounds.Y * scale,
                    Bounds.Width * scale, Bounds.Height * scale);
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Media == null || imageBounds.Width <= 0) return;
            var at = e.GetPosition(this);
            var box = CropOverlay;
            if (!box.Contains(at)) return;
            resize = box.Right - at.X <= 15 && box.Bottom - at.Y <= 15;
            origin = Bounds;
            originMouse = at;
            dragging = CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging || e.LeftButton != MouseButtonState.Pressed) return;
            var at = e.GetPosition(this);
            double scale = imageBounds.Width / Media.Width;
            if (scale <= 0) return;
            Adjust((at.X - originMouse.X) / scale, (at.Y - originMouse.Y) / scale);
        }

        internal void Adjust(double dx, double dy)
        {
            var width = VideoCrop.Even(Media.Width);
            var height = VideoCrop.Even(Media.Height);
            if (!resize)
            {
                SetBounds(new Int32Rect(Math.Max(0, Math.Min(width - origin.Width, VideoCrop.Even(origin.X + dx))),
                    Math.Max(0, Math.Min(height - origin.Height, VideoCrop.Even(origin.Y + dy))), origin.Width, origin.Height));
            }
            else
            {
                int maxW = width - origin.X, maxH = height - origin.Y;
                double proposedW = Math.Min(maxW, Math.Max(2, origin.Width + dx));
                double proposedH = Math.Min(maxH, Math.Max(2, origin.Height + dy));
                if (!Unlocked)
                {
                    if (Math.Abs(dx) >= Math.Abs(dy) * Ratio) proposedH = proposedW / Ratio;
                    else proposedW = proposedH * Ratio;
                    double factor = Math.Min(1, Math.Min(maxW / proposedW, maxH / proposedH));
                    proposedW *= factor; proposedH *= factor;
                }
                SetBounds(new Int32Rect(origin.X, origin.Y, Math.Max(2, VideoCrop.Even(proposedW)), Math.Max(2, VideoCrop.Even(proposedH))));
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { dragging = false; base.OnLostMouseCapture(e); }

        private static Brush Frozen(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
    }
}
