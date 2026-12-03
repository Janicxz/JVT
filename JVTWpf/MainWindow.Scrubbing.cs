using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private sealed class SourceScrub
        {
            public bool Resume, Held;
            public long Revision;
            public TimeSpan Target;
        }

        private SourceScrub sourceScrub;
        private bool updatingPlayhead;

        private void InitializeSourceScrubbing()
        {
            var slider = playerTimeSliderCustom.CurrentSlider;
            slider.PreviewMouseLeftButtonDown += (sender, e) =>
            {
                if (!CanScrubSource() || !TryReadSliderPoint(e, out var target)) return;
                if (!slider.CaptureMouse()) return;
                slider.Focus();
                BeginSourceScrub(target);
                e.Handled = true;
            };
            slider.PreviewMouseMove += (sender, e) =>
            {
                if (sourceScrub?.Held != true || !slider.IsMouseCaptured) return;
                if (TryReadSliderPoint(e, out var target))
                    MoveSourceScrub(target, e.LeftButton == MouseButtonState.Pressed);
                if (sourceScrub?.Held != true) slider.ReleaseMouseCapture();
                e.Handled = true;
            };
            slider.PreviewMouseLeftButtonUp += (sender, e) =>
            {
                if (sourceScrub?.Held != true || !slider.IsMouseCaptured) return;
                MoveSourceScrub(TryReadSliderPoint(e, out var target) ? target : sourceScrub.Target, false);
                slider.ReleaseMouseCapture();
                e.Handled = true;
            };
            slider.LostMouseCapture += (sender, e) =>
            {
                if (sourceScrub?.Held == true && !slider.IsMouseCaptured)
                    MoveSourceScrub(sourceScrub.Target, false);
            };
            slider.ValueChanged += (sender, e) =>
            {
                // Default WPF keyboard/automation slider changes still seek, without
                // treating display updates as input.
                if (!updatingPlayhead && sourceScrub == null && CanScrubSource())
                    SeekClamped(TimeSpan.FromMilliseconds(e.NewValue));
            };
        }

        private bool TryReadSliderPoint(MouseEventArgs e, out TimeSpan target)
        {
            target = TimeSpan.Zero;
            var slider = playerTimeSliderCustom.CurrentSlider;
            var track = slider.Template?.FindName("PART_Track", slider) as Track;
            if (track == null || track.ActualWidth <= 0) return false;
            double ms = track.ValueFromPoint(e.GetPosition(track));
            if (double.IsNaN(ms) || double.IsInfinity(ms)) return false;
            target = TimeSpan.FromMilliseconds(ms);
            return true;
        }

        private bool CanScrubSource()
        {
            return !closing && mediaReadyToPlay && sourcePlayback.IsOpen && currentClip != null &&
                dockedSequence == null && SourceTimelineDuration > TimeSpan.Zero;
        }

        private void BeginSourceScrub(TimeSpan target)
        {
            if (!CanScrubSource()) return;
            if (sourceScrub != null)
            {
                // Rapid second drags share the state from before the first pause.
                MoveSourceScrub(target, true);
                return;
            }
            var scrub = new SourceScrub { Resume = sourcePlayback.IsPlaying };
            sourceScrub = scrub;
            MoveSourceScrub(target, true);
            _ = RunSourceScrubAsync(scrub);
        }

        private void MoveSourceScrub(TimeSpan target, bool held)
        {
            if (sourceScrub == null) return;
            var clamped = HighlightSelection.Clamp(target, SourceTimelineDuration);
            if (sourceScrub.Target != clamped || sourceScrub.Held != held) sourceScrub.Revision++;
            sourceScrub.Target = clamped;
            sourceScrub.Held = held;
            DisplaySourcePlayhead(sourceScrub.Target);
        }

        private void CancelSourceScrub()
        {
            timelineSurface.CancelPointer();
            if (sourceScrub == null) return;
            sourceScrub = null;
            if (playerTimeSliderCustom.CurrentSlider.IsMouseCaptured)
                playerTimeSliderCustom.CurrentSlider.ReleaseMouseCapture();
        }

        private async Task RunSourceScrubAsync(SourceScrub scrub)
        {
            Func<bool> current = () => ReferenceEquals(sourceScrub, scrub) && CanScrubSource();
            try
            {
                long sent = -1;
                while (current())
                {
                    if (sourcePlayback.IsPlaying && !await sourcePlayback.PauseAsync(current)) break;
                    if (!current()) break;
                    var revision = scrub.Revision;
                    var target = scrub.Target;
                    if (revision != sent)
                    {
                        // Coalesce pointer moves before setting FFME's WPF position.
                        // Don't await a command from inside another seek transition.
                        // Exact end-of-stream has no decodable frame; request its
                        // last frame while leaving the UI mapped to the true boundary.
                        if (target == SourceTimelineDuration && sourcePlayback.FrameRate > 0)
                            target = HighlightSelection.Clamp(target - TimeSpan.FromSeconds(1 / sourcePlayback.FrameRate),
                                SourceTimelineDuration);
                        sourcePlayback.RequestSeek(target);
                        if (!scrub.Held)
                            await WaitForScrubPositionAsync(target, () => current() && revision == scrub.Revision);
                        if (!current()) break;
                        sent = revision;
                    }
                    if (scrub.Held || revision != scrub.Revision)
                    {
                        await Task.Delay(33);
                        continue;
                    }
                    if (scrub.Resume)
                    {
                        Task<bool> resume = sourcePlayback.PlayAsync(() => current() && revision == scrub.Revision && !scrub.Held);
                        if (await Task.WhenAny(resume, Task.Delay(2500)) == resume) await resume;
                        else Console.WriteLine("Preview did not acknowledge resume after scrub.");
                    }
                    if (!current() || revision == scrub.Revision) break;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Console.WriteLine("Preview scrub interrupted: " + ex.Message);
            }
            finally
            {
                if (ReferenceEquals(sourceScrub, scrub))
                {
                    CancelSourceScrub();
                    if (CanScrubSource()) buttonPauseToggle.Content = sourcePlayback.IsPaused
                        ? UiText.Get("▶️ Resume") : UiText.Get("⏸ Pause");
                }
            }
        }

        private async Task WaitForScrubPositionAsync(TimeSpan target, Func<bool> current)
        {
            double fps = sourcePlayback.FrameRate;
            double tolerance = fps > 0 ? Math.Max(0.06, Math.Min(0.30, 1.0 / fps)) : 0.1;
            // Keep the receiver responsive even if a decoder never acknowledges
            // an asynchronous seek. Do not retry by queuing synchronous seeks.
            for (int check = 0; check < 36 && current(); check++)
            {
                if (Math.Abs((sourcePlayback.ActualPosition - target).TotalSeconds) <= tolerance) return;
                await Task.Delay(30);
            }
            if (current()) Console.WriteLine("Preview did not confirm the requested scrub position: " + target);
        }

        private void UpdateSourceSliderBounds()
        {
            updatingPlayhead = true;
            try
            {
                double maximum = SourceTimelineDuration.TotalMilliseconds;
                playerTimeSliderCustom.Maximum = maximum;
                playerTimeSliderCustom.CurrentSlider.Maximum = maximum;
                playerTimeSliderCustom.StartSlider.Maximum = maximum;
                playerTimeSliderCustom.EndSlider.Maximum = maximum;
            }
            finally { updatingPlayhead = false; }
        }

        private void DisplaySourcePlayhead(TimeSpan position)
        {
            updatingPlayhead = true;
            try { playerTimeSliderCustom.CurrentSlider.Value = position.TotalMilliseconds; }
            finally { updatingPlayhead = false; }
            DrawTimelineMarkers(position);
        }

        private static bool SpaceBelongsToControl(DependencyObject source)
        {
            for (var item = source; item != null; item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
                if (item is ButtonBase || item is Selector || item is System.Windows.Controls.MenuItem)
                    return true;
            return false;
        }
    }
}
