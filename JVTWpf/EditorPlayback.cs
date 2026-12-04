using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Input;
#if !JVT_FLYLEAF_EVALUATION
using Unosquare.FFME;
#endif

namespace JVTWpf
{
    // WPF owns the surface and its placement. The editor owns clip ranges, the
    // timeline and sequence revisions. Neither owns native playback commands.
    internal interface IEditorPlayback
    {
        event EventHandler Opening;
        event EventHandler Ready;
        event EventHandler Failed;
        FrameworkElement View { get; }
        bool CanMirrorVisual { get; }
        int VideoWidth { get; }
        int VideoHeight { get; }
        BitmapSource Snapshot(int width = 0);
        bool UndockNative();
        void DockNative();
        bool IsNativeDetached { get; }
        void BindNativeInput(KeyEventHandler keys, DragEventHandler dropped, Action docked);
        event Action<TimeSpan> PositionChanged;
        bool IsOpen { get; }
        bool IsPaused { get; }
        bool IsSeeking { get; }
        bool IsPlaying { get; }
        bool HasVideo { get; }
        bool HasAudio { get; }
        bool HasEnded { get; }
        TimeSpan Position { get; }
        TimeSpan ActualPosition { get; }
        TimeSpan Duration { get; }
        double FrameRate { get; }
        string MediaPath { get; }
        string VideoCodec { get; }
        int StreamCount { get; }
        double Speed { get; set; }
        double Volume { get; set; }
        void EnableSourceLoop();
        void OpenSource(string path, bool paused = false);
        void RequestSeek(TimeSpan target);
        Task<bool> OpenReadyAsync(string path);
        Task<bool> SeekAsync(TimeSpan target, Func<bool> isCurrent);
        Task<bool> SeekReadyAsync(TimeSpan target, Func<bool> isCurrent);
        Task<bool> PauseAsync(Func<bool> isCurrent = null);
        Task<bool> PlayAsync(Func<bool> isCurrent = null);
        Task<bool> StepAsync(bool forward);
        Task<bool> CloseAsync();
        Task ReleaseAsync();
    }

    internal static class EditorPlayback
    {
        internal static IEditorPlayback Create(bool startPaused)
        {
#if JVT_FLYLEAF_EVALUATION
            return new FlyleafEditorPlayback(startPaused);
#else
            return new FfmeEditorPlayback(new MediaElement
            {
                LoadedBehavior = startPaused ? Unosquare.FFME.Common.MediaPlaybackState.Pause : Unosquare.FFME.Common.MediaPlaybackState.Play,
                UnloadedBehavior = Unosquare.FFME.Common.MediaPlaybackState.Manual,
                Stretch = System.Windows.Media.Stretch.Uniform
            });
#endif
        }
    }

#if !JVT_FLYLEAF_EVALUATION
    internal sealed class FfmeEditorPlayback : IEditorPlayback
    {
        private readonly MediaElement player;
        private readonly Dispatcher dispatcher;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private Task releasing;
        private bool retiring;

        internal FfmeEditorPlayback(MediaElement player)
        {
            this.player = player;
            dispatcher = player.Dispatcher;
            player.MediaOpening += OnOpening;
            player.MediaReady += OnReady;
            player.MediaFailed += (s, e) => { if (!retiring) Failed(this, EventArgs.Empty); };
            player.PositionChanged += OnPositionChanged;
        }

        public event EventHandler Opening = delegate { };
        public event EventHandler Ready = delegate { };
        public event EventHandler Failed = delegate { };
        public FrameworkElement View { get { return player; } }
        public bool CanMirrorVisual { get { return true; } }
        public int VideoWidth { get { return (int)player.NaturalVideoWidth; } }
        public int VideoHeight { get { return (int)player.NaturalVideoHeight; } }
        public BitmapSource Snapshot(int width = 0) { return null; }
        public bool UndockNative() { return false; }
        public void DockNative() { }
        public bool IsNativeDetached { get { return false; } }
        public void BindNativeInput(KeyEventHandler keys, DragEventHandler dropped, Action docked) { }
        public event Action<TimeSpan> PositionChanged = delegate { };

        public bool IsOpen { get { return player.IsOpen; } }
        public bool IsPaused { get { return player.IsPaused; } }
        public bool IsSeeking { get { return player.IsSeeking; } }
        public bool IsPlaying { get { return player.IsPlaying; } }
        public bool HasVideo { get { return player.HasVideo; } }
        public bool HasAudio { get { return player.HasAudio; } }
        public bool HasEnded { get { return player.HasMediaEnded; } }
        public TimeSpan Position { get { return player.Position; } }
        public TimeSpan ActualPosition { get { return player.ActualPosition ?? player.Position; } }
        public TimeSpan Duration { get { return player.MediaInfo?.Duration ?? TimeSpan.Zero; } }
        public double FrameRate { get { return player.VideoFrameRate; } }
        public string MediaPath { get { return player.MediaInfo?.MediaSource; } }
        public string VideoCodec { get { return player.VideoCodec; } }
        public int StreamCount { get { return player.MediaInfo?.Streams?.Count ?? 0; } }
        public double Speed { get { return player.SpeedRatio; } set { player.SpeedRatio = value; } }
        public double Volume { get { return player.Volume; } set { player.Volume = value; } }

        public void EnableSourceLoop() { player.LoopingBehavior = Unosquare.FFME.Common.MediaPlaybackState.Play; }

        public void OpenSource(string path, bool paused = false)
        {
            // In FFME 4.1 the Source setter opens asynchronously. LoadedBehavior=Play
            // owns autoplay; posting Play here races source open on some Windows hosts.
            if (retiring) return;
            player.LoadedBehavior = paused ? Unosquare.FFME.Common.MediaPlaybackState.Pause : Unosquare.FFME.Common.MediaPlaybackState.Play;
            player.Source = new Uri(path, UriKind.Absolute);
        }

        public void RequestSeek(TimeSpan target)
        {
            // Preserve FFME's asynchronous WPF property path for scrub events.
            if (!retiring && player.IsOpen) player.Position = target;
        }

        private void OnOpening(object sender, Unosquare.FFME.Common.MediaOpeningEventArgs e)
        {
            if (!retiring) Opening(this, EventArgs.Empty);
        }
        private void OnReady(object sender, EventArgs e)
        {
            if (!retiring) Ready(this, EventArgs.Empty);
        }
        private void OnPositionChanged(object sender, Unosquare.FFME.Common.PositionChangedEventArgs e)
        {
            if (!retiring) PositionChanged(e.Position);
        }

        private async Task<bool> Command(Func<ConfiguredTaskAwaitable<bool>> action, Func<bool> isCurrent = null)
        {
            if (dispatcher.HasShutdownStarted) return false;
            var operation = await dispatcher.InvokeAsync(() => retiring || (isCurrent != null && !isCurrent())
                ? Task.FromResult(false).ConfigureAwait(false) : action()).Task.ConfigureAwait(false);
            return await operation;
        }

        public Task<bool> PauseAsync(Func<bool> isCurrent = null) { return Command(() => player.IsOpen ? player.Pause() : Task.FromResult(true).ConfigureAwait(false), isCurrent); }
        public Task<bool> PlayAsync(Func<bool> isCurrent = null) { return Command(() => player.Play(), isCurrent); }
        public Task<bool> StepAsync(bool forward) { return Command(() => forward ? player.StepForward() : player.StepBackward()); }
        public Task<bool> CloseAsync() { return Command(() => player.IsOpen ? player.Close() : Task.FromResult(true).ConfigureAwait(false)); }

        public async Task<bool> OpenReadyAsync(string path)
        {
            if (dispatcher.HasShutdownStarted) return false;
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler handler = (s, e) => ready.TrySetResult(true);
            var active = await dispatcher.InvokeAsync(() =>
            {
                if (retiring) return false;
                Ready += handler;
                return true;
            }).Task.ConfigureAwait(false);
            if (!active) return false;
            try
            {
                if (!await Command(() => player.Open(new Uri(path, UriKind.Absolute))).ConfigureAwait(false)) return false;
                return await Task.WhenAny(ready.Task, Task.Delay(6000, lifetime.Token)).ConfigureAwait(false) == ready.Task;
            }
            finally
            {
                if (!dispatcher.HasShutdownStarted)
                    await dispatcher.InvokeAsync(() => { Ready -= handler; }).Task.ConfigureAwait(false);
            }
        }

        public Task<bool> SeekAsync(TimeSpan target, Func<bool> isCurrent) { return Command(() => player.Seek(target), isCurrent); }

        public async Task<bool> SeekReadyAsync(TimeSpan target, Func<bool> isCurrent)
        {
            if (dispatcher.HasShutdownStarted) return false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!await dispatcher.InvokeAsync(() => !retiring && isCurrent()).Task.ConfigureAwait(false)) return false;
                if (await Command(() => player.Seek(target), isCurrent).ConfigureAwait(false))
                {
                    for (int check = 0; check < 15; check++)
                    {
                        var status = await dispatcher.InvokeAsync(() =>
                        {
                            if (retiring || !isCurrent()) return -1;
                            var fps = FrameRate;
                            double tolerance = fps > 0 ? Math.Max(0.06, Math.Min(0.30, 1.0 / fps)) : 0.1;
                            return !player.IsSeeking && Math.Abs((ActualPosition - target).TotalSeconds) <= tolerance ? 1 : 0;
                        }).Task.ConfigureAwait(false);
                        if (status != 0) return status > 0;
                        await Task.Delay(40).ConfigureAwait(false);
                    }
                }
                else await Task.Delay(60).ConfigureAwait(false);
            }
            return false;
        }

        // Must be initiated from the host dispatcher. Close the native engine
        // before removing or disposing its visual (e.g. docking / shutdown).
        public Task ReleaseAsync()
        {
            dispatcher.VerifyAccess();
            if (releasing != null) return releasing;
            retiring = true;
            lifetime.Cancel();
            return releasing = ReleaseCoreAsync();
        }

        private async Task ReleaseCoreAsync()
        {
            player.MediaOpening -= OnOpening;
            player.MediaReady -= OnReady;
            player.PositionChanged -= OnPositionChanged;
            try { await player.Close(); }
            catch (InvalidOperationException) { }
            finally
            {
                if (!dispatcher.HasShutdownStarted)
                    await dispatcher.InvokeAsync(() => player.Dispose()).Task.ConfigureAwait(false);
            }
        }
    }
#endif
}
