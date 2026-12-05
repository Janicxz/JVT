using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private readonly DispatcherTimer timelineDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        private CancellationTokenSource timelineRequest;
        private string timelinePath;
        private long timelineLength;
        private bool timelineAudio;
        private bool restoringTimelineVisibility;

        private string TimelinePreferencePath
        {
            get
            {
                string layout = Path.GetFullPath(workspaceSettingsPath);
                string suffix = workspaceMode == WorkspaceMode.Simple ? "-timeline-simple.txt" : "-timeline-advanced.txt";
                return Path.Combine(Path.GetDirectoryName(layout), Path.GetFileNameWithoutExtension(layout) + suffix);
            }
        }

        private void InitializeVisualTimeline()
        {
            visualTimelineToggle.Checked += (s, e) => TimelineVisibilityChanged(true);
            visualTimelineToggle.Unchecked += (s, e) => TimelineVisibilityChanged(false);
            timelineEditClip.Click += (s, e) =>
            {
                if (managerWindow == null || managerWindow.dataGridClips.SelectedItem == null)
                {
                    timelineStatus.Text = UiText.Get("Select a clip in the queue.");
                    return;
                }
                managerWindow.ShowRangeEditor();
            };
            timelineZoomIn.Click += (s, e) => ZoomTimeline(0.5);
            timelineZoomOut.Click += (s, e) => ZoomTimeline(2);
            timelineBack.Click += (s, e) => PanTimeline(-1);
            timelineForward.Click += (s, e) => PanTimeline(1);
            timelineFit.Click += (s, e) => SetTimelineViewport(0, timelineLength);
            timelineSurface.ScrubStarted += BeginSourceScrub;
            timelineSurface.ScrubMoved += time => MoveSourceScrub(time, true);
            timelineSurface.ScrubCompleted += time => MoveSourceScrub(time, false);
            timelineSurface.MarkRequested += CommitTimelineMark;
            timelineDelay.Tick += async (s, e) =>
            {
                timelineDelay.Stop();
                await LoadVisualTimelineAsync();
            };
        }

        private void RestoreTimelineVisibility()
        {
            bool show = workspaceMode == WorkspaceMode.Advanced;
            try
            {
                string[] lines = File.ReadAllLines(TimelinePreferencePath);
                if (lines.Length == 2 && lines[0] == "JVT-timeline-1")
                {
                    if (lines[1] == "visible") show = true;
                    if (lines[1] == "hidden") show = false;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            restoringTimelineVisibility = true;
            try { visualTimelineToggle.IsChecked = show; }
            finally { restoringTimelineVisibility = false; }
        }

        private void TimelineVisibilityChanged(bool show)
        {
            ToggleVisualTimeline(show);
            if (restoringTimelineVisibility || workspaceSettingsPath == null) return;
            try
            {
                string path = TimelinePreferencePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllLines(temporary, new[] { "JVT-timeline-1", show ? "visible" : "hidden" });
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                workspaceStatus.Text = sessionStatus.Text = UiText.Get("Couldn't save the workspace layout: ") + ex.Message;
            }
        }

        private void ToggleVisualTimeline(bool show)
        {
            bool transferFocus = show ? playerTimeSliderCustom.IsKeyboardFocusWithin : timelineSurface.IsKeyboardFocused;
            if (sourceScrub?.Held == true) MoveSourceScrub(sourceScrub.Target, false);
            timelineSurface.CancelPointer();
            var slider = playerTimeSliderCustom.CurrentSlider;
            if (slider.IsMouseCaptured) slider.ReleaseMouseCapture();
            visualTimelinePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            playerTimeSliderCustom.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            if (transferFocus)
            {
                if (show) timelineSurface.Focus();
                else slider.Focus();
            }
            UpdateWorkspaceMinimums();
            if (show) ReadVisualTimelineSource();
            else ResetVisualTimeline();
        }

        private void StopTimelineRequest()
        {
            timelineDelay.Stop();
            if (timelineRequest != null)
            {
                timelineRequest.Cancel();
                timelineRequest = null;
            }
        }

        private void ResetVisualTimeline()
        {
            StopTimelineRequest();
            timelineSurface.CancelPointer();
            timelinePath = null;
            timelineLength = 0;
            timelineSurface.Preview = null;
            timelineSurface.ViewStart = timelineSurface.ViewEnd = timelineSurface.PlayTicks = 0;
            timelinePlayhead.Text = SequencePreviewWindow.Clock(TimeSpan.Zero);
            timelineSurface.InvalidateVisual();
            RefreshTimelineControls();
            timelineStatus.Text = UiText.Get("Open a recording to see thumbnails and its waveform.");
        }

        private void ReadVisualTimelineSource()
        {
            if (visualTimelineToggle.IsChecked != true || closing) return;
            if (!mediaReadyToPlay || SourceTimelineDuration <= TimeSpan.Zero || currentClip == null)
            {
                ResetVisualTimeline();
                return;
            }
            string path = currentClip.filePath;
            if (timelinePath == null || !string.Equals(path, timelinePath, StringComparison.OrdinalIgnoreCase) ||
                timelineLength != SourceTimelineDuration.Ticks)
            {
                timelinePath = path;
                timelineLength = SourceTimelineDuration.Ticks;
                timelineAudio = originalSourceAudio;
                SetTimelineViewport(0, timelineLength);
            }
            DrawTimelineMarkers(sourceScrub?.Target ?? sourcePlayback.Position);
        }

        private void DrawTimelineMarkers(TimeSpan position)
        {
            if (visualTimelineToggle.IsChecked != true || currentClip == null) return;
            timelineSurface.PlayTicks = position.Ticks;
            timelinePlayhead.Text = SequencePreviewWindow.Clock(position);
            timelineSurface.InTicks = currentClip.Start.Ticks;
            timelineSurface.OutTicks = currentClip.End.Ticks;
            timelineSurface.InvalidateVisual();
        }

        private void CommitTimelineMark(bool input, TimeSpan position)
        {
            if (!CanScrubSource() || !CheckActiveProxy() || sourceScrub != null) return;
            var cut = ResolveCut(HighlightSelection.Clamp(position, SourceTimelineDuration), input);
            var start = input ? cut : currentClip.Start;
            var end = input ? currentClip.End : cut;
            if (start >= end || (start == currentClip.Start && end == currentClip.End)) return;
            currentClip.EditRange(start, end, currentClip.thumbnail, editHistory, RestoreTrimView);
            UpdateRangeMarkers();
        }

        private void ZoomTimeline(double scale)
        {
            if (timelineLength <= 0) return;
            long previous = timelineSurface.ViewEnd - timelineSurface.ViewStart;
            long width = (long)Math.Min(timelineLength,
                Math.Max(Math.Min(TimeSpan.FromSeconds(1).Ticks, timelineLength), previous * scale));
            long center = timelineSurface.PlayTicks;
            if (center < timelineSurface.ViewStart || center > timelineSurface.ViewEnd)
                center = timelineSurface.ViewStart + previous / 2;
            long start = Math.Max(0, Math.Min(timelineLength - width, center - width / 2));
            SetTimelineViewport(start, start + width);
        }

        private void PanTimeline(int direction)
        {
            long width = timelineSurface.ViewEnd - timelineSurface.ViewStart;
            if (width <= 0) return;
            long start = Math.Max(0, Math.Min(timelineLength - width, timelineSurface.ViewStart + direction * (width / 2)));
            SetTimelineViewport(start, start + width);
        }

        private void SetTimelineViewport(long start, long end)
        {
            if (start == timelineSurface.ViewStart && end == timelineSurface.ViewEnd && timelineSurface.Preview != null) return;
            StopTimelineRequest();
            timelineSurface.ViewStart = start;
            timelineSurface.ViewEnd = end;
            timelineSurface.Preview = null;
            timelineSurface.InvalidateVisual();
            RefreshTimelineControls();
            if (string.IsNullOrEmpty(timelinePath) || end <= start) return;
            timelineStatus.Text = UiText.Get("Loading timeline preview…");
            timelineDelay.Start();
        }

        private void RefreshTimelineControls()
        {
            long span = timelineSurface.ViewEnd - timelineSurface.ViewStart;
            timelineZoomIn.IsEnabled = timelineLength > 0 && span > TimeSpan.TicksPerSecond;
            timelineZoomOut.IsEnabled = timelineFit.IsEnabled = timelineLength > 0 && span < timelineLength;
            timelineBack.IsEnabled = timelineSurface.ViewStart > 0;
            timelineForward.IsEnabled = timelineSurface.ViewEnd < timelineLength;
            timelineVisibleRange.Text = SequencePreviewWindow.Clock(TimeSpan.FromTicks(timelineSurface.ViewStart)) + " – " +
                SequencePreviewWindow.Clock(TimeSpan.FromTicks(timelineSurface.ViewEnd));
        }

        private async Task LoadVisualTimelineAsync()
        {
            if (closing || visualTimelineToggle.IsChecked != true || timelinePath == null) return;
            var request = new CancellationTokenSource();
            timelineRequest = request;
            var token = request.Token;
            var path = timelinePath;
            var start = timelineSurface.ViewStart;
            var end = timelineSurface.ViewEnd;
            var audio = timelineAudio;
            try
            {
                var preview = await Task.Run(() => TimelineSampler.Load(path, start, end, audio, token), token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !ReferenceEquals(timelineRequest, request) || closing) return;
                    timelineSurface.Preview = preview;
                    timelineSurface.InvalidateVisual();
                    bool thumbnails = preview.Frames.Any(frame => frame != null);
                    bool measured = preview.Peaks.Any(peak => peak >= 0);
                    timelineStatus.Text = !thumbnails && !measured ? UiText.Get("No preview samples could be decoded.")
                        : !audio ? UiText.Get("No audio stream · click or drag to seek")
                        : !measured ? UiText.Get("No audio samples decoded · click or drag to seek")
                        : preview.Peaks.All(peak => peak <= 0) ? UiText.Get("Silent waveform · click or drag to seek")
                        : end - start > TimeSpan.FromSeconds(24).Ticks ? UiText.Get("Sampled waveform · zoom in for detail")
                        : UiText.Get("Click or drag to seek · green = cut range");
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (ReferenceEquals(timelineRequest, request) && !closing)
                        timelineStatus.Text = UiText.Get("Couldn't load timeline: ") + ex.Message;
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (ReferenceEquals(timelineRequest, request)) timelineRequest = null;
                        request.Dispose();
                    }).Task.ConfigureAwait(false);
                else request.Dispose();
            }
        }
    }
}
