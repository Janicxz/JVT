using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    internal sealed class TimelinePreview
    {
        internal readonly BitmapSource[] Frames;
        internal readonly float[] Peaks; // Negative means no decoded sample, not silence.
        internal TimelinePreview(BitmapSource[] frames, float[] peaks) { Frames = frames; Peaks = peaks; }
    }

    internal static class TimelineSampler
    {
        internal const int FrameCount = 8;
        internal const int PeakCount = 256;
        private const int CacheCapacity = 8;
        private const int SampleRate = 8000;
        private static readonly object CacheLock = new object();
        private static readonly LinkedList<((string Source, string Audio) Key, TimelinePreview Preview)> Cache =
            new LinkedList<((string Source, string Audio) Key, TimelinePreview Preview)>();

        internal static long TimeAt(double x, double width, long start, long end)
        {
            if (!(width > 0) || double.IsNaN(x) || end <= start) return start;
            if (x <= 0) return start;
            if (x >= width) return end;
            return start + (long)((end - start) * (x / width));
        }

        internal static TimelinePreview Load(string path, long start, long end, bool hasAudio, CancellationToken token) =>
            LoadCore(path, start, end, hasAudio ? "0:a:0" : null, token);

        internal static TimelinePreview LoadTrack(string path, long start, long end, int streamIndex, CancellationToken token)
        {
            if (streamIndex < 0) throw new ArgumentOutOfRangeException(nameof(streamIndex));
            return LoadCore(path, start, end, "0:" + streamIndex.ToString(CultureInfo.InvariantCulture), token);
        }

        private static TimelinePreview LoadCore(string path, long start, long end, string audio, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string source = CacheKey(path, start, end);
            var key = (source, audio);
            BitmapSource[] sharedFrames = null;
            lock (CacheLock)
            {
                var node = Cache.First;
                while (node != null)
                {
                    if (StringComparer.OrdinalIgnoreCase.Equals(node.Value.Key.Source, source))
                    {
                        if (node.Value.Key.Audio == audio)
                        {
                            Cache.Remove(node);
                            Cache.AddFirst(node);
                            return node.Value.Preview;
                        }
                        if (sharedFrames == null) sharedFrames = node.Value.Preview.Frames;
                    }
                    node = node.Next;
                }
            }

            var ffmpeg = FFmpegRuntime.GetEncoderPath();
            var frames = sharedFrames ?? new BitmapSource[FrameCount];
            var peaks = Enumerable.Repeat(-1f, PeakCount).ToArray();
            double left = TimeSpan.FromTicks(start).TotalSeconds;
            double seconds = TimeSpan.FromTicks(end - start).TotalSeconds;
            for (int i = 0; sharedFrames == null && i < frames.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                double at = left + seconds * (i + 0.5) / frames.Length;
                byte[] png = RecentRecordings.Run(ffmpeg, Input(path, at) +
                    " -map 0:v:0 -an -sn -dn -frames:v 1 -vf scale=112:64:force_original_aspect_ratio=decrease,pad=112:64:(ow-iw)/2:(oh-ih)/2 -threads 1 -c:v png -f image2pipe pipe:1",
                    128 * 1024, token);
                if (png.Length == 0) continue;
                try
                {
                    using (var stream = new MemoryStream(png))
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        frames[i] = bitmap;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FileFormatException) { }
            }

            if (audio != null)
            {
                // In a zoomed view decode the whole visible interval, not the whole recording.
                // For a large view decode short windows, leaving unmeasured bins blank.
                int samples = seconds <= 24 ? 1 : FrameCount;
                for (int i = 0; i < samples; i++)
                {
                    token.ThrowIfCancellationRequested();
                    double cell = seconds / samples;
                    double duration = Math.Min(cell, 24.0 / samples);
                    double offset = i * cell + (cell - duration) / 2;
                    string interval = Seconds(duration);
                    // Trim before padding delayed tracks to bound generated silence to the sampled interval.
                    byte[] pcm = RecentRecordings.Run(ffmpeg, Input(path, left + offset) +
                        " -map " + audio + " -vn -sn -dn -t " + interval + " -ac 1" +
                        " -af atrim=end=" + interval + ",aresample=" + SampleRate +
                        ":async=1:first_pts=0 -c:a pcm_s16le -f s16le pipe:1", SampleRate * 2 * 24 + 8192, token);
                    for (int sample = 0; sample + 1 < pcm.Length; sample += 2)
                    {
                        double at = offset + sample / (2.0 * SampleRate);
                        int bin = Math.Min(PeakCount - 1, (int)(at / seconds * PeakCount));
                        short value = unchecked((short)(pcm[sample] | (pcm[sample + 1] << 8)));
                        peaks[bin] = Math.Max(peaks[bin], Math.Abs((int)value) / 32768f);
                    }
                }
            }

            token.ThrowIfCancellationRequested();
            var preview = new TimelinePreview(frames, peaks);
            // Do not cache stale results if a still-writing source changed during extraction.
            if (StringComparer.OrdinalIgnoreCase.Equals(source, CacheKey(path, start, end)))
            {
                lock (CacheLock)
                {
                    Cache.AddFirst((key, preview));
                    while (Cache.Count > CacheCapacity) Cache.RemoveLast();
                }
            }
            return preview;
        }

        private static string CacheKey(string path, long start, long end)
        {
            var file = new FileInfo(path);
            if (!file.Exists) throw new FileNotFoundException("The recording is missing.", path);
            return file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + start + "|" + end;
        }

        private static string Input(string path, double at)
        {
            return "-nostdin -v error -ss " + Seconds(at) + " -i \"" + path + "\"";
        }

        private static string Seconds(double value) { return value.ToString("0.000000", CultureInfo.InvariantCulture); }
    }

    public sealed class TimelineSurface : FrameworkElement
    {
        private static readonly Brush Backdrop = FrozenBrush("#101923");
        private static readonly Brush Track = FrozenBrush("#213447");
        private static readonly Brush Wave = FrozenBrush("#80D7E6");
        private static readonly Brush ClipShade = FrozenBrush("#4778BA54");
        private static readonly Pen ClipLine = FrozenPen("#9CD971", 1.5);
        private static readonly Pen PlayLine = FrozenPen("#FBC35A", 2);
        private static readonly Pen Baseline = FrozenPen("#607389", 1);
        private static readonly Brush KeyDiamond = FrozenBrush("#D8A5FF");
        internal long[] KeyTicks;
        internal TimelinePreview Preview;
        internal long ViewStart, ViewEnd, PlayTicks, InTicks, OutTicks;
        internal event Action<TimeSpan> ScrubStarted = delegate { };
        internal event Action<TimeSpan> ScrubMoved = delegate { };
        internal event Action<TimeSpan> ScrubCompleted = delegate { };
        internal event Action<bool, TimeSpan> MarkRequested = delegate { };
        private bool dragging;
        private bool? dragMarkIn;
        private long pointerTicks;

        public TimelineSurface()
        {
            Focusable = true;
            Cursor = Cursors.Hand;
            System.Windows.Automation.AutomationProperties.SetName(this, UiText.Get("Thumbnail and waveform seek area"));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double width = ActualWidth, height = ActualHeight;
            if (width <= 0 || height <= 0) return;
            double split = height * 0.59;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            dc.DrawRectangle(Backdrop, null, new Rect(0, 0, width, split));
            dc.DrawRectangle(Track, null, new Rect(0, split, width, height - split));
            double cell = width / TimelineSampler.FrameCount;
            if (Preview != null)
            {
                for (int i = 0; i < Preview.Frames.Length; i++)
                    if (Preview.Frames[i] != null)
                    {
                        var frame = Preview.Frames[i];
                        double fittedWidth = Math.Min(Math.Max(0, cell - 1), frame.PixelWidth * split / frame.PixelHeight);
                        dc.DrawImage(frame, new Rect(i * cell + (cell - fittedWidth) / 2, 0, fittedWidth, split));
                    }
                double middle = (split + height) / 2;
                dc.DrawLine(Baseline, new Point(0, middle), new Point(width, middle));
                double binWidth = width / Preview.Peaks.Length;
                for (int i = 0; i < Preview.Peaks.Length; i++)
                {
                    float peak = Preview.Peaks[i];
                    if (peak < 0) continue;
                    // Square root improves legibility of quiet recordings; this is not a dB meter.
                    double amplitude = Math.Max(0.65, Math.Sqrt(peak) * (height - split) * 0.46);
                    dc.DrawRectangle(Wave, null, new Rect(i * binWidth, middle - amplitude,
                        Math.Max(0.75, binWidth - 0.4), amplitude * 2));
                }
            }
            if (ViewEnd > ViewStart)
            {
                long input = dragMarkIn == true ? pointerTicks : InTicks;
                long output = dragMarkIn == false ? pointerTicks : OutTicks;
                double left = X(input, width), right = X(output, width);
                if (right > left) dc.DrawRectangle(ClipShade, null, new Rect(left, 0, right - left, height));
                if (KeyTicks != null)
                {
                    int from = Array.BinarySearch(KeyTicks, ViewStart);
                    if (from < 0) from = ~from;
                    double last = -10;
                    for (int i = from; i < KeyTicks.Length && KeyTicks[i] <= ViewEnd; i++)
                    {
                        double x = Math.Max(3, Math.Min(width - 3, X(KeyTicks[i], width)));
                        if (x - last < 7) continue;
                        last = x;
                        var diamond = new StreamGeometry();
                        using (var shape = diamond.Open())
                        {
                            shape.BeginFigure(new Point(x, 1), true, true);
                            shape.LineTo(new Point(x + 3, 5), true, false);
                            shape.LineTo(new Point(x, 9), true, false);
                            shape.LineTo(new Point(x - 3, 5), true, false);
                        }
                        dc.DrawGeometry(KeyDiamond, null, diamond);
                    }
                }
                DrawMarkHandle(dc, input, true, height, width);
                DrawMarkHandle(dc, output, false, height, width);
                Marker(dc, PlayLine, PlayTicks, height, width);
            }
            if (IsKeyboardFocused && width > 2 && height > 2)
                dc.DrawRectangle(null, PlayLine, new Rect(1, 1, width - 2, height - 2));
            dc.Pop();
        }

        protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusedChanged(e);
            InvalidateVisual();
        }

        private void DrawMarkHandle(DrawingContext dc, long ticks, bool input, double height, double width)
        {
            if (ticks < ViewStart || ticks > ViewEnd) return;
            Marker(dc, ClipLine, ticks, height, width);
            double x = X(ticks, width);
            double from = Math.Max(0, Math.Min(width - 1, input ? x : x - 9));
            dc.DrawRectangle(ClipLine.Brush, null, new Rect(from, Math.Max(0, height - 10),
                Math.Min(9, width - from), Math.Min(10, height)));
        }

        private double X(long ticks, double width)
        {
            return Math.Max(0, Math.Min(width, (ticks - ViewStart) * width / (ViewEnd - ViewStart)));
        }

        private void Marker(DrawingContext dc, Pen pen, long ticks, double height, double width)
        {
            if (ticks < ViewStart || ticks > ViewEnd) return;
            double x = Math.Max(1, Math.Min(width - 1, X(ticks, width)));
            dc.DrawLine(pen, new Point(x, 0), new Point(x, height));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (ViewEnd <= ViewStart || !CaptureMouse()) return;
            Focus();
            var point = e.GetPosition(this);
            StartPointer(point.X, HitMarkHandle(point));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            double x = e.GetPosition(this).X;
            if (e.LeftButton == MouseButtonState.Pressed) MovePointer(x);
            else { EndPointer(x); ReleaseMouseCapture(); }
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!dragging) return;
            EndPointer(e.GetPosition(this).X);
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (!dragging) return;
            if (!dragMarkIn.HasValue) ScrubCompleted(TimeSpan.FromTicks(pointerTicks));
            dragging = false;
            dragMarkIn = null;
            InvalidateVisual();
        }

        internal void CancelPointer()
        {
            dragging = false;
            dragMarkIn = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
        }

        private bool? HitMarkHandle(Point point)
        {
            if (point.Y < ActualHeight - 12) return null;
            double left = X(InTicks, ActualWidth), right = X(OutTicks, ActualWidth);
            bool input = InTicks >= ViewStart && InTicks <= ViewEnd && point.X >= left - 2 && point.X <= left + 10;
            bool output = OutTicks >= ViewStart && OutTicks <= ViewEnd && point.X >= right - 10 && point.X <= right + 2;
            if (input && output) return Math.Abs(point.X - left) <= Math.Abs(point.X - right);
            return input ? (bool?)true : output ? (bool?)false : null;
        }

        internal void StartPointer(double x, bool? markIn)
        {
            dragging = true;
            dragMarkIn = markIn;
            pointerTicks = PointerTime(x);
            if (!markIn.HasValue) ScrubStarted(TimeSpan.FromTicks(pointerTicks));
            InvalidateVisual();
        }

        internal void MovePointer(double x)
        {
            if (!dragging) return;
            pointerTicks = PointerTime(x);
            if (!dragMarkIn.HasValue) ScrubMoved(TimeSpan.FromTicks(pointerTicks));
            InvalidateVisual();
        }

        internal void EndPointer(double x)
        {
            if (!dragging) return;
            var target = TimeSpan.FromTicks(PointerTime(x));
            var markIn = dragMarkIn;
            dragging = false;
            dragMarkIn = null;
            if (markIn.HasValue) MarkRequested(markIn.Value, target);
            else ScrubCompleted(target);
            InvalidateVisual();
        }

        private long PointerTime(double x)
        {
            long ticks = TimelineSampler.TimeAt(x, ActualWidth, ViewStart, ViewEnd);
            if (dragMarkIn == true) return Math.Min(ticks, Math.Max(0, OutTicks - 1));
            if (dragMarkIn == false) return Math.Max(ticks, InTicks + 1);
            return ticks;
        }

        private static Brush FrozenBrush(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        private static Pen FrozenPen(string color, double width)
        {
            var pen = new Pen(FrozenBrush(color), width); pen.Freeze(); return pen;
        }
    }
}
