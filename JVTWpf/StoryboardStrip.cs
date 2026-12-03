using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace JVTWpf
{
    internal sealed class StoryboardPosition
    {
        internal readonly VideoClip Clip;
        internal readonly TimeSpan Source;
        internal StoryboardPosition(VideoClip clip, TimeSpan source) { Clip = clip; Source = source; }
    }

    internal sealed class StoryboardMap
    {
        internal sealed class Segment
        {
            internal VideoClip Clip;
            internal double Start;
            internal double Duration;
            internal double SourceDuration;
        }

        internal readonly List<Segment> Segments = new List<Segment>();
        internal double Duration { get; private set; }

        internal StoryboardMap(IEnumerable<VideoClip> clips, bool mergeOnly)
        {
            foreach (var clip in clips.Where(c => !mergeOnly || c.Merge))
            {
                if (clip.Start < TimeSpan.Zero || clip.End <= clip.Start) continue;
                double length = (clip.End - clip.Start).TotalSeconds;
                double adjusted = length / (clip.Effects?.Speed ?? 1);
                Segments.Add(new Segment { Clip = clip, Start = Duration, Duration = adjusted, SourceDuration = length });
                Duration += adjusted;
            }
        }

        internal StoryboardPosition AtFraction(double fraction)
        {
            if (Segments.Count == 0) return null;
            var at = Math.Max(0, Math.Min(1, fraction)) * Duration;
            int lo = 0, hi = Segments.Count - 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (Segments[mid].Start + Segments[mid].Duration <= at) lo = mid + 1;
                else hi = mid;
            }
            var segment = Segments[lo];
            double local = Math.Max(0, Math.Min(1, (at - segment.Start) / segment.Duration));
            long span = segment.Clip.End.Ticks - segment.Clip.Start.Ticks;
            long delta = local >= 1 ? span - 1 : Math.Min(span - 1, (long)(span * local));
            return new StoryboardPosition(segment.Clip, segment.Clip.Start + TimeSpan.FromTicks(Math.Max(0, delta)));
        }

        internal double? Fraction(VideoClip clip, TimeSpan source)
        {
            var segment = Segments.Find(s => ReferenceEquals(s.Clip, clip));
            if (segment == null || source < clip.Start || source > clip.End || Duration <= 0) return null;
            return (segment.Start + segment.Duration * ((source - clip.Start).TotalSeconds / segment.SourceDuration)) / Duration;
        }
    }

    public sealed class StoryboardStrip : FrameworkElement
    {
        private StoryboardMap map = new StoryboardMap(new VideoClip[0], false);
        private VideoClip selected;
        private double? marker;
        internal event Action<StoryboardPosition> SeekRequested = delegate { };

        internal void Display(StoryboardMap value, VideoClip selection)
        {
            if (!ReferenceEquals(map, value)) marker = null;
            map = value;
            selected = selection;
            InvalidateVisual();
        }

        internal void SetMarker(VideoClip clip, TimeSpan source)
        {
            double? next = map.Fraction(clip, source);
            if (next == marker) return;
            marker = next;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var bg = TryFindResource("UiSubtle") as Brush ?? Brushes.DimGray;
            var normal = TryFindResource("UiBorder") as Brush ?? Brushes.Gray;
            var selectedBrush = TryFindResource("UiAccentTint") as Brush ?? Brushes.LightBlue;
            var accent = TryFindResource("UiAccent") as Brush ?? Brushes.RoyalBlue;
            var text = TryFindResource("UiText") as Brush ?? Brushes.Black;
            if (ActualWidth <= 0 || ActualHeight <= 0) return;
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, ActualWidth, ActualHeight), 3, 3);
            int i = 0;
            foreach (var segment in map.Segments)
            {
                double x = ActualWidth * segment.Start / map.Duration;
                double width = ActualWidth * segment.Duration / map.Duration;
                ++i;
                if (width < 0.3) continue;
                double gap = width > 4 ? 1 : 0;
                dc.DrawRoundedRectangle(ReferenceEquals(segment.Clip, selected) ? selectedBrush : normal, null,
                    new Rect(x, 2, Math.Max(0, width - gap), Math.Max(0, ActualHeight - 4)), 2, 2);
                if (width >= 29)
                {
                    var label = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, text,
                        VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    dc.DrawText(label, new Point(x + 4, Math.Max(0, (ActualHeight - label.Height) / 2)));
                }
            }
            if (marker.HasValue)
            {
                double x = Math.Max(1, Math.Min(ActualWidth - 1, marker.Value * ActualWidth));
                dc.DrawLine(new Pen(accent, 2), new Point(x, 0), new Point(x, ActualHeight));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (ActualWidth <= 0) return;
            var result = map.AtFraction(e.GetPosition(this).X / ActualWidth);
            if (result != null) { SeekRequested(result); e.Handled = true; }
        }
    }

    public sealed class StoryboardNumber : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is int ? ((int)value + 1).ToString("00", CultureInfo.InvariantCulture) : "—";
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }
}
