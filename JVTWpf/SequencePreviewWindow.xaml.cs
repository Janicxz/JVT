using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using GongSolutions.Wpf.DragDrop;

namespace JVTWpf
{
    internal sealed class SequenceRow
    {
        internal readonly VideoClip Clip;
        internal readonly TimeSpan Offset;
        internal readonly TimeSpan Length;
        internal readonly bool Available;
        public string Title { get; private set; }
        public string Details { get; private set; }

        internal SequenceRow(VideoClip clip, TimeSpan offset, int number)
        {
            Clip = clip;
            Offset = offset;
            Length = clip.Start >= TimeSpan.Zero && clip.End > clip.Start ? clip.End - clip.Start : TimeSpan.Zero;
            Available = Length > TimeSpan.Zero && File.Exists(clip.filePath);
            Title = number + ". " + (clip.OutputName ?? Path.GetFileName(clip.filePath));
            Details = SequencePreviewWindow.Clock(Offset) + "  ·  " + SequencePreviewWindow.Clock(Length) +
                (Length == TimeSpan.Zero ? "  ·  " + UiText.Get("Invalid trim") : Available ? "" : "  ·  " + UiText.Get("Missing recording"));
        }

        internal static List<SequenceRow> Build(IEnumerable<VideoClip> clips, bool mergeOnly)
        {
            var rows = new List<SequenceRow>();
            TimeSpan offset = TimeSpan.Zero;
            foreach (var clip in clips.Where(item => !mergeOnly || item.Merge))
            {
                var row = new SequenceRow(clip, offset, rows.Count + 1);
                rows.Add(row);
                offset += row.Length;
            }
            return rows;
        }
    }

    public partial class SequencePreviewWindow : Window
    {
        private readonly ObservableCollection<VideoClip> queue;
        private readonly ClipEditHistory history;
        private readonly HashSet<VideoClip> observed = new HashSet<VideoClip>();
        private readonly DispatcherTimer playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        private readonly DispatcherTimer seekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        private List<SequenceRow> rows = new List<SequenceRow>();
        private SequenceRow active;
        private TimeSpan total, position, boundary;
        private string openPath;
        private bool moving, playing, sliderUpdate, closing, rebuilding;
        private string skipNotice;
        private readonly HashSet<VideoClip> unreadable = new HashSet<VideoClip>();
        private int revision;

        internal event Action<bool> StoryboardStateChanged = delegate { };
        internal event Action<VideoClip> StoryboardSelectionChanged = delegate { };
        internal bool StoryboardMergeOnly { get { return sequenceMergeOnly.IsChecked == true; } }
        internal StoryboardPosition StoryboardPlayhead
        {
            get
            {
                var current = active ?? rows.LastOrDefault(r => r.Length > TimeSpan.Zero && r.Offset <= position);
                if (current == null) return null;
                return new StoryboardPosition(current.Clip, current.Clip.Start +
                    Max(TimeSpan.Zero, Min(current.Length, position - current.Offset)));
            }
        }

        internal void SelectStoryboardClip(VideoClip clip)
        {
            var row = rows.Find(r => ReferenceEquals(r.Clip, clip));
            if (row != null && row != Selected) sequenceRows.SelectedItem = row;
        }

        internal Task SeekStoryboard(StoryboardPosition point)
        {
            var row = rows.Find(r => ReferenceEquals(r.Clip, point.Clip));
            if (row == null || !row.Available) return Task.CompletedTask;
            SelectStoryboardClip(point.Clip);
            return MoveTo(row.Offset + Max(TimeSpan.Zero, Min(row.Length, point.Source - row.Clip.Start)), playing);
        }

        internal SequencePreviewWindow(ObservableCollection<VideoClip> queue)
        {
            InitializeComponent();
            this.queue = queue;
            history = (queue as EditingQueue)?.History;
            sequenceMergeOnly.IsChecked = queue.Any(item => item.Merge);
            sequenceMergeOnly.Checked += (s, e) => Rebuild();
            sequenceMergeOnly.Unchecked += (s, e) => Rebuild();
            sequenceRows.SelectionChanged += (s, e) =>
            {
                RefreshSelection();
                if (!rebuilding) StoryboardSelectionChanged(Selected?.Clip);
            };
            sequenceRows.MouseDoubleClick += async (s, e) => await JumpToSelection();
            sequenceJump.Click += async (s, e) => await JumpToSelection();
            sequencePlay.Click += async (s, e) => await TogglePlayback();
            sequenceRemove.Click += (s, e) => RemoveSelected();
            sequenceUp.Click += (s, e) => Nudge(-1);
            sequenceDown.Click += (s, e) => Nudge(1);
            sequenceTrim.Click += (s, e) => ApplyTrim();
            sequenceSeek.ValueChanged += (s, e) =>
            {
                if (sliderUpdate || moving || rebuilding) return;
                seekTimer.Stop();
                seekTimer.Start();
            };
            seekTimer.Tick += async (s, e) =>
            {
                seekTimer.Stop();
                await MoveTo(TimeSpan.FromSeconds(sequenceSeek.Value), playing);
            };
            playbackTimer.Tick += async (s, e) => await ReadPlayback();
            GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(sequenceRows, new TimelineDrop(this));
            PreviewKeyDown += OnPreviewKeyDown;
            queue.CollectionChanged += QueueChanged;
            Closed += OnClosed;
            ShortcutMap.Changed += RefreshShortcutLabel;
            Closed += (sender, args) => ShortcutMap.Changed -= RefreshShortcutLabel;
            RefreshShortcutLabel();
            ObserveQueue();
            Rebuild();
        }

        // A live FFME surface stays in its original host. Dock this content before
        // the Window has ever been shown, and close its playback before removing it.
        internal FrameworkElement TakeContentForDock()
        {
            var root = (FrameworkElement)Content;
            Content = null;
            root.PreviewKeyDown += OnPreviewKeyDown;
            return root;
        }

        internal static string Clock(TimeSpan time)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:00}", (long)time.TotalMinutes,
                time.Seconds, time.Milliseconds / 10);
        }

        private SequenceRow Selected { get { return sequenceRows.SelectedItem as SequenceRow; } }

        private void ObserveQueue()
        {
            var current = new HashSet<VideoClip>(queue);
            foreach (var clip in observed.Where(clip => !current.Contains(clip)).ToArray())
            {
                clip.PropertyChanged -= ClipChanged;
                observed.Remove(clip);
            }
            foreach (var clip in current)
                if (observed.Add(clip)) clip.PropertyChanged += ClipChanged;
        }

        private void QueueChanged(object sender, NotifyCollectionChangedEventArgs args)
        {
            ObserveQueue();
            Rebuild();
        }

        private void ClipChanged(object sender, PropertyChangedEventArgs args)
        {
            // EditRange raises both Start and End after updating the complete range.
            if (args.PropertyName == nameof(VideoClip.Length) ||
                args.PropertyName == nameof(VideoClip.Merge) || args.PropertyName == nameof(VideoClip.OutputName) ||
                args.PropertyName == nameof(VideoClip.filePath))
                Rebuild();
        }

        private void Rebuild()
        {
            if (closing) return;
            revision++;
            seekTimer.Stop();
            var wasMoving = moving;
            var selected = Selected?.Clip;
            var previous = active;
            var sourcePosition = previous == null ? TimeSpan.Zero : previous.Clip.Start + (position - previous.Offset);
            var keepPlaying = playing && !wasMoving;
            playing = false;
            playbackTimer.Stop();
            skipNotice = null;
            unreadable.Clear();
            rebuilding = true;
            try
            {
                rows = SequenceRow.Build(queue, sequenceMergeOnly.IsChecked == true);
                total = rows.Count == 0 ? TimeSpan.Zero : rows.Last().Offset + rows.Last().Length;
                sequenceRows.ItemsSource = rows;
                sequenceRows.SelectedItem = rows.Find(row => ReferenceEquals(row.Clip, selected)) ?? rows.FirstOrDefault();
                var next = rows.Find(row => ReferenceEquals(row.Clip, previous?.Clip) && row.Available);
                // Editing pauses preview. Restart at the active cut with fresh bounds.
                active = null;
                position = next == null ? TimeSpan.Zero : next.Offset +
                    Max(TimeSpan.Zero, Min(next.Length, sourcePosition - next.Clip.Start));
                if (keepPlaying && sequencePlayer.IsOpen) sequencePlayer.Pause();
                UpdateStatus();
            }
            finally { rebuilding = false; }
            DrawPosition();
            RefreshControls();
            StoryboardStateChanged(true);
        }

        private void UpdateStatus()
        {
            int missing = rows.Count(row => row.Length > TimeSpan.Zero && !row.Available);
            int invalid = rows.Count(row => row.Length == TimeSpan.Zero);
            sequenceStatus.Text = skipNotice ?? (rows.Count == 0 ? UiText.Get("No clips in this view.")
                : missing > 0 || invalid > 0 ? UiText.Format("{0} missing, {1} invalid · unavailable clips are skipped.", missing, invalid)
                : UiText.Get("Preview cuts only · uses source audio. Changes apply to the clip queue."));
        }

        private void DrawPosition()
        {
            sliderUpdate = true;
            try
            {
                sequenceSeek.Maximum = Math.Max(0.001, total.TotalSeconds);
                sequenceSeek.Value = Math.Max(0, Math.Min(position.TotalSeconds, total.TotalSeconds));
                sequenceTime.Text = Clock(position) + " / " + Clock(total);
                sequenceActive.Text = active == null ? UiText.Get("No active clip") : active.Title;
            }
            finally { sliderUpdate = false; }
            StoryboardStateChanged(false);
        }

        private void RefreshSelection()
        {
            var row = Selected;
            sequenceStart.Text = row == null ? "" : row.Clip.Start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            sequenceEnd.Text = row == null ? "" : row.Clip.End.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            RefreshControls();
        }

        private void RefreshControls()
        {
            int selected = rows.IndexOf(Selected);
            bool ready = !moving && !closing;
            sequencePlay.Content = playing ? UiText.Get("Pause") : UiText.Get("Play");
            sequencePlay.IsEnabled = ready && rows.Any(row => row.Available);
            sequenceSeek.IsEnabled = ready && rows.Any(row => row.Available);
            sequenceRows.IsEnabled = sequenceMergeOnly.IsEnabled = ready;
            sequenceJump.IsEnabled = ready && Selected?.Available == true;
            sequenceUp.IsEnabled = ready && selected > 0;
            sequenceDown.IsEnabled = ready && selected >= 0 && selected < rows.Count - 1;
            sequenceRemove.IsEnabled = sequenceTrim.IsEnabled = ready && selected >= 0;
        }

        private void RemoveSelected()
        {
            if (!moving && Selected != null) queue.Remove(Selected.Clip);
        }

        private void ApplyTrim()
        {
            var row = Selected;
            if (moving || row == null) return;
            double start, end;
            if (!double.TryParse(sequenceStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out start) ||
                !double.TryParse(sequenceEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out end) ||
                !(start >= 0 && end > start && end < TimeSpan.MaxValue.TotalSeconds))
            {
                sequenceStatus.Text = UiText.Get("Enter a non-negative in-point and a later out-point in seconds.");
                return;
            }
            if (TimeSpan.FromSeconds(end) <= TimeSpan.FromSeconds(start))
            {
                sequenceStatus.Text = UiText.Get("The out-point must be at least one millisecond after the in-point.");
                return;
            }
            if (sequencePlayer.IsOpen && string.Equals(openPath, row.Clip.filePath, StringComparison.OrdinalIgnoreCase) &&
                TimeSpan.FromSeconds(end) > sequencePlayer.MediaInfo.Duration)
            {
                sequenceStatus.Text = UiText.Get("The out-point is past the end of the recording.");
                return;
            }
            row.Clip.EditRange(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), row.Clip.thumbnail, history);
        }

        private void Nudge(int offset)
        {
            int source = rows.IndexOf(Selected);
            if (source < 0 || source + offset < 0 || source + offset >= rows.Count) return;
            MoveRow(Selected, rows[source + offset]);
        }

        private void MoveRow(SequenceRow from, SequenceRow to)
        {
            if (moving || from == null || to == null || ReferenceEquals(from, to)) return;
            int oldIndex = queue.IndexOf(from.Clip), newIndex = queue.IndexOf(to.Clip);
            if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex) return;
            queue.Move(oldIndex, newIndex);
            sequenceRows.SelectedItem = rows.Find(row => ReferenceEquals(row.Clip, from.Clip));
        }

        private sealed class TimelineDrop : DefaultDropHandler
        {
            private readonly SequencePreviewWindow owner;
            internal TimelineDrop(SequencePreviewWindow owner) { this.owner = owner; }
            public override void DragOver(IDropInfo drop)
            {
                if (!owner.moving && drop.Data is SequenceRow row && owner.rows.Contains(row))
                {
                    drop.Effects = DragDropEffects.Move;
                    drop.DropTargetAdorner = DropTargetAdorners.Insert;
                }
            }
            public override void Drop(IDropInfo drop)
            {
                var row = drop.Data as SequenceRow;
                if (row == null) return;
                int index = owner.rows.IndexOf(row);
                int destination = drop.UnfilteredInsertIndex;
                if (index < 0) return;
                if (index < destination) destination--;
                if (destination >= 0 && destination < owner.rows.Count)
                    owner.MoveRow(row, owner.rows[destination]);
            }
        }

        private void RefreshShortcutLabel()
        {
            sequencePlay.ToolTip = ShortcutMap.Current.Label(EditorCommand.TogglePlayback);
        }

        private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var command = ShortcutMap.Current.Find(e);
            if (command == EditorCommand.TogglePlayback)
            {
                e.Handled = true;
                if (!e.IsRepeat && sequencePlay.IsEnabled) await TogglePlayback();
            }
            else if (!moving && history != null && (command == EditorCommand.Undo || command == EditorCommand.Redo))
            {
                e.Handled = true;
                if (!e.IsRepeat)
                {
                    if (command == EditorCommand.Undo) history.Undo();
                    else history.Redo();
                }
            }
        }

        private Task JumpToSelection()
        {
            var row = Selected;
            return row != null && row.Available ? MoveTo(row.Offset, playing) : Task.CompletedTask;
        }

        private async Task TogglePlayback()
        {
            if (moving || closing) return;
            if (!playing)
            {
                await MoveTo(position >= total ? TimeSpan.Zero : position, true);
                return;
            }
            playing = false;
            playbackTimer.Stop();
            RefreshControls();
            try { await Command(() => sequencePlayer.Pause()).ConfigureAwait(false); }
            catch (Exception ex) { await ShowPlaybackError(ex).ConfigureAwait(false); }
        }

        private async Task ReadPlayback()
        {
            if (!playing || moving || active == null || closing) return;
            if (seekTimer.IsEnabled || Mouse.LeftButton == MouseButtonState.Pressed) return;
            var mediaPosition = sequencePlayer.ActualPosition ?? sequencePlayer.Position;
            if (mediaPosition >= boundary || sequencePlayer.HasMediaEnded)
            {
                await MoveTo(active.Offset + active.Length, true);
                return;
            }
            position = active.Offset + Max(TimeSpan.Zero, Min(active.Length, mediaPosition - active.Clip.Start));
            DrawPosition();
        }

        private async Task<bool> Command(Func<ConfiguredTaskAwaitable<bool>> command)
        {
            var operation = await Dispatcher.InvokeAsync(() => closing ? Task.FromResult(false).ConfigureAwait(false) : command()).Task.ConfigureAwait(false);
            return await operation;
        }

        private async Task<bool> OpenReady(string path)
        {
            // The Open command finishes before the connector finishes loading and raises MediaReady.
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler handler = (s, e) => ready.TrySetResult(true);
            await Dispatcher.InvokeAsync(() => sequencePlayer.MediaReady += handler).Task.ConfigureAwait(false);
            try
            {
                if (!await Command(() => sequencePlayer.Open(new Uri(path, UriKind.Absolute))).ConfigureAwait(false))
                    return false;
                return await Task.WhenAny(ready.Task, Task.Delay(6000)).ConfigureAwait(false) == ready.Task;
            }
            finally
            {
                await Dispatcher.InvokeAsync(() => sequencePlayer.MediaReady -= handler).Task.ConfigureAwait(false);
            }
        }

        private async Task<bool> SeekReady(TimeSpan target, int version)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (await Dispatcher.InvokeAsync(() => closing || version != revision).Task.ConfigureAwait(false)) return false;
                var accepted = await Command(() => sequencePlayer.Seek(target)).ConfigureAwait(false);
                if (accepted)
                {
                    for (int check = 0; check < 15; check++)
                    {
                        if (await Dispatcher.InvokeAsync(() => closing || version != revision).Task.ConfigureAwait(false)) return false;
                        var reached = await Dispatcher.InvokeAsync(() =>
                        {
                            var at = sequencePlayer.ActualPosition ?? sequencePlayer.Position;
                            var fps = sequencePlayer.VideoFrameRate;
                            double tolerance = fps > 0 ? Math.Max(0.06, Math.Min(0.30, 1.0 / fps)) : 0.1;
                            return !sequencePlayer.IsSeeking && Math.Abs((at - target).TotalSeconds) <= tolerance;
                        }).Task.ConfigureAwait(false);
                        if (reached) return true;
                        await Task.Delay(40).ConfigureAwait(false);
                    }
                }
                else await Task.Delay(60).ConfigureAwait(false);
            }
            return false;
        }

        internal async Task MoveTo(TimeSpan target, bool resume)
        {
            if (moving || closing) return;
            moving = true;
            int version = revision;
            seekTimer.Stop();
            playbackTimer.Stop();
            var candidates = rows.Where(row => row.Length > TimeSpan.Zero && target < row.Offset + row.Length).ToArray();
            RefreshControls();
            try
            {
                await Command(() => sequencePlayer.IsOpen ? sequencePlayer.Pause() : Task.FromResult(true).ConfigureAwait(false)).ConfigureAwait(false);
                foreach (var row in candidates)
                {
                    if (await Dispatcher.InvokeAsync(() => closing || version != revision).Task.ConfigureAwait(false)) return;
                    if (!row.Available || await Dispatcher.InvokeAsync(() => unreadable.Contains(row.Clip)).Task.ConfigureAwait(false))
                    {
                        await MarkSkipped(row, UiText.Get("Skipped an unavailable recording: "), version).ConfigureAwait(false);
                        continue;
                    }
                    string path = row.Clip.filePath;
                    var start = row.Clip.Start;
                    var end = row.Clip.End;
                    var offset = Max(TimeSpan.Zero, target - row.Offset);
                    bool same = await Dispatcher.InvokeAsync(() => sequencePlayer.IsOpen &&
                        string.Equals(openPath, path, StringComparison.OrdinalIgnoreCase)).Task.ConfigureAwait(false);
                    bool open = same;
                    if (!same)
                    {
                        await Command(() => sequencePlayer.IsOpen ? sequencePlayer.Close() : Task.FromResult(true).ConfigureAwait(false)).ConfigureAwait(false);
                        open = await OpenReady(path).ConfigureAwait(false);
                        await Dispatcher.InvokeAsync(() => openPath = open ? path : null).Task.ConfigureAwait(false);
                    }
                    var duration = await Dispatcher.InvokeAsync(() => open && sequencePlayer.HasVideo
                        ? sequencePlayer.MediaInfo.Duration : TimeSpan.Zero).Task.ConfigureAwait(false);
                    if (!open || duration <= start + offset)
                    {
                        await MarkSkipped(row, UiText.Get("Skipped an unreadable or shorter-than-expected recording: "), version).ConfigureAwait(false);
                        continue;
                    }
                    if (!await SeekReady(start + offset, version).ConfigureAwait(false))
                    {
                        await MarkSkipped(row, UiText.Get("Skipped a recording that could not seek: "), version).ConfigureAwait(false);
                        continue;
                    }
                    bool began = false;
                    if (resume)
                    {
                        began = await Command(() => version == revision ? sequencePlayer.Play() :
                            Task.FromResult(false).ConfigureAwait(false)).ConfigureAwait(false);
                        if (!began)
                        {
                            await MarkSkipped(row, UiText.Get("Skipped a recording that could not play: "), version).ConfigureAwait(false);
                            continue;
                        }
                    }
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (closing || version != revision)
                        {
                            if (!closing) sequencePlayer.Pause();
                            return;
                        }
                        active = row;
                        boundary = Min(end, duration);
                        position = row.Offset + offset;
                        playing = began;
                        sequenceRows.SelectedItem = row;
                        sequenceRows.ScrollIntoView(row);
                        DrawPosition();
                        UpdateStatus();
                        if (playing) playbackTimer.Start();
                    }).Task.ConfigureAwait(false);
                    return;
                }
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || version != revision) return;
                    active = null;
                    playing = false;
                    position = total;
                    DrawPosition();
                    UpdateStatus();
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) { await ShowPlaybackError(ex).ConfigureAwait(false); }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    moving = false;
                    if (!closing) RefreshControls();
                }).Task.ConfigureAwait(false);
            }
        }

        private Task MarkSkipped(SequenceRow row, string message, int version)
        {
            return Dispatcher.InvokeAsync(() =>
            {
                if (closing || version != revision) return;
                unreadable.Add(row.Clip);
                skipNotice = message + row.Title;
            }).Task;
        }

        private Task ShowPlaybackError(Exception error)
        {
            return Dispatcher.InvokeAsync(() =>
            {
                if (closing) return;
                playing = false;
                playbackTimer.Stop();
                sequenceStatus.Text = UiText.Get("Couldn't preview this recording: ") + error.Message;
                RefreshControls();
            }).Task;
        }

        private Task closingPlayback;

        internal Task StopPlayback()
        {
            return closingPlayback ?? (closingPlayback = StopPlaybackCore());
        }

        private async void OnClosed(object sender, EventArgs e)
        {
            await StopPlayback();
        }

        private async Task StopPlaybackCore()
        {
            closing = true;
            playbackTimer.Stop();
            seekTimer.Stop();
            queue.CollectionChanged -= QueueChanged;
            foreach (var clip in observed) clip.PropertyChanged -= ClipChanged;
            try { await sequencePlayer.Close(); }
            catch (InvalidOperationException) { }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => sequencePlayer.Dispose()).Task.ConfigureAwait(false);
            }
        }

        private static TimeSpan Min(TimeSpan a, TimeSpan b) { return a < b ? a : b; }
        private static TimeSpan Max(TimeSpan a, TimeSpan b) { return a > b ? a : b; }
    }
}
