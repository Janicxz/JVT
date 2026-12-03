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
            playbackStatus = AddComponent(list, "Playback runtime", AppPaths.IsX64Evaluation ? "64-bit FFmpeg 4.1 shared DLLs" : "32-bit FFmpeg 4.1 shared DLLs");
            encoderStatus = AddComponent(list, "Standalone FFmpeg", "Standalone Windows ffmpeg.exe");
            probeStatus = AddComponent(list, "FFprobe", "ffprobe.exe from the same package as ffmpeg.exe");
            card.Child = list;
            panel.Children.Add(card);

            panel.Children.Add(Text("Manual installation · no downloads or runtime file changes by JVT"));
            panel.Children.Add(Text("Get the original compatible playback DLL set or keep a known working copy. Get a standalone Windows encoder package from a distributor listed by FFmpeg. Review its source, license and published checksums before extracting it."));
            panel.Children.Add(Text("Back up any existing runtime before copying. Put the complete playback DLL set in ffmpeg/playback and copy ffmpeg.exe and ffprobe.exe together to ffmpeg/encoder. Restart JVT after changing the playback DLLs. If a repair fails, close JVT and restore the backup."));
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
            Closed += (s, e) =>
            {
                closing = true;
                checks?.Cancel();
            };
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
            if (checks != null || closing) return;
            recheck.IsEnabled = inspect.IsEnabled = false;
            if (embedded) DependenciesChecked(false);
            playbackStatus.Text = encoderStatus.Text = probeStatus.Text = UiText.Get("Checking…");
            var current = new CancellationTokenSource();
            checks = current;
            string[] results = null;
            bool ready = false;
            try { results = await Task.Run(() => FFmpegSetupCheck.InspectWithReady(runtimeRoot, true, current.Token, out ready)).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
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
            bool playbackReady = true;
            bool x64 = AppPaths.IsX64Evaluation;
            string playback = x64 && installed ? Path.Combine(root, "playback-x64-evaluation") : FFmpegRuntime.PlaybackPath(root);
            string encoder = FFmpegRuntime.EncoderPath(root);
            if (!installed && !File.Exists(encoder))
            {
                string bin = Path.Combine(root, "bin", "ffmpeg.exe");
                if (File.Exists(bin)) encoder = bin;
            }
            string probe = Path.Combine(Path.GetDirectoryName(encoder), "ffprobe.exe");
            var results = new string[3];
            results[0] = UiText.Get("Files found · startup verifies loading");
            foreach (var dll in FFmpegRuntime.PlaybackDlls)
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
            ready = installed && playbackReady && encoderVersion != null && probeVersion != null &&
                string.Equals(encoderVersion, probeVersion, StringComparison.OrdinalIgnoreCase);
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

        private static bool IsNativeFile(string path, bool x86Only, bool dll)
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
