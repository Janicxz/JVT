using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class FFmpegSetupWindow : Window
    {
        private readonly string runtimeRoot;
        private readonly TextBlock playbackStatus;
        private readonly TextBlock encoderStatus;
        private readonly TextBlock probeStatus;
        private readonly TextBlock report;
        private readonly Button recheck;
        private readonly Button inspect;
        private readonly StackPanel automatic, automaticEncoder, automaticPlayback;
        private readonly Button installRequired, installButton, playbackInstallButton, cancelInstall;
        private bool playbackNeedsRestart;
        private readonly ProgressBar installProgress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        private CancellationTokenSource install;
        private bool encoderNeeded, playbackNeeded;
        private CancellationTokenSource checks;
        private bool closing;
        private readonly bool embedded, restartAfterPlaybackSetup;
        private bool latestInstallInterrupted;
        internal bool PlaybackInstalledForRestart => restartAfterPlaybackSetup && playbackNeedsRestart && !latestInstallInterrupted;
        internal event Action<bool> DependenciesChecked = delegate { };

        internal FrameworkElement TakeContentForWizard()
        {
            var body = (FrameworkElement)Content;
            Content = null;
            body.Loaded += async (s, e) => await RecheckAsync();
            return body;
        }

        internal FFmpegSetupWindow(string runtimeRoot, string startupError = null) : this(runtimeRoot, startupError, false) { }

        internal FFmpegSetupWindow(string runtimeRoot, string startupError, bool embedded)
            : this(runtimeRoot, startupError, embedded, false) { }

        internal FFmpegSetupWindow(string runtimeRoot, string startupError, bool embedded, bool restartAfterPlaybackSetup)
        {
            this.runtimeRoot = runtimeRoot;
            this.embedded = embedded;
            this.restartAfterPlaybackSetup = restartAfterPlaybackSetup;
            Title = UiText.Get("FFmpeg setup");
            Width = 720;
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Min(710, SystemParameters.WorkArea.Height);
            MinWidth = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");

            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = UiText.Get("FFmpeg setup assistant"),
                FontSize = 23, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(Text("Check the tools JVT uses for preview, export, and media details."));
            var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Padding = new Thickness(14), Margin = new Thickness(0, 10, 0, 8) };
            card.SetResourceReference(Border.BackgroundProperty, "UiSurface");
            card.SetResourceReference(Border.BorderBrushProperty, "UiBorder");
            var list = new StackPanel();
            playbackStatus = AddComponent(list, "Playback runtime", FFmpegSetupCheck.PlaybackDescription);
            encoderStatus = AddComponent(list, "Standalone FFmpeg", "Standalone Windows ffmpeg.exe");
            probeStatus = AddComponent(list, "FFprobe", "ffprobe.exe from the same package as ffmpeg.exe");
            card.Child = list;
            panel.Children.Add(card);

            automatic = new StackPanel { Visibility = Visibility.Collapsed };
            var mainActions = new WrapPanel();
            installRequired = MakeButton("Install FFmpeg…", async () => await InstallDependenciesAsync());
            installRequired.SetResourceReference(StyleProperty, "UiPrimaryButton");
            System.Windows.Automation.AutomationProperties.SetAutomationId(installRequired, "installRequiredFfmpeg");
            mainActions.Children.Add(installRequired);
            cancelInstall = MakeButton("Cancel installation", () => { cancelInstall.IsEnabled = false; install?.Cancel(); });
            cancelInstall.IsEnabled = false;
            cancelInstall.Visibility = Visibility.Collapsed;
            mainActions.Children.Add(cancelInstall);
            automatic.Children.Add(mainActions);
            System.Windows.Automation.AutomationProperties.SetName(installProgress, UiText.Get("FFmpeg installation progress"));
            automatic.Children.Add(installProgress);
            panel.Children.Add(automatic);

            report = Text(startupError);
            System.Windows.Automation.AutomationProperties.SetName(report, UiText.Get("Setup results"));
            System.Windows.Automation.AutomationProperties.SetLiveSetting(report, System.Windows.Automation.AutomationLiveSetting.Polite);
            panel.Children.Add(report);

            var controls = new StackPanel { Margin = new Thickness(8, 4, 0, 0) };
            var advanced = new Expander { Header = UiText.Get("Advanced and offline setup"), Content = controls,
                Margin = new Thickness(0, 10, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(advanced, "advancedFfmpegSetup");
            panel.Children.Add(advanced);
            automaticPlayback = new StackPanel { Visibility = Visibility.Collapsed };
            automaticPlayback.Children.Add(new TextBlock { Text = UiText.Get("Automatic playback setup"),
                FontSize = 17, FontWeight = FontWeights.SemiBold });
            automaticPlayback.Children.Add(Text(UiText.Format("Flyleaf FFmpeg {0} · Windows x64 · 39 MB · LGPL shared libraries",
                FlyleafDependencyInstaller.Version)));
            automaticPlayback.Children.Add(Text(UiText.Format("Install to: {0}", FlyleafDependencyInstaller.Destination(runtimeRoot))));
            var playbackActions = new WrapPanel();
            playbackInstallButton = MakeButton("Download and install playback libraries…", async () => await InstallDependenciesAsync(true));
            System.Windows.Automation.AutomationProperties.SetAutomationId(playbackInstallButton, "downloadFlyleafPlayback");
            playbackActions.Children.Add(playbackInstallButton);
            playbackActions.Children.Add(MakeButton("Upstream source and build", () => OpenDirectory(FlyleafDependencyInstaller.Release)));
            playbackActions.Children.Add(MakeButton("License information", () => OpenDirectory(FfmpegDependencyInstaller.LicenseUrl)));
            automaticPlayback.Children.Add(playbackActions);
            controls.Children.Add(automaticPlayback);
            automaticEncoder = new StackPanel();
            controls.Children.Add(automaticEncoder);
            automaticEncoder.Children.Add(new TextBlock { Text = UiText.Get("Automatic encoder setup"),
                FontSize = 17, FontWeight = FontWeights.SemiBold });
            automaticEncoder.Children.Add(Text(UiText.Format("Gyan.dev FFmpeg {0} Essentials · Windows x64 · 119 MB · GPL build · ffmpeg.exe + ffprobe.exe",
                FfmpegDependencyInstaller.Version)));
            automaticEncoder.Children.Add(Text(UiText.Format("Install to: {0}", FfmpegDependencyInstaller.Destination(runtimeRoot))));
            automaticEncoder.Children.Add(Text("The encoder and probe are separate from playback libraries."));
            var downloadActions = new WrapPanel();
            installButton = MakeButton("Download and install encoder tools…", async () => await InstallDependenciesAsync(false));
            System.Windows.Automation.AutomationProperties.SetAutomationId(installButton, "downloadFfmpegTools");
            downloadActions.Children.Add(installButton);
            downloadActions.Children.Add(MakeButton("Upstream source and build", () => OpenDirectory(FfmpegDependencyInstaller.SourceUrl)));
            downloadActions.Children.Add(MakeButton("License information", () => OpenDirectory(FfmpegDependencyInstaller.LicenseUrl)));
            automaticEncoder.Children.Add(downloadActions);
            controls.Children.Add(Text("Manual and offline installation"));
            controls.Children.Add(Text("Get the matching x64 FFmpeg 9 libraries from the Flyleaf 3.11.3 release. The standalone encoder and probe are separate. Check the source, license and archive checksum before extracting."));
            controls.Children.Add(Text(UiText.Format("Put the complete playback DLL set in {0}. Put ffmpeg.exe and ffprobe.exe together in ffmpeg/encoder. Back up existing files before copying and restart JVT after changing playback DLLs.",
                "ffmpeg/" + FFmpegSetupCheck.PlaybackFolderName)));
            var destination = new TextBox { Text = runtimeRoot, IsReadOnly = true, Margin = new Thickness(0, 6, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(destination, UiText.Get("FFmpeg installation location"));
            controls.Children.Add(destination);

            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            var folder = MakeButton("Open JVT folder", () => OpenDirectory(Path.GetDirectoryName(runtimeRoot)));
            actions.Children.Add(folder);
            actions.Children.Add(MakeButton("Flyleaf playback download page", () => OpenDirectory(FlyleafRuntime.ReleasePage)));
            inspect = MakeButton("Inspect extracted folder…", InspectFolder);
            actions.Children.Add(inspect);
            recheck = MakeButton("Recheck installed tools", async () => await RecheckAsync());
            actions.Children.Add(recheck);
            controls.Children.Add(actions);
            if (!embedded) panel.Children.Add(MakeButton("Close", Close));
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
            Loaded += async (s, e) => await RecheckAsync(startupError);
            Closing += (s, e) => { if (CancelInstallForClose()) e.Cancel = true; };
            Closed += (s, e) =>
            {
                closing = true;
                checks?.Cancel();
            };
        }

        internal bool CancelInstallForClose()
        {
            if (install == null) return false;
            install.Cancel();
            return true;
        }

        // A null selection installs everything missing; advanced actions select one set.
        private async Task InstallDependenciesAsync(bool? playbackOnly = null)
        {
            if (install != null || checks != null || closing || !FfmpegDependencyInstaller.Supported) return;
            bool playback = playbackOnly != false && playbackNeeded && !FlyleafRuntime.IsInitialized;
            bool encoder = playbackOnly != true && encoderNeeded;
            if (!playback && !encoder) return;
            if (encoder && ExportQueue.Shared.HasWork)
            {
                SetReport(UiText.Get("Wait for active exports before repairing the encoder."));
                return;
            }
            var owner = Window.GetWindow(automatic);
            string prompt = UiText.Get("Download and install the required FFmpeg components? Working components will be kept. Incomplete files are backed up before replacement.");
            if (playback) prompt += Environment.NewLine + Environment.NewLine +
                UiText.Format("Playback: Flyleaf FFmpeg {0} from GitHub · x64 · 39 MB · LGPL\nDestination: {1}",
                    FlyleafDependencyInstaller.Version, FlyleafDependencyInstaller.Destination(runtimeRoot));
            if (encoder) prompt += Environment.NewLine + Environment.NewLine +
                UiText.Format("Export: Gyan.dev FFmpeg {0} Essentials · x64 · 119 MB · GPL\nDestination: {1}",
                    FfmpegDependencyInstaller.Version, FfmpegDependencyInstaller.Destination(runtimeRoot));
            var answer = owner != null ? MessageBox.Show(owner, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
                : MessageBox.Show(prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            var own = new CancellationTokenSource();
            install = own;
            recheck.IsEnabled = inspect.IsEnabled = installRequired.IsEnabled = installButton.IsEnabled = playbackInstallButton.IsEnabled = false;
            cancelInstall.IsEnabled = true;
            cancelInstall.Visibility = Visibility.Visible;
            installProgress.Value = 0;
            installProgress.Visibility = Visibility.Visible;
            if (embedded) DependenciesChecked(false);
            FfmpegSetupSequence.Result result = null;
            try
            {
                var changes = new Progress<(FfmpegSetupSequence.Component Component, string Stage, int Detail, int Overall)>(value =>
                {
                    if (install != own || closing) return;
                    installProgress.Value = value.Overall;
                    string stage = value.Detail >= 0 ? UiText.Format(value.Stage, value.Detail) : UiText.Get(value.Stage);
                    SetReport(UiText.Format("{0}: {1}", ComponentName(value.Component), stage));
                });
                result = await FfmpegSetupSequence.RunAsync(playback, encoder,
                    (component, progress, token) => component == FfmpegSetupSequence.Component.Playback
                        ? FlyleafDependencyInstaller.InstallAsync(runtimeRoot, progress, token)
                        : FfmpegDependencyInstaller.InstallAsync(runtimeRoot, progress, token),
                    (component, stage, detail, overall) => ((IProgress<(FfmpegSetupSequence.Component, string, int, int)>)changes)
                        .Report((component, stage, detail, overall)),
                    own.Token);
                playbackNeedsRestart |= result.Completed.Contains(FfmpegSetupSequence.Component.Playback);
                // Keep verified playback from a partial attempt, but only a successful,
                // non-cancelled retry may request automatic restart.
                latestInstallInterrupted = own.IsCancellationRequested || result.StoppedAt.HasValue;
            }
            finally
            {
                install = null;
                own.Dispose();
                cancelInstall.IsEnabled = false;
                cancelInstall.Visibility = Visibility.Collapsed;
            }
            if (!closing)
            {
                SetReport(UiText.Get("Checking playback and export tools…"));
                await RecheckAsync(outcome: result);
            }
        }

        private void SetReport(string message)
        {
            report.Text = message;
            System.Windows.Automation.AutomationProperties.SetHelpText(report, message);
        }

        private static string ComponentName(FfmpegSetupSequence.Component component) =>
            UiText.Get(component == FfmpegSetupSequence.Component.Playback ? "Playback runtime" : "Encoder tools");

        private string FinalReport(FfmpegSetupSequence.Result result, bool ready)
        {
            string message = ready
                ? UiText.Get(PlaybackInstalledForRestart
                    ? "Both FFmpeg components are verified. Finish setup and JVT will restart to load playback."
                    : playbackNeedsRestart || !FlyleafRuntime.IsInitialized
                        ? "Both FFmpeg components are verified. Finish setup or close this window, then reopen JVT to load playback."
                        : "Both FFmpeg components are verified. You can continue in JVT.")
                : UiText.Get("FFmpeg setup is incomplete. Retry to install only the components that still need attention.");
            if (result == null) return message;
            foreach (var component in result.Completed)
                message += Environment.NewLine + UiText.Format("{0} is ready and will be kept on retry.", ComponentName(component));
            if (result.StoppedAt.HasValue)
            {
                message += Environment.NewLine + UiText.Format(result.Cancelled ? "{0}: installation cancelled." : "{0}: installation failed.",
                    ComponentName(result.StoppedAt.Value));
                if (result.Error != null)
                {
                    Console.Error.WriteLine(result.Error);
                    message += Environment.NewLine + UiText.Get(result.Error.Message);
                }
            }
            foreach (string backup in result.Backups)
                message += Environment.NewLine + UiText.Format("Previous files kept in {0}", backup);
            return message;
        }

        internal static bool TakeEncoderSetupHint()
        {
            // AVC playback remains available with a missing standalone encoder. Keep the
            // optional setup hint out of the way on subsequent launches.
            string marker = Path.Combine(AppPaths.Settings, "ffmpeg-setup-seen");
            try
            {
                if (File.Exists(marker)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(marker));
                using (File.Open(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        private static TextBlock Text(string text)
        {
            var block = new TextBlock { Text = UiText.Get(text ?? ""), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 3) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return block;
        }

        private static TextBlock AddComponent(StackPanel list, string label, string required)
        {
            var row = new Grid { Margin = new Thickness(0, 1, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = UiText.Get(label), FontWeight = FontWeights.SemiBold });
            left.Children.Add(Text(required));
            row.Children.Add(left);
            var status = Text("Checking…");
            status.FontWeight = FontWeights.SemiBold;
            status.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(status, 1);
            row.Children.Add(status);
            list.Children.Add(row);
            return status;
        }

        private static Button MakeButton(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(0, 0, 7, 4) };
            button.Click += (s, e) => handler();
            return button;
        }

        private void OpenDirectory(string location)
        {
            try { Process.Start(new ProcessStartInfo(location) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is IOException || ex is Win32Exception || ex is InvalidOperationException)
            { report.Text = UiText.Get("Could not open the JVT folder.") + " " + ex.Message; }
        }

        private void InspectFolder()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = UiText.Get("Select an extracted playback or standalone encoder folder."),
                ShowNewFolderButton = false
            })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                var result = FFmpegSetupCheck.Inspect(dialog.SelectedPath, false, CancellationToken.None);
                report.Text = UiText.Get("Selected folder (inspection only):") + " " + dialog.SelectedPath + Environment.NewLine
                    + UiText.Get("Playback runtime") + ": " + result[0] + Environment.NewLine
                    + UiText.Get("Standalone FFmpeg") + ": " + result[1] + Environment.NewLine
                    + UiText.Get("FFprobe") + ": " + result[2];
            }
        }

        internal async Task RecheckAsync(string startupError = null, FfmpegSetupSequence.Result outcome = null)
        {
            if (checks != null || install != null || closing) return;
            recheck.IsEnabled = inspect.IsEnabled = installRequired.IsEnabled = installButton.IsEnabled = playbackInstallButton.IsEnabled = false;
            if (embedded) DependenciesChecked(false);
            playbackStatus.Text = encoderStatus.Text = probeStatus.Text = UiText.Get("Checking…");
            var current = new CancellationTokenSource();
            checks = current;
            string[] results = null;
            bool ready = false, encoderReady = false, playbackFilesReady = false;
            try
            {
                results = await Task.Run(() =>
                {
                    var status = FFmpegSetupCheck.InspectDetailed(runtimeRoot, true, current.Token, out ready, out encoderReady);
                    playbackFilesReady = FlyleafDependencyInstaller.ReadyForSetup(runtimeRoot, current.Token);
                    if (playbackFilesReady) status[0] = UiText.Get("Verified playback libraries");
                    else if (FlyleafDependencyInstaller.FilesReady(runtimeRoot))
                        status[0] = UiText.Get("Playback libraries could not be loaded.");
                    ready = playbackFilesReady && encoderReady;
                    return status;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (FfmpegDependencyInstaller.IsInstallError(ex)) { startupError = ex.Message; }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!closing)
                    {
                        if (results != null)
                        {
                            playbackStatus.Text = results[0];
                            encoderStatus.Text = results[1];
                            probeStatus.Text = results[2];
                            SetReport(outcome != null || (ready && !FlyleafRuntime.IsInitialized)
                                ? FinalReport(outcome, ready) : startupError ?? "");
                        }
                        if (results == null)
                            SetReport((outcome != null ? FinalReport(outcome, false) + Environment.NewLine : "") + (startupError ?? ""));
                        installProgress.Visibility = Visibility.Collapsed;
                        encoderNeeded = results != null && !encoderReady;
                        playbackNeeded = results != null && !playbackFilesReady && !FlyleafRuntime.IsInitialized;
                        automaticEncoder.Visibility = encoderNeeded ? Visibility.Visible : Visibility.Collapsed;
                        automaticPlayback.Visibility = playbackNeeded ? Visibility.Visible : Visibility.Collapsed;
                        automatic.Visibility = (encoderNeeded || playbackNeeded) && FfmpegDependencyInstaller.Supported ? Visibility.Visible : Visibility.Collapsed;
                        installRequired.IsEnabled = (encoderNeeded || playbackNeeded) && FfmpegDependencyInstaller.Supported;
                        installButton.IsEnabled = encoderNeeded && FfmpegDependencyInstaller.Supported;
                        playbackInstallButton.IsEnabled = playbackNeeded && FfmpegDependencyInstaller.Supported;
                        recheck.IsEnabled = inspect.IsEnabled = true;
                        if (embedded) DependenciesChecked(ready);
                    }
                    checks = null;
                    current.Dispose();
                }).Task.ConfigureAwait(false);
            }
        }
    }

    internal static class FFmpegSetupCheck
    {
        internal static string[] Inspect(string root, bool installed, CancellationToken token)
        {
            bool ready;
            return InspectWithReady(root, installed, token, out ready);
        }

        internal static string[] InspectWithReady(string root, bool installed, CancellationToken token, out bool ready)
        {
            bool encoderReady;
            return InspectDetailed(root, installed, token, out ready, out encoderReady);
        }

        internal const string PlaybackFolderName = FlyleafRuntime.FolderName;
        internal const string PlaybackDescription = "64-bit Flyleaf FFmpeg 9 shared DLLs";
        internal static string[] InspectDetailed(string root, bool installed, CancellationToken token, out bool ready, out bool encoderReady)
        {
            bool playbackReady = true;
            string playback = Path.Combine(root, PlaybackFolderName);
            if (!installed && !Directory.Exists(playback)) playback = Directory.Exists(Path.Combine(root, "FFmpeg")) ? Path.Combine(root, "FFmpeg") : root;
            string encoder = FFmpegRuntime.EncoderPath(root);
            if (!installed && !File.Exists(encoder))
            {
                string bin = Path.Combine(root, "bin", "ffmpeg.exe");
                if (File.Exists(bin)) encoder = bin;
            }
            string probe = Path.Combine(Path.GetDirectoryName(encoder), "ffprobe.exe");
            var results = new string[3];
            results[0] = UiText.Get("Files found · startup verifies loading");
            foreach (var dll in FlyleafRuntime.NativeLibraries)
            {
                token.ThrowIfCancellationRequested();
                string path = Path.Combine(playback, dll);
                if (!File.Exists(path)) { playbackReady = false; results[0] = UiText.Format("Missing {0}", dll); break; }
                if (!IsNativeFile(path, false, true) || !FFmpegRuntime.PlaybackMachineMatches(path, true))
                {
                    playbackReady = false;
                    results[0] = UiText.Format("Incompatible x64 DLL: {0}", dll);
                    break;
                }
            }
            string encoderVersion = null, probeVersion = null;
            results[1] = BinaryStatus(encoder, "ffmpeg", installed, token, out encoderVersion);
            results[2] = BinaryStatus(probe, "ffprobe", installed, token, out probeVersion);
            if (encoderVersion != null && probeVersion != null &&
                !string.Equals(encoderVersion, probeVersion, StringComparison.OrdinalIgnoreCase))
                results[2] = UiText.Format("Version {0} differs from FFmpeg. Use the same package.", probeVersion);
            encoderReady = installed && encoderVersion != null && probeVersion != null &&
                string.Equals(encoderVersion, probeVersion, StringComparison.OrdinalIgnoreCase);
            ready = playbackReady && encoderReady;
            return results;
        }

        private static string BinaryStatus(string path, string name, bool installed, CancellationToken token, out string version)
        {
            version = null;
            if (!File.Exists(path)) return UiText.Format("Missing {0}", name + ".exe");
            if (!IsNativeFile(path, false, false)) return UiText.Format("Incompatible Windows executable: {0}", name + ".exe");
            if (!installed) return UiText.Get("File found · not executed");
            try
            {
                version = FFmpegRuntime.CheckBinary(path, name, token);
                return UiText.Format("Verified · {0}", version);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is Win32Exception || ex is UnauthorizedAccessException)
            {
                return UiText.Format("Could not run {0}", name + ".exe");
            }
        }

        internal static bool IsNativeFile(string path, bool x86Only, bool dll)
        {
            try
            {
                using (var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var r = new BinaryReader(f))
                {
                    if (f.Length < 64 || r.ReadUInt16() != 0x5a4d) return false;
                    f.Position = 60;
                    int offset = r.ReadInt32();
                    if (offset < 64 || offset > f.Length - 26) return false;
                    f.Position = offset;
                    if (r.ReadUInt32() != 0x00004550) return false;
                    ushort machine = r.ReadUInt16();
                    if (machine != 0x014c && (x86Only || !Environment.Is64BitOperatingSystem || machine != 0x8664)) return false;
                    f.Position = offset + 22;
                    ushort flags = r.ReadUInt16();
                    ushort magic = r.ReadUInt16();
                    return (flags & 2) != 0 && ((flags & 0x2000) != 0) == dll &&
                        magic == (machine == 0x014c ? 0x010b : 0x020b);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }
    }
}
