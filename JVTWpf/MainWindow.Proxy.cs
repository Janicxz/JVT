using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private ProxyOptions proxyOptions;
        private string originalSourcePath, availableProxy, activeProxy;
        private TimeSpan originalSourceDuration;
        private string originalSourceCodec;
        private bool originalSourceAudio;
        private int originalSourceStreams;
        private DateTime activeOriginalWrite;
        private long activeOriginalLength;
        private CancellationTokenSource proxyGeneration;
        private bool proxyClearing;
        private ProxySwitch proxySwitching;
        private int proxySourceRevision;
        private readonly DispatcherTimer proxyMonitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        internal event Action ProxyStateChanged = delegate { };

        private sealed class ProxySwitch
        {
            internal string Target, Proxy;
            internal bool WasPaused;
            internal TimeSpan Position;
        }

        internal ProxyOptions PlaybackProxyOptions { get { return proxyOptions; } }
        internal string ProxySourceLabel { get { return Path.GetFileName(originalSourcePath) ?? UiText.Get("No source recording"); } }
        internal string ProxyStateText { get; private set; }
        internal bool ProxyGenerating { get { return proxyGeneration != null; } }
        internal bool ProxyBusy { get { return ProxyGenerating || proxySwitching != null || proxyClearing; } }
        internal bool CanChangeProxy { get { return mediaReadyToPlay && !ProxyBusy && originalSourcePath != null; } }
        internal bool ProxyAvailable { get { return activeProxy != null || availableProxy != null; } }
        internal bool ProxyActive { get { return activeProxy != null; } }
        private TimeSpan SourceTimelineDuration { get { return originalSourceDuration; } }

        private void InitializeProxy()
        {
            proxyOptions = ProxyOptions.Load();
            playbackPerformanceMenu.Click += (s, e) => new ProxySettingsWindow(this).ShowDialog();
            sourceProxyButton.Click += (s, e) => new ProxySettingsWindow(this).ShowDialog();
            proxyMonitor.Tick += (s, e) => CheckActiveProxy();
            ReportProxy("Original");
        }

        private void ReportProxy(string status, string localizedDetail = null)
        {
            ProxyStateText = localizedDetail ?? UiText.Get(status);
            sourceProxyButton.Content = UiText.Get(activeProxy != null ? "Proxy" : ProxyGenerating ? "Generating" : "Original");
            sourceProxyButton.ToolTip = ProxyStateText + " · " + UiText.Get("Playback performance");
            ProxyStateChanged();
        }

        private void ResetProxySource(string path)
        {
            CancelSourceScrub();
            proxySourceRevision++;
            CancelCurrentProxy();
            proxyMonitor.Stop();
            if (activeProxy != null) ProxyCache.Unpin(activeProxy);
            if (proxySwitching?.Proxy != null) ProxyCache.Unpin(proxySwitching.Proxy);
            proxySwitching = null;
            originalSourcePath = path;
            originalSourceDuration = TimeSpan.Zero;
            originalSourceCodec = "";
            originalSourceAudio = false;
            originalSourceStreams = 0;
            activeProxy = availableProxy = null;
            ReportProxy("Original");
        }

        private void ReadOriginalSource()
        {
            originalSourceDuration = sourcePlayback.Duration;
            originalSourceCodec = sourcePlayback.VideoCodec;
            originalSourceAudio = sourcePlayback.HasAudio;
            originalSourceStreams = sourcePlayback.StreamCount;
            ReadAvailableProxy();
        }

        private async void ReadAvailableProxy()
        {
            if (originalSourcePath == null || closing || !mediaReadyToPlay || ProxyBusy || activeProxy != null) return;
            int revision = proxySourceRevision;
            string source = originalSourcePath;
            var options = proxyOptions;
            try
            {
                string hit = await Task.Run(() => ProxyCache.Find(source, options)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || revision != proxySourceRevision || ProxyBusy || activeProxy != null) return;
                    availableProxy = hit;
                    ReportProxy(hit == null ? "Original" : "Original · validated proxy ready");
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing && revision == proxySourceRevision && !ProxyBusy)
                            ReportProxy("Original", UiText.Get(ex.Message));
                    }).Task.ConfigureAwait(false);
            }
        }

        internal void ApplyProxyOptions(ProxyOptions options)
        {
            if (ProxyBusy) return;
            if (options.Root == proxyOptions.Root && options.Height == proxyOptions.Height &&
                options.Crf == proxyOptions.Crf && options.GiB == proxyOptions.GiB) return;
            options.Save();
            proxyOptions = options;
            proxySourceRevision++;
            availableProxy = null;
            if (activeProxy != null) StartProxySwitch(null);
            else ReadAvailableProxy();
        }

        internal async void GenerateCurrentProxy()
        {
            if (!CanChangeProxy || activeProxy != null) return;
            string original = originalSourcePath;
            var options = proxyOptions;
            var request = new CancellationTokenSource();
            proxyGeneration = request;
            var token = request.Token;
            int revision = proxySourceRevision;
            ReportProxy("Generating proxy…");
            string status = "Original";
            string failure = null;
            try
            {
                var ready = await Task.Run(() => ProxyCache.Create(original, options, token, stage =>
                {
                    if (!Dispatcher.HasShutdownStarted)
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!closing && revision == proxySourceRevision && ReferenceEquals(proxyGeneration, request))
                                ReportProxy(stage);
                        }));
                }), token).ConfigureAwait(false);
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing && revision == proxySourceRevision) availableProxy = ready;
                    }).Task.ConfigureAwait(false);
                status = "Original · validated proxy ready";
            }
            catch (OperationCanceledException) { status = "Original · proxy generation cancelled"; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is ArgumentException || ex is System.ComponentModel.Win32Exception)
            {
                failure = UiText.Get(ex.Message);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ReferenceEquals(proxyGeneration, request)) return;
                        proxyGeneration = null;
                        request.Dispose();
                        if (!closing)
                        {
                            if (revision == proxySourceRevision) ReportProxy(status, failure);
                            else { ReportProxy("Original"); ReadAvailableProxy(); }
                        }
                    }).Task.ConfigureAwait(false);
            }
        }

        internal void CancelCurrentProxy() { proxyGeneration?.Cancel(); }

        internal async void ToggleCurrentProxy()
        {
            if (!CanChangeProxy) return;
            if (activeProxy != null) { StartProxySwitch(null); return; }
            int revision = proxySourceRevision;
            try
            {
                string source = originalSourcePath;
                var options = proxyOptions;
                var before = new FileInfo(source);
                if (!before.Exists) return;
                long length = before.Length;
                DateTime stamp = before.LastWriteTimeUtc;
                string verified = await Task.Run(() => ProxyCache.Find(source, options)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!CanChangeProxy || closing || revision != proxySourceRevision || activeProxy != null) return;
                    var after = new FileInfo(source);
                    if (!after.Exists || length != after.Length || stamp != after.LastWriteTimeUtc)
                    {
                        availableProxy = null;
                        ReportProxy("Original · no validated proxy for this version");
                        return;
                    }
                    availableProxy = verified;
                    if (verified == null) ReportProxy("Original · no validated proxy for this version");
                    else StartProxySwitch(verified);
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => { if (!closing) ReportProxy("Original", UiText.Get(ex.Message)); }).Task.ConfigureAwait(false);
            }
        }

        private async void StartProxySwitch(string proxy)
        {
            if (proxySwitching != null || !File.Exists(originalSourcePath) || closing) return;
            string target = proxy ?? originalSourcePath;
            var moving = new ProxySwitch { Target = target, Proxy = proxy, WasPaused = sourcePlayback.IsPaused,
                Position = HighlightSelection.Clamp(sourcePlayback.Position, originalSourceDuration) };
            if (proxy != null)
            {
                var original = new FileInfo(originalSourcePath);
                activeOriginalLength = original.Length;
                activeOriginalWrite = original.LastWriteTimeUtc;
                ProxyCache.Pin(proxy);
            }
            CancelSourceScrub();
            proxySwitching = moving;
            mediaReadyToPlay = false;
            ReportProxy("Switching preview…");
            sourcePlayback.OpenSource(target);
            await Task.Delay(7500).ConfigureAwait(false);
            if (Dispatcher.HasShutdownStarted) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (!closing && ReferenceEquals(proxySwitching, moving))
                    RejectProxySwitch(moving);
            }).Task.ConfigureAwait(false);
        }

        private void RejectProxySwitch(ProxySwitch moving)
        {
            proxySwitching = null;
            if (moving.Proxy != null)
            {
                ProxyCache.Unpin(moving.Proxy);
                availableProxy = null;
                StartProxySwitch(null);
            }
            ReportProxy("Could not switch preview. Reopen the original recording.");
        }

        private bool HandleProxyMediaReady()
        {
            var pending = proxySwitching;
            if (pending == null) return false;
            if (!string.Equals(sourcePlayback.MediaPath, pending.Target, StringComparison.OrdinalIgnoreCase)) return true;
            FinishProxySwitch(pending);
            return true;
        }

        private async void FinishProxySwitch(ProxySwitch moving)
        {
            try
            {
                // In 4.1 the MediaReady callback can precede autoplay. Send all
                // native commands from the dispatcher after that callback exits.
                await Task.Delay(120).ConfigureAwait(false);
                Func<bool> isCurrent = () => !closing && ReferenceEquals(proxySwitching, moving);
                var pause = await Dispatcher.InvokeAsync(() => !isCurrent()
                    ? Task.FromResult(false) : sourcePlayback.IsPaused ? Task.FromResult(true) : sourcePlayback.PauseAsync()).Task.ConfigureAwait(false);
                if (!await pause.ConfigureAwait(false)) return;
                bool reached = await sourcePlayback.SeekReadyAsync(moving.Position, isCurrent).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing || !ReferenceEquals(proxySwitching, moving)) return;
                    if (!reached) { RejectProxySwitch(moving); return; }
                    if (activeProxy != null && activeProxy != moving.Proxy) ProxyCache.Unpin(activeProxy);
                    activeProxy = moving.Proxy;
                    proxySwitching = null;
                    mediaReadyToPlay = true;
                    RefreshDetachMenu();
                    if (activeProxy == null) ReadOriginalSource();
                    UpdateInterface();
                    if (!moving.WasPaused) _ = sourcePlayback.PlayAsync();
                    if (activeProxy != null) proxyMonitor.Start();
                    else proxyMonitor.Stop();
                    ReportProxy(activeProxy != null ? "Proxy · exports use the original" :
                        (availableProxy != null ? "Original · validated proxy ready" : "Original"));
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!closing && ReferenceEquals(proxySwitching, moving)) RejectProxySwitch(moving);
                    }).Task.ConfigureAwait(false);
            }
        }

        private bool CheckActiveProxy()
        {
            if (activeProxy == null) return proxySwitching == null;
            if (proxySwitching != null) return false;
            var original = new FileInfo(originalSourcePath);
            if (original.Exists && original.Length == activeOriginalLength && original.LastWriteTimeUtc == activeOriginalWrite) return true;
            availableProxy = null;
            if (original.Exists) StartProxySwitch(null);
            else
            {
                proxyMonitor.Stop();
                _ = sourcePlayback.CloseAsync();
                ProxyCache.Unpin(activeProxy);
                activeProxy = null;
                mediaReadyToPlay = false;
                ReportProxy("The original recording is missing. Relink it to continue.");
            }
            return false;
        }

        internal async void ClearCurrentProxyCache()
        {
            if (ProxyBusy) return;
            var options = proxyOptions;
            proxyClearing = true;
            ReportProxy("Clearing unused proxies…");
            try
            {
                int removed = await Task.Run(() => ProxyCache.Clear(options)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing) return;
                    if (activeProxy == null) availableProxy = null;
                    ReportProxy("Original", UiText.Format("Removed {0} unused proxies. The active proxy, if any, was kept.", removed));
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => { if (!closing) ReportProxy("Original", UiText.Get(ex.Message)); }).Task.ConfigureAwait(false);
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => { proxyClearing = false; if (!closing) ProxyStateChanged(); }).Task.ConfigureAwait(false);
            }
        }
    }
}
