using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using FlyleafLib;
using FlyleafLib.Controls.WPF;
using FlyleafLib.MediaPlayer;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace JVTWpf
{
    internal static class FlyleafRuntime
    {
        internal const string ReleasePage = "https://github.com/SuRGeoNix/Flyleaf/releases/tag/v3.11.3";
        internal const string FolderName = "playback-flyleaf-x64";
        internal static readonly string[] NativeLibraries =
        {
            "avcodec-63.dll", "avformat-63.dll", "avutil-61.dll", "avfilter-12.dll",
            "avdevice-63.dll", "swresample-7.dll", "swscale-10.dll"
        };
        internal static bool SoftwareTest => Environment.GetEnvironmentVariable("JVT_FLYLEAF_SOFTWARE_TEST") == "1";

        // Independent, process-scoped diagnostics. Do not write these into user preferences.
        internal static string DiagnosticMode => Environment.GetEnvironmentVariable("JVT_FLYLEAF_DIAGNOSTIC") ?? "";
        internal static bool ForceWarp => SoftwareTest || DiagnosticMode == "warp";
        internal static bool UseSoftwareDecode => ForceWarp || DiagnosticMode == "software-decode";
        internal static bool DisablePlaybackAudio => SoftwareTest || DiagnosticMode == "no-audio";


        internal static bool IsInitialized { get; private set; }

        internal static void Initialize(string stagedRoot = null)
        {
            if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
                throw new InvalidDataException(UiText.Get("Flyleaf playback requires Windows x64."));
            var folder = Path.Combine(stagedRoot ?? FFmpegRuntime.InstallationRoot, FolderName);
            foreach (var name in NativeLibraries)
            {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path) || !FFmpegRuntime.PlaybackMachineMatches(path, true))
                    throw new InvalidDataException(UiText.Format("Missing or incompatible x64 Flyleaf FFmpeg 9 library: {0}. Put the matched shared DLLs in {1}.", name, folder));
            }
            FlyleafLib.Engine.Start(new EngineConfig
            {
                FFmpegPath = folder,
                PluginsPath = Path.Combine(AppPaths.Root, "flyleaf-plugins-disabled"),
                DisableAudio = DisablePlaybackAudio || stagedRoot != null,
                LogOutput = ":console",
                LogLevel = FlyleafLib.LogLevel.Warn,
                KeepDisplayActive = false
            });
            IsInitialized = true;
        }
    }

    internal sealed class FlyleafEditorPlayback : IEditorPlayback
    {
        private readonly Player player;
        private readonly FlyleafHost host;
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer timer;
        private readonly SemaphoreSlim commands = new SemaphoreSlim(1, 1);
        private readonly bool startPaused;
        private bool retiring, pendingSeek, opening, loop, restarting;
        private int sourceRevision, seekRevision;
        private string path;
        private TimeSpan confirmedBeforeSeek, lastPublished = TimeSpan.MinValue;
        private Task releasing;

        internal FlyleafEditorPlayback(bool startPaused)
        {
            this.startPaused = startPaused;
            var config = new Config();
            config.Player.AutoPlay = false;
            config.Player.SeekAccurate = true;
            config.Player.UICurTime = UIRefreshType.PerFrame;
            // A disabled or missing audio output must not leave the upstream player's
            // A/V loop trying to use a null audio voice. The demuxer still reports
            // embedded audio tracks so standalone exports can retain them.
            config.Audio.Enabled = !FlyleafRuntime.DisablePlaybackAudio && FlyleafLib.Engine.Audio?.Failed != true;
            config.Video.VideoAcceleration = !FlyleafRuntime.UseSoftwareDecode;
            if (FlyleafRuntime.ForceWarp) config.Video.GPUAdapter = "WARP";
            if (FlyleafRuntime.DiagnosticMode.Length != 0)
                Console.WriteLine("Flyleaf playback diagnostics: hardware decode requested=" + config.Video.VideoAcceleration +
                    ", WARP requested=" + FlyleafRuntime.ForceWarp + ", audio enabled=" + config.Audio.Enabled);
            player = new Player(config);
            host = new FlyleafHost
            {
                Player = player,
                OpenOnDrop = AvailableWindows.None,
                SwapOnDrop = AvailableWindows.None,
                KeyBindings = AvailableWindows.None,
                ToggleFullScreenOnDoubleClick = AvailableWindows.None,
                KeepRatioOnResize = false,
                DetachedShowInTaskbar = true,
                DetachedDragMove = AvailableWindows.Surface,
                DetachedResize = AvailableWindows.Surface
            };
            dispatcher = host.Dispatcher;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += (s, e) =>
            {
                if (retiring || opening || !IsOpen) return;
                PublishPosition();
                if (loop && HasEnded && !pendingSeek && !restarting) _ = RestartLoopAsync();
            };
            timer.Start();
        }

        public event EventHandler Opening = delegate { };
        public event EventHandler Ready = delegate { };
        public event EventHandler Failed = delegate { };
        public event Action<TimeSpan> PositionChanged = delegate { };
        public FrameworkElement View => host;
        public bool CanMirrorVisual => false;
        public bool IsNativeDetached => !host.IsAttached;
        public bool UndockNative()
        {
            if (host.Surface == null || !HasVideo) return false;
            host.IsAttached = false;
            return !host.IsAttached;
        }
        public void DockNative() { if (host.Surface != null && !host.IsAttached) host.IsAttached = true; }

        public void BindNativeInput(KeyEventHandler keys, DragEventHandler dropped, Action docked)
        {
            // Flyleaf renders into an owned HWND. The normal WPF routing tree
            // doesn't include it, so route editor gestures through JVT itself.
            host.SurfaceCreated += (sender, args) =>
            {
                var surface = host.Surface;
                surface.AllowDrop = true;
                surface.PreviewKeyDown += keys;
                surface.PreviewDrop += dropped;
                surface.PreviewDragOver += (s, e) =>
                {
                    if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                    e.Effects = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
                    e.Handled = true;
                };
                surface.Closing += (s, e) =>
                {
                    if (retiring || host.IsAttached) return;
                    e.Cancel = true;
                    host.CloseCanceled();
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (retiring) return;
                        DockNative();
                        docked();
                    }));
                };
            };
        }

        public bool IsOpen => player.CanPlay && path != null && !opening;
        public bool IsPaused => IsOpen && !player.IsPlaying;
        public bool IsSeeking => pendingSeek;
        public bool IsPlaying => IsOpen && player.IsPlaying;
        public bool HasVideo => player.Video.IsOpened;
        public bool HasAudio => (player.Audio.Streams?.Count ?? 0) > 0;
        public bool HasEnded => player.Status == FlyleafLib.MediaPlayer.Status.Ended;
        public TimeSpan Position => TimeSpan.FromTicks(Math.Max(0, player.CurTime));
        // Flyleaf sets CurTime to the requested value before the decoder seeks.
        public TimeSpan ActualPosition => pendingSeek ? confirmedBeforeSeek : Position;
        public TimeSpan Duration => TimeSpan.FromTicks(Math.Max(0, player.Duration));
        public double FrameRate => player.Video.FPS;
        public string MediaPath => path;
        public string VideoCodec => player.Video.Codec ?? "";
        public int StreamCount => (player.Video.Streams?.Count ?? 0) + (player.Audio.Streams?.Count ?? 0);
        public int VideoWidth => player.Video.Width;
        public int VideoHeight => player.Video.Height;
        public double Speed { get => player.Speed; set => player.Speed = value; }
        public double Volume { get => player.Audio.Volume / 100.0; set => player.Audio.Volume = (int)Math.Round(Math.Min(1, Math.Max(0, value)) * 100); }
        public void EnableSourceLoop() { loop = true; }

        private async Task RestartLoopAsync()
        {
            restarting = true;
            int revision = sourceRevision;
            Func<bool> current = () => !retiring && revision == sourceRevision && IsOpen;
            try
            {
                if (await SeekReadyAsync(TimeSpan.Zero, current)) await PlayAsync(current);
            }
            catch (Exception ex) { Console.WriteLine("Flyleaf loop: " + ex.Message); }
            finally { restarting = false; }
        }

        public BitmapSource Snapshot(int width = 0)
        {
            if (!IsOpen || !HasVideo || IsSeeking) return null;
            try
            {
                var image = player.TakeSnapshotToBitmapSource((uint)Math.Max(0, width));
                if (image?.CanFreeze == true && !image.IsFrozen) image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException ||
                ex is System.Runtime.InteropServices.COMException)
            {
                Console.WriteLine("Flyleaf snapshot: " + ex.Message);
                return null;
            }
        }

        private void PublishPosition()
        {
            if (ActualPosition == lastPublished) return;
            lastPublished = ActualPosition;
            PositionChanged(lastPublished);
        }

        private async Task<bool> Serial(Func<Task<bool>> action)
        {
            await commands.WaitAsync().ConfigureAwait(false);
            try { return await action().ConfigureAwait(false); }
            finally { commands.Release(); }
        }

        private Task<T> OnUi<T>(Func<T> action) => dispatcher.InvokeAsync(action).Task;

        public async void OpenSource(string file, bool paused = false)
        {
            try { await Open(file, paused); }
            catch (Exception ex) { Console.WriteLine("Flyleaf source open: " + ex.Message); }
        }

        public Task<bool> OpenReadyAsync(string file) => Open(file, startPaused);

        private async Task<bool> Open(string file, bool paused)
        {
            string target = Path.GetFullPath(file);
            int revision = await OnUi(() =>
            {
                if (retiring) return -1;
                opening = true;
                seekRevision++;
                pendingSeek = false;
                lastPublished = TimeSpan.MinValue;
                int next = ++sourceRevision;
                Opening(this, EventArgs.Empty);
                return next;
            }).ConfigureAwait(false);
            if (revision < 0) return false;
            return await Serial(async () =>
            {
                if (!await OnUi(() => !retiring && revision == sourceRevision).ConfigureAwait(false)) return false;
                bool success = false;
                try
                {
                    if (SessionClip.IsLocalSource(target) && File.Exists(target))
                    {
                        var result = await Task.Run(() => player.Open(target, defaultSubtitles: false)).ConfigureAwait(false);
                        success = result.Success && player.CanPlay;
                        if (!success) Console.WriteLine("Flyleaf open failed: " + result.Error);
                        else if (paused && player.Video.IsOpened)
                        {
                            // A paused Flyleaf open initializes the decoder but does not
                            // necessarily present a frame. Render frame zero on the
                            // playback worker so previews are visible before pressing Play.
                            await Task.Run(() => player.ShowFrame(0)).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) { Console.WriteLine("Flyleaf open failed: " + ex.Message); }
                bool current = await OnUi(() =>
                {
                    if (retiring || revision != sourceRevision) return false;
                    opening = false;
                    path = success ? target : null;
                    if (success)
                    {
                        Ready(this, EventArgs.Empty);
                        PublishPosition();
                    }
                    else Failed(this, EventArgs.Empty);
                    return success;
                }).ConfigureAwait(false);
                if (current && !paused && await OnUi(() => !retiring && revision == sourceRevision).ConfigureAwait(false))
                    await Task.Run(() => player.Play()).ConfigureAwait(false);
                return current;
            }).ConfigureAwait(false);
        }

        public async void RequestSeek(TimeSpan target)
        {
            try { await SeekAsync(target, null); }
            catch (Exception ex) { Console.WriteLine("Flyleaf seek: " + ex.Message); }
        }

        public Task<bool> SeekAsync(TimeSpan target, Func<bool> isCurrent) => SeekCore(target, isCurrent, false);
        public Task<bool> SeekReadyAsync(TimeSpan target, Func<bool> isCurrent) => SeekCore(target, isCurrent, true);

        private async Task<bool> SeekCore(TimeSpan target, Func<bool> isCurrent, bool waitForDecoder)
        {
            int ms = (int)Math.Max(0, Math.Min(int.MaxValue, Math.Round(target.TotalMilliseconds)));
            int revision = await OnUi(() => ++seekRevision).ConfigureAwait(false);
            return await Serial(async () =>
            {
                var decoded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler<int> completed = (sender, observed) =>
                {
                    if (observed == ms || observed < 0) decoded.TrySetResult(observed >= 0);
                };
                bool armed = await OnUi(() =>
                {
                    if (retiring || revision != seekRevision || !IsOpen || (isCurrent != null && !isCurrent())) return false;
                    confirmedBeforeSeek = ActualPosition;
                    pendingSeek = true;
                    player.SeekCompleted += completed;
                    if (player.IsPlaying && !waitForDecoder)
                    {
                        // The playing renderer handles queue progression itself. Some
                        // Flyleaf display paths do not emit its SeekCompleted event.
                        player.Seek(ms, ms >= confirmedBeforeSeek.TotalMilliseconds);
                        decoded.TrySetResult(true);
                    }
                    else player.SeekAccurate(ms);
                    return true;
                }).ConfigureAwait(false);
                if (!armed) return false;
                try
                {
                    return await Task.WhenAny(decoded.Task, Task.Delay(2600)).ConfigureAwait(false) == decoded.Task &&
                        await decoded.Task.ConfigureAwait(false);
                }
                finally
                {
                    await OnUi(() =>
                    {
                        player.SeekCompleted -= completed;
                        pendingSeek = false;
                        if (!retiring && revision == seekRevision) PublishPosition();
                        return true;
                    }).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }

        private Task<bool> Native(Action change, Func<bool> current = null) => Serial(async () =>
        {
            if (!await OnUi(() => !retiring && IsOpen && (current == null || current())).ConfigureAwait(false)) return false;
            await Task.Run(change).ConfigureAwait(false);
            return true;
        });

        public Task<bool> PauseAsync(Func<bool> current = null) => Native(player.Pause, current);
        public Task<bool> PlayAsync(Func<bool> current = null) => Native(player.Play, current);
        public Task<bool> StepAsync(bool forward) => Serial(async () =>
        {
            if (!await OnUi(() => !retiring && IsOpen && HasVideo && !IsPlaying).ConfigureAwait(false)) return false;
            long previous = player.CurTime;
            await Task.Run(() => { if (forward) player.ShowFrameNext(); else player.ShowFramePrev(); }).ConfigureAwait(false);
            return await OnUi(() =>
            {
                if (retiring || !IsOpen) return false;
                PublishPosition();
                return forward ? player.CurTime > previous : player.CurTime < previous;
            }).ConfigureAwait(false);
        });

        public async Task<bool> CloseAsync()
        {
            int revision = await OnUi(() =>
            {
                opening = false;
                path = null;
                seekRevision++;
                return ++sourceRevision;
            }).ConfigureAwait(false);
            return await Serial(async () =>
            {
                if (!await OnUi(() => !retiring && revision == sourceRevision).ConfigureAwait(false)) return false;
                await Task.Run(player.Stop).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }

        public Task ReleaseAsync()
        {
            dispatcher.VerifyAccess();
            if (releasing != null) return releasing;
            retiring = true;
            timer.Stop();
            sourceRevision++;
            seekRevision++;
            return releasing = Serial(async () =>
            {
                await Task.Run(player.Stop).ConfigureAwait(false);
                await OnUi(() =>
                {
                    host.Dispose();
                    player.Dispose();
                    return true;
                }).ConfigureAwait(false);
                return true;
            });
        }
    }
}
