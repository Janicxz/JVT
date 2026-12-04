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
            return TryReadSliderPoint(playerTimeSliderCustom.CurrentSlider, e, out target);
        }

        private static bool TryReadSliderPoint(System.Windows.Controls.Slider slider, MouseEventArgs e, out TimeSpan target)
        {
            target = TimeSpan.Zero;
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
            // All gesture and playback properties belong to the WPF dispatcher.
            // The playback backend completes commands off-thread, and callers are not guaranteed
            // to have a DispatcherSynchronizationContext to capture.
            Func<bool> current = () => ReferenceEquals(sourceScrub, scrub) && CanScrubSource();
            try
            {
                long sent = -1;
                while (true)
                {
                    int phase = await Dispatcher.InvokeAsync(() => !current() ? -1 : sourcePlayback.IsPlaying ? 1 : 0)
                        .Task.ConfigureAwait(false);
                    if (phase < 0) break;
                    if (phase > 0 && !await AwaitScrubCommand(sourcePlayback.PauseAsync(current),
                        () => current() && sourcePlayback.IsPaused, "pause").ConfigureAwait(false))
                        break;

                    TimeSpan target = TimeSpan.Zero;
                    long revision = -1;
                    bool held = false;
                    bool pending = await Dispatcher.InvokeAsync(() =>
                    {
                        if (!current()) return false;
                        revision = scrub.Revision;
                        held = scrub.Held;
                        target = scrub.Target;
                        if (target == SourceTimelineDuration && sourcePlayback.FrameRate > 0)
                            target = HighlightSelection.Clamp(target - TimeSpan.FromSeconds(1 / sourcePlayback.FrameRate),
                                SourceTimelineDuration);
                        if (revision != sent) sourcePlayback.RequestSeek(target);
                        return true;
                    }).Task.ConfigureAwait(false);
                    if (!pending) break;
                    if (revision != sent && !held)
                        await WaitForScrubPositionAsync(target, () => current() && revision == scrub.Revision)
                            .ConfigureAwait(false);
                    sent = revision;

                    int next = await Dispatcher.InvokeAsync(() =>
                    {
                        if (!current()) return -1;
                        if (scrub.Held || revision != scrub.Revision) return 1;
                        return scrub.Resume ? 2 : 0;
                    }).Task.ConfigureAwait(false);
                    if (next <= 0) break;
                    if (next == 2)
                    {
                        await AwaitScrubCommand(sourcePlayback.PlayAsync(
                            () => current() && revision == scrub.Revision && !scrub.Held),
                            () => current() && sourcePlayback.IsPlaying, "resume").ConfigureAwait(false);
                        if (await Dispatcher.InvokeAsync(() => !current() || revision == scrub.Revision)
                            .Task.ConfigureAwait(false)) break;
                    }
                    await Task.Delay(33).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Console.WriteLine("Preview scrub interrupted: " + ex);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ReferenceEquals(sourceScrub, scrub)) return;
                        CancelSourceScrub();
                        if (CanScrubSource()) buttonPauseToggle.Content = sourcePlayback.IsPaused
                            ? UiText.Get("▶️ Resume") : UiText.Get("⏸ Pause");
                    }).Task.ConfigureAwait(false);
            }
        }

        private async Task<bool> AwaitScrubCommand(Task<bool> command, Func<bool> reached, string operation)
        {
            // The playback backend can publish the new state before its command task completes.
            // Observe either signal without sending a second command behind it.
            for (int attempt = 0; attempt < 120; attempt++)
            {
                if (await Dispatcher.InvokeAsync(reached).Task.ConfigureAwait(false)) return true;
                if (await Task.WhenAny(command, Task.Delay(50)).ConfigureAwait(false) == command)
                    return await command.ConfigureAwait(false);
            }
            Console.WriteLine("Preview did not acknowledge scrub " + operation + ".");
            return false;
        }

        private async Task WaitForScrubPositionAsync(TimeSpan target, Func<bool> current)
        {
            for (int check = 0; check < 36; check++)
            {
                bool finished = await Dispatcher.InvokeAsync(() =>
                {
                    if (!current()) return true;
                    double fps = sourcePlayback.FrameRate;
                    double tolerance = fps > 0 ? Math.Max(0.06, Math.Min(0.30, 1.0 / fps)) : 0.1;
                    return Math.Abs((sourcePlayback.ActualPosition - target).TotalSeconds) <= tolerance;
                }).Task.ConfigureAwait(false);
                if (finished) return;
                await Task.Delay(30).ConfigureAwait(false);
            }
            Console.WriteLine("Preview did not confirm the requested scrub position: " + target);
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
            SyncDetachedPlayhead(position);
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
