using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private readonly DispatcherTimer loopTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        private readonly DispatcherTimer fastCheckDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        private CancellationTokenSource keyRequest;
        private CancellationTokenSource fastCheck;
        private long[] verifiedKeys;
        private bool movingLoop;
        private bool loopWasPlaying;

        private void InitializePrecision()
        {
            loopRange.Checked += (s, e) => { loopWasPlaying = sourcePlayback.IsPlaying; loopTimer.Start(); };
            loopRange.Unchecked += (s, e) => { loopWasPlaying = false; loopTimer.Stop(); };
            loopTimer.Tick += async (s, e) => await ReadLoopAsync();
            previousKey.Click += (s, e) => NavigateKey(false);
            nextKey.Click += (s, e) => NavigateKey(true);
            snapKeys.Checked += (s, e) => precisionCut.Text = "";
            snapKeys.Unchecked += (s, e) => precisionCut.Text = "";
            checkFast.Click += (s, e) => RefreshFastCheck();
            fastCheckDelay.Tick += (s, e) => { fastCheckDelay.Stop(); RefreshFastCheck(); };
        }

        internal static bool ShouldLoop(bool enabled, bool running, long position, long start, long end)
        {
            return enabled && running && start >= 0 && end > start && (position < start || position >= end);
        }

        private async Task ReadLoopAsync()
        {
            if (!mediaReadyToPlay || currentClip == null || closing || movingLoop ||
                Mouse.LeftButton == MouseButtonState.Pressed || !sourcePlayback.IsOpen || stepping) return;
            var clip = currentClip;
            var position = sourcePlayback.ActualPosition;
            var ended = loopWasPlaying && sourcePlayback.HasEnded;
            loopWasPlaying = sourcePlayback.IsPlaying;
            long duration = sourcePlayback.Duration.Ticks;
            if (!ShouldLoop(loopRange.IsChecked == true, loopWasPlaying || ended, position.Ticks,
                clip.Start.Ticks, Math.Min(clip.End.Ticks, duration))) return;
            movingLoop = true;
            try
            {
                Func<bool> current = () => !closing && ReferenceEquals(clip, currentClip);
                bool sought = await sourcePlayback.SeekAsync(clip.Start, current).ConfigureAwait(false);
                var play = await Dispatcher.InvokeAsync(() => !closing && sought && ended && loopRange.IsChecked == true &&
                    ReferenceEquals(clip, currentClip) && !sourcePlayback.IsPlaying
                    ? sourcePlayback.PlayAsync(current) : Task.FromResult(true)).Task.ConfigureAwait(false);
                await play;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing) loopRange.IsChecked = false;
                    }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => { movingLoop = false; }).Task.ConfigureAwait(false);
            }
        }

        private void ResetPrecision()
        {
            keyRequest?.Cancel();
            keyRequest = null;
            fastCheck?.Cancel();
            fastCheck = null;
            fastCheckDelay.Stop();
            verifiedKeys = null;
            timelineSurface.KeyTicks = null;
            timelineSurface.InvalidateVisual();
            loopWasPlaying = false;
            precisionCut.Text = "";
            previousKey.IsEnabled = nextKey.IsEnabled = snapKeys.IsEnabled = checkFast.IsEnabled = false;
            fastStatus.Text = UiText.Get("Open a recording to verify keyframes.");
        }

        private async void ReadPrecisionSource()
        {
            ResetPrecision();
            var path = currentClip?.filePath;
            long sourceDuration = sourcePlayback.Duration.Ticks;
            if (closing || string.IsNullOrEmpty(path) || !mediaReadyToPlay || sourceDuration <= 0) return;
            var request = new CancellationTokenSource();
            keyRequest = request;
            var token = request.Token;
            fastStatus.Text = UiText.Get("Indexing verified keyframes…");
            try
            {
                var indexed = await Task.Run(() =>
                {
                    var ffmpeg = FFmpegRuntime.GetEncoderPath();
                    return KeyframeIndex.Load(path, Path.Combine(Path.GetDirectoryName(ffmpeg), "ffprobe.exe"), token);
                }, token).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    // The playback backend can clear its media metadata before the WPF window's Closing event runs.
                    // Publish only while the same source remains open; use its captured duration.
                    if (closing || !sourcePlayback.IsOpen || sourcePlayback.Duration <= TimeSpan.Zero ||
                        !string.Equals(path, currentClip?.filePath, StringComparison.OrdinalIgnoreCase) ||
                        !ReferenceEquals(keyRequest, request) || token.IsCancellationRequested) return;
                    verifiedKeys = indexed.Where(ticks => ticks < sourceDuration).ToArray();
                    timelineSurface.KeyTicks = verifiedKeys;
                    timelineSurface.InvalidateVisual();
                    previousKey.IsEnabled = nextKey.IsEnabled = snapKeys.IsEnabled = checkFast.IsEnabled = verifiedKeys.Length > 0;
                    if (verifiedKeys.Length == 0) fastStatus.Text = UiText.Get("Keyframes unavailable. Accurate cuts still work.");
                    else RefreshFastCheck();
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException ||
                ex is UnauthorizedAccessException || ex is OperationCanceledException || ex is System.ComponentModel.Win32Exception)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing && ReferenceEquals(keyRequest, request) && !token.IsCancellationRequested)
                            fastStatus.Text = UiText.Get("Keyframes unavailable. Accurate cuts still work.");
                    }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (ReferenceEquals(keyRequest, request)) keyRequest = null;
                        request.Dispose();
                    }).Task.ConfigureAwait(false);
            }
        }

        private void NavigateKey(bool forward)
        {
            if (currentClip == null || verifiedKeys == null) return;
            var ticks = KeyframeIndex.Adjacent(verifiedKeys, sourcePlayback.Position.Ticks, forward);
            if (ticks.HasValue) SeekClamped(TimeSpan.FromTicks(ticks.Value));
        }

        private TimeSpan ResolveCut(TimeSpan requested, bool start)
        {
            var resolved = requested;
            if (snapKeys.IsChecked == true && verifiedKeys != null)
            {
                long minimum = start ? 0 : currentClip.Start.Ticks + 1;
                long maximum = start ? currentClip.End.Ticks - 1 : sourcePlayback.Duration.Ticks;
                var value = KeyframeIndex.Nearest(verifiedKeys, requested.Ticks, minimum, maximum);
                if (value.HasValue) resolved = TimeSpan.FromTicks(value.Value);
            }
            precisionCut.Text = UiText.Format("{0} requested {1}; resolved {2}{3}",
                UiText.Get(start ? "In" : "Out"), PrecisionTime(requested),
                PrecisionTime(resolved), snapKeys.IsChecked == true && verifiedKeys != null &&
                Array.BinarySearch(verifiedKeys, resolved.Ticks) >= 0 ? UiText.Get(" · keyframe") : "");
            return resolved;
        }

        private static string PrecisionTime(TimeSpan time)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                (long)time.TotalMinutes, time.Seconds, time.Milliseconds);
        }

        private async void RefreshFastCheck()
        {
            fastCheck?.Cancel();
            fastCheck = null;
            if (closing || currentClip == null || verifiedKeys == null || verifiedKeys.Length == 0) return;
            var clip = currentClip.CopyForEditingOrExport();
            ExportPreset preset = sessionPreset;
            try { if (managerWindow != null) preset = managerWindow.SessionPreset(); }
            catch (InvalidDataException) { }
            if (preset == null)
            {
                string warning;
                var presets = ExportPresets.Load(ExportPresets.DefaultPath, out warning);
                preset = presets.Items.First(item => item.Name == presets.Active);
            }
            string reason = preset.Codec != "H.264" ? "the preset uses a different codec" :
                FastStreamCopy.EncodingReason(clip, preset.LimitMiB * 1048576L);
            if (reason != null)
            {
                fastStatus.Text = UiText.Format("Fast needs encoding: {0}.", UiText.Get(reason));
                return;
            }
            var request = new CancellationTokenSource();
            fastCheck = request;
            var token = request.Token;
            fastStatus.Text = UiText.Get("Checking Fast export prerequisites…");
            try
            {
                await Task.Run(() => new FastStreamCopy(FFmpegRuntime.GetEncoderPath(), null, token).CheckClip(clip), token)
                    .ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!closing && ReferenceEquals(fastCheck, request) && !token.IsCancellationRequested)
                        fastStatus.Text = UiText.Get("Fast start verified; output and merges are checked at export.");
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException ||
                ex is UnauthorizedAccessException || ex is OperationCanceledException || ex is System.ComponentModel.Win32Exception)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (closing || !ReferenceEquals(fastCheck, request) || token.IsCancellationRequested) return;
                        var key = KeyframeIndex.Nearest(verifiedKeys, clip.Start.Ticks, 0, long.MaxValue);
                        fastStatus.Text = UiText.Get(!key.HasValue || Math.Abs(key.Value - clip.Start.Ticks) >
                            TimeSpan.TicksPerMillisecond ? "Fast needs a verified in-point; Accurate preserves this cut." :
                            "Keyframe found, but Fast source checks failed; use Accurate.");
                    }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (ReferenceEquals(fastCheck, request)) fastCheck = null;
                        request.Dispose();
                    }).Task.ConfigureAwait(false);
            }
        }
    }
}
