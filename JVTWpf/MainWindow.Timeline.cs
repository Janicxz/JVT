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
        private bool timelineAudio, timelineUpdatingTrackList;
        private WaveformTrack[] timelineTracks;
        private (long Length, long Modified)? timelineTrackStamp;
        private int? timelineSelectedTrack;

        private sealed class WaveformTrack
        {
            internal WaveformTrack(AudioStream audio)
            {
                Index = audio.Index;
                Label = $"#{audio.Index} · {audio.Label}";
            }

            internal int Index { get; }
            public string Label { get; }
        }

        private void UpdateTimelineTracks(WaveformTrack[] tracks, int? selectedTrack,
            (long Length, long Modified)? stamp = null)
        {
            timelineUpdatingTrackList = true;
            try
            {
                timelineTracks = tracks;
                timelineTrackStamp = stamp;
                timelineSelectedTrack = selectedTrack;
                timelineWaveformTrack.ItemsSource = tracks;
                timelineWaveformTrack.SelectedItem = tracks?.FirstOrDefault(track => track.Index == selectedTrack);
                timelineWaveformTrack.Visibility = tracks?.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { timelineUpdatingTrackList = false; }
        }

        private static AudioStream[] DiscoverWaveformTracks(string path, CancellationToken token)
        {
            try { return AudioMixer.Probe(path, token); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception ||
                ex is System.Runtime.Serialization.SerializationException)
            {
                // A missing/failing ffprobe should not remove the video timeline or the existing first-track fallback.
                return null;
            }
        }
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
            timelineWaveformTrack.SelectionChanged += (s, e) =>
            {
                var track = timelineWaveformTrack.SelectedItem as WaveformTrack;
                if (timelineUpdatingTrackList || track == null || timelineSelectedTrack == track.Index) return;
                timelineSelectedTrack = track.Index;
                SetTimelineViewport(timelineSurface.ViewStart, timelineSurface.ViewEnd, reload: true);
            };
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
            UpdateTimelineTracks(null, null);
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
                UpdateTimelineTracks(null, null);
                SetTimelineViewport(0, timelineLength, reload: true);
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

        private void SetTimelineViewport(long start, long end, bool reload = false)
        {
            if (!reload && start == timelineSurface.ViewStart && end == timelineSurface.ViewEnd && timelineSurface.Preview != null) return;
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
            var audioFallback = timelineAudio;
            var sourceHasAudio = originalSourceAudio;
            var previousStamp = timelineTrackStamp;
            var knownTracks = timelineTracks != null;
            var trackIndex = timelineSelectedTrack;
            AudioStream[] discovered = null;
            (long Length, long Modified) stamp = default;
            bool needsDiscovery = false, audio = false;
            try
            {
                var preview = await Task.Run(() =>
                {
                    var file = new FileInfo(path);
                    stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                    needsDiscovery = !knownTracks || previousStamp != stamp;
                    if (needsDiscovery)
                    {
                        discovered = DiscoverWaveformTracks(path, token);
                        if (discovered == null || !trackIndex.HasValue || !discovered.Any(track => track.Index == trackIndex.Value))
                            trackIndex = discovered?.FirstOrDefault(track => track.Index >= 0)?.Index;
                    }
                    // An empty discovery is authoritative. A failed discovery falls back to the first audio stream.
                    audio = trackIndex.HasValue || (needsDiscovery ? discovered == null && sourceHasAudio : audioFallback);
                    return trackIndex.HasValue ? TimelineSampler.LoadTrack(path, start, end, trackIndex.Value, token) :
                        TimelineSampler.Load(path, start, end, audio, token);
                }, token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || !ReferenceEquals(timelineRequest, request) || closing) return;
                    if (needsDiscovery)
                    {
                        // Future viewports use the selected track or the existing first-track fallback.
                        timelineAudio = audio;
                        var tracks = discovered?.Where(track => track.Index >= 0).DistinctBy(track => track.Index)
                            .Select(track => new WaveformTrack(track)).ToArray() ?? Array.Empty<WaveformTrack>();
                        UpdateTimelineTracks(tracks, trackIndex, stamp);
                    }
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
