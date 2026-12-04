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
        private readonly StackPanel automatic;
        private readonly Button installButton, cancelInstall;
        private readonly ProgressBar installProgress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        private CancellationTokenSource install;
        private bool encoderNeeded;
        private CancellationTokenSource checks;
        private bool closing;
        private readonly bool embedded;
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
        {
            this.runtimeRoot = runtimeRoot;
            this.embedded = embedded;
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
            automatic.Children.Add(new TextBlock { Text = UiText.Get("Automatic encoder setup"),
                FontSize = 17, FontWeight = FontWeights.SemiBold });
            automatic.Children.Add(Text(UiText.Format("Gyan.dev FFmpeg {0} Essentials · Windows x64 · 119 MB · GPL build · ffmpeg.exe + ffprobe.exe",
                FfmpegDependencyInstaller.Version)));
            automatic.Children.Add(Text(UiText.Format("Install to: {0}", FfmpegDependencyInstaller.Destination(runtimeRoot))));
            automatic.Children.Add(Text("This installs only the standalone encoder and probe. Preview playback libraries are still installed manually."));
            var downloadActions = new WrapPanel();
            installButton = MakeButton("Download and install encoder tools…", async () => await InstallEncoderAsync());
            installButton.SetResourceReference(StyleProperty, "UiPrimaryButton");
            System.Windows.Automation.AutomationProperties.SetAutomationId(installButton, "downloadFfmpegTools");
            cancelInstall = MakeButton("Cancel download", () => install?.Cancel());
            cancelInstall.IsEnabled = false;
            downloadActions.Children.Add(installButton);
            downloadActions.Children.Add(cancelInstall);
            downloadActions.Children.Add(MakeButton("Upstream source and build", () => OpenDirectory(FfmpegDependencyInstaller.SourceUrl)));
            downloadActions.Children.Add(MakeButton("License information", () => OpenDirectory(FfmpegDependencyInstaller.LicenseUrl)));
            automatic.Children.Add(downloadActions);
            automatic.Children.Add(installProgress);
            panel.Children.Add(automatic);
            panel.Children.Add(Text("Manual and offline installation"));
            panel.Children.Add(Text("Get the original compatible playback DLL set or keep a known working copy. Get a standalone Windows encoder package from a distributor listed by FFmpeg. Review its source, license and published checksums before extracting it."));
            panel.Children.Add(Text(UiText.Format("Put the complete playback DLL set in {0}. Put ffmpeg.exe and ffprobe.exe together in ffmpeg/encoder. Back up existing files before copying and restart JVT after changing playback DLLs.",
                "ffmpeg/" + FFmpegSetupCheck.PlaybackFolderName)));
            var destination = new TextBox { Text = runtimeRoot, IsReadOnly = true, Margin = new Thickness(0, 6, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(destination, UiText.Get("FFmpeg installation location"));
            panel.Children.Add(destination);

            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            var folder = MakeButton("Open JVT folder", () => OpenDirectory(Path.GetDirectoryName(runtimeRoot)));
            actions.Children.Add(folder);
            inspect = MakeButton("Inspect extracted folder…", InspectFolder);
            actions.Children.Add(inspect);
            recheck = MakeButton("Recheck installed tools", async () => await RecheckAsync());
            recheck.SetResourceReference(StyleProperty, "UiPrimaryButton");
            actions.Children.Add(recheck);
            if (!embedded) actions.Children.Add(MakeButton("Close", Close));
            panel.Children.Add(actions);
            report = Text(startupError);
            System.Windows.Automation.AutomationProperties.SetName(report, UiText.Get("Setup results"));
            panel.Children.Add(report);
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

        private async Task InstallEncoderAsync()
        {
            if (install != null || checks != null || closing || !encoderNeeded || !FfmpegDependencyInstaller.Supported) return;
            if (ExportQueue.Shared.HasWork)
            {
                report.Text = UiText.Get("Wait for active exports before repairing the encoder.");
                return;
            }
            var owner = Window.GetWindow(automatic);
            var prompt = UiText.Format("Download Gyan.dev FFmpeg {0} Essentials (Windows x64, 119 MB, GPL build) directly from its provider? A working encoder pair is kept. An incomplete pair is backed up before replacement. Destination: {1}",
                FfmpegDependencyInstaller.Version, FfmpegDependencyInstaller.Destination(runtimeRoot));
            var answer = owner != null ? MessageBox.Show(owner, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
                : MessageBox.Show(prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            var own = new CancellationTokenSource();
            install = own;
            recheck.IsEnabled = inspect.IsEnabled = installButton.IsEnabled = false;
            cancelInstall.IsEnabled = true;
            installProgress.Visibility = Visibility.Visible;
            installProgress.IsIndeterminate = true;
            if (embedded) DependenciesChecked(false);
            string message;
            try
            {
                var changes = new Progress<Tuple<string, int>>(value =>
                {
                    if (install != own || closing) return;
                    installProgress.IsIndeterminate = value.Item2 < 0;
                    if (value.Item2 >= 0) installProgress.Value = value.Item2;
                    report.Text = value.Item2 >= 0 ? UiText.Format(value.Item1, value.Item2) : UiText.Get(value.Item1);
                });
                string backup = await FfmpegDependencyInstaller.InstallAsync(runtimeRoot, changes, own.Token);
                message = backup == null ? UiText.Get("Standalone encoder tools are ready. Playback setup is separate.") :
                    UiText.Format("Encoder tools installed. Previous files kept in {0}", backup);
            }
            catch (OperationCanceledException) { message = UiText.Get("Encoder setup cancelled. Existing files were kept."); }
            catch (Exception ex) when (FfmpegDependencyInstaller.IsInstallError(ex))
            { message = UiText.Get("Automatic encoder setup failed. Retry or use manual setup.") + Environment.NewLine + ex.Message; }
            finally
            {
                install = null;
                own.Dispose();
                cancelInstall.IsEnabled = false;
                installProgress.Visibility = Visibility.Collapsed;
            }
            if (!closing) await RecheckAsync(message);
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

        internal async Task RecheckAsync(string startupError = null)
        {
            if (checks != null || install != null || closing) return;
            recheck.IsEnabled = inspect.IsEnabled = installButton.IsEnabled = false;
            if (embedded) DependenciesChecked(false);
            playbackStatus.Text = encoderStatus.Text = probeStatus.Text = UiText.Get("Checking…");
            var current = new CancellationTokenSource();
            checks = current;
            string[] results = null;
            bool ready = false, encoderReady = false;
            try { results = await Task.Run(() => FFmpegSetupCheck.InspectDetailed(runtimeRoot, true, current.Token, out ready, out encoderReady)).ConfigureAwait(false); }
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
                            report.Text = startupError ?? "";
                        }
                        if (results == null && startupError != null) report.Text = startupError;
                        encoderNeeded = !encoderReady;
                        automatic.Visibility = encoderNeeded && FfmpegDependencyInstaller.Supported ? Visibility.Visible : Visibility.Collapsed;
                        installButton.IsEnabled = encoderNeeded && FfmpegDependencyInstaller.Supported;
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

        internal static string PlaybackFolderName =>
#if JVT_FLYLEAF_EVALUATION
            "playback-flyleaf-x64";
#else
            AppPaths.IsX64Evaluation ? "playback-x64-evaluation" : "playback";
#endif
        internal static string PlaybackDescription =>
#if JVT_FLYLEAF_EVALUATION
            "64-bit Flyleaf FFmpeg 9 shared DLLs";
#else
            AppPaths.IsX64Evaluation ? "64-bit FFmpeg 4.1 shared DLLs" : "32-bit FFmpeg 4.1 shared DLLs";
#endif
        internal static string[] InspectDetailed(string root, bool installed, CancellationToken token, out bool ready, out bool encoderReady)
        {
            bool playbackReady = true;
            bool x64 = AppPaths.IsX64Evaluation;
            string playback = x64 && installed ? Path.Combine(root, PlaybackFolderName) : FFmpegRuntime.PlaybackPath(root);
            string encoder = FFmpegRuntime.EncoderPath(root);
            if (!installed && !File.Exists(encoder))
            {
                string bin = Path.Combine(root, "bin", "ffmpeg.exe");
                if (File.Exists(bin)) encoder = bin;
            }
            string probe = Path.Combine(Path.GetDirectoryName(encoder), "ffprobe.exe");
            var results = new string[3];
            results[0] = UiText.Get("Files found · startup verifies loading");
#if JVT_FLYLEAF_EVALUATION
            foreach (var dll in FlyleafEvaluationRuntime.NativeLibraries)
#else
            foreach (var dll in FFmpegRuntime.PlaybackDlls)
#endif
            {
                token.ThrowIfCancellationRequested();
                string path = Path.Combine(playback, dll);
                if (!File.Exists(path)) { playbackReady = false; results[0] = UiText.Format("Missing {0}", dll); break; }
                if (!IsNativeFile(path, !x64, true) || !FFmpegRuntime.PlaybackMachineMatches(path, x64))
                {
                    playbackReady = false;
                    results[0] = UiText.Format(x64 ? "Incompatible x64 DLL: {0}" : "Incompatible x86 DLL: {0}", dll);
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
