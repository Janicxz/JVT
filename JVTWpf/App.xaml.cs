using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace JVTWpf
{
    public partial class App : Application
    {
        // A failed relaunch can show repair instructions but must never trigger another restart.
        private const string PlaybackSetupRelaunch = "--after-playback-setup";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Length == 2 && e.Args[0] == FlyleafDependencyInstaller.ProbeArgument)
            {
                try { FlyleafDependencyInstaller.ValidateProbeFiles(e.Args[1]); FlyleafRuntime.Initialize(e.Args[1]); Shutdown(0); }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); Shutdown(2); }
                return;
            }
            if (e.Args.Length == 1 && e.Args[0] == FlyleafDependencyInstaller.InstalledProbeArgument)
            {
                try
                {
                    FlyleafRuntime.Initialize(FFmpegRuntime.InstallationRoot);
                    Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); Shutdown(2); }
                return;
            }
            bool afterPlaybackSetup = e.Args.Length > 0 && e.Args[0] == PlaybackSetupRelaunch;
            bool checkOnly = e.Args.Length == 1 && e.Args[0] == "--check-ffmpeg";
            bool flyleafSmoke = FlyleafRuntime.SoftwareTest && e.Args.Length == 3 && e.Args[0] == "--smoke-flyleaf";
            var recordingArgs = afterPlaybackSetup ? e.Args.Skip(1).ToArray() :
                (flyleafSmoke ? new[] { e.Args[1] } : e.Args);
            if (!checkOnly)
            {
                UiText.LoadPreference();
                if (!flyleafSmoke && !afterPlaybackSetup && ShouldOfferSetupLanguage())
                {
                    // Choose before constructing any localized UI. A successful choice also
                    // persists across FFmpeg repair and the first-run playback relaunch.
                    var previousShutdownMode = ShutdownMode;
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    bool continueSetup;
                    try
                    {
                        var language = new SetupLanguageWindow();
                        continueSetup = language.ShowDialog() == true;
                        MainWindow = null;
                    }
                    finally
                    {
                        ShutdownMode = previousShutdownMode;
                    }
                    if (!continueSetup)
                    {
                        Shutdown(0);
                        return;
                    }
                    UiText.LoadPreference();
                }
            }
            string initialRecording = null;
            if (!checkOnly)
            {
                try { initialRecording = AppPaths.StartupRecording(recordingArgs); }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException)
                {
                    MessageBox.Show(ex.Message, UiText.Get("Open recording"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                    return;
                }
            }
            try
            {
                FlyleafRuntime.Initialize();
                if (checkOnly) Task.Run((Action)FFmpegRuntime.CheckEncoder).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                string details = UiText.Get("JVT could not initialize FFmpeg.\n\n") + ex.Message;
                if (!checkOnly && !flyleafSmoke)
                {
                    // This is the only window so far. Closing it must not end the process before
                    // we can relaunch, or let an in-editor repair interrupt editing or exports.
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    var wizard = new RecordingSetupWizard(details, !afterPlaybackSetup && ShouldOfferRecordingSetup());
                    wizard.ShowDialog();
                    if (wizard.RestartAfterSetup && TryRestartAfterPlaybackSetup(initialRecording))
                    {
                        Shutdown(0);
                        return;
                    }
                }
                Console.Error.WriteLine(details);
                Shutdown(2);
                return;
            }

            if (checkOnly)
            {
                Shutdown(0);
                return;
            }

            string encoderWarning = null;
            try { Task.Run((Action)FFmpegRuntime.CheckEncoder).GetAwaiter().GetResult(); }
            catch (Exception ex) { encoderWarning = ex.Message; }
            // The welcome owns no playback resources. Keep the provided recording for MainWindow
            // and do not let closing the welcome terminate the application.
            WorkspaceMode mode = WorkspaceMode.Advanced;
            bool setupShown = false;
            bool allowModePicker = true;
            if (!flyleafSmoke && ShouldOfferRecordingSetup())
            {
                setupShown = true;
                var previousShutdownMode = ShutdownMode;
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    var wizard = new RecordingSetupWizard(encoderWarning);
                    wizard.ShowDialog();
                    allowModePicker = wizard.Applied;
                    if (wizard.Applied)
                    {
                        try { FFmpegRuntime.CheckEncoder(); encoderWarning = null; }
                        catch (Exception ex) { encoderWarning = ex.Message; }
                    }
                    else mode = WorkspaceMode.Simple;
                    MainWindow = null;
                }
                finally { ShutdownMode = previousShutdownMode; }
            }
            if (!flyleafSmoke)
            {
                string preferencePath = Path.Combine(AppPaths.Settings, "workspace-mode.txt");
                var preferred = WorkspaceModePreference.Load(preferencePath);
                if (preferred.HasValue) mode = preferred.Value;
                else if (allowModePicker)
                {
                    var previousShutdownMode = ShutdownMode;
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    try
                    {
                        var welcome = new WorkspaceModePicker(preferencePath);
                        welcome.ShowDialog();
                        mode = welcome.ConfirmedMode ?? WorkspaceMode.Simple;
                        MainWindow = null;
                    }
                    finally { ShutdownMode = previousShutdownMode; }
                }
            }
            var window = new MainWindow(null, mode) { InitialRecording = initialRecording, EncoderWarning = encoderWarning, StartupRecoveryEnabled = !flyleafSmoke };
            MainWindow = window;
            if (flyleafSmoke) window.AttachFlyleafSmoke(e.Args[2]);
            window.Show();
            if (!flyleafSmoke && encoderWarning != null && !setupShown && FFmpegSetupWindow.TakeEncoderSetupHint())
            {
                var guide = new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot,
                    UiText.Get("You can close this assistant and use playback without the export tools."))
                    { Owner = window };
                guide.Show();
            }
        }

        private static bool TryRestartAfterPlaybackSetup(string recording)
        {
            try
            {
                var executable = Environment.ProcessPath;
                if (string.IsNullOrEmpty(executable)) throw new InvalidOperationException("The JVT executable path is unavailable.");
                var start = new ProcessStartInfo(executable) { WorkingDirectory = AppPaths.Root, UseShellExecute = false };
                start.ArgumentList.Add(PlaybackSetupRelaunch);
                if (recording != null)
                {
                    start.ArgumentList.Add("--open");
                    start.ArgumentList.Add(recording);
                }
                using (var restarted = Process.Start(start))
                {
                    if (restarted == null) throw new InvalidOperationException("The JVT process did not start.");
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is Win32Exception || ex is InvalidOperationException ||
                ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Console.Error.WriteLine(ex.Message);
                MessageBox.Show(UiText.Get("Setup was saved, but JVT could not restart. Close this message and reopen JVTWpf.exe from the same folder.") +
                    (recording == null ? "" : Environment.NewLine + UiText.Get("Then open your recording again.")),
                    UiText.Get("Setup wizard"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        internal static bool ShouldOfferSetupLanguage(string settings = null)
        {
            settings = settings ?? AppPaths.Settings;
            if (!ShouldOfferRecordingSetup(settings)) return false;
            try
            {
                var saved = File.ReadAllText(Path.Combine(settings, "language.txt")).Trim();
                return !UiText.AvailableLanguages.Any(choice =>
                    string.Equals(choice.Code, saved, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return true;
            }
        }

        internal static bool ShouldOfferRecordingSetup(string settings = null)
        {
            settings = settings ?? AppPaths.Settings;
            if (RecordingSetupPreferences.Load(Path.Combine(settings, "recording-setup.json")).Completed) return false;
            // Do not turn the upgrade into another prerequisite or prompt users to scan again.
            return !new[] { "workspace-mode.txt", "workspace.txt", "recording-folders.json", "media-library.json" }
                .Any(file => File.Exists(Path.Combine(settings, file)));
        }
    }

    internal static class FFmpegRuntime
    {
        internal static readonly string InstallationRoot = Path.Combine(AppPaths.Root, "ffmpeg");
        internal static bool PlaybackMachineMatches(string path, bool x64)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                // IMAGE_DOS_HEADER.e_lfanew and IMAGE_FILE_HEADER.Machine.
                if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d) return false;
                stream.Position = 0x3c;
                int peOffset = reader.ReadInt32();
                if (peOffset < 64 || peOffset > stream.Length - 6) return false;
                stream.Position = peOffset;
                return reader.ReadUInt32() == 0x00004550 &&
                    reader.ReadUInt16() == (x64 ? 0x8664 : 0x014c);
            }
        }

        internal static void CheckEncoder()
        {
            string exe = GetEncoderPath();
            string probe = Path.Combine(Path.GetDirectoryName(exe), "ffprobe.exe");
            CheckBinary(exe, "ffmpeg", CancellationToken.None);
            if (!File.Exists(probe)) throw new FileNotFoundException("Put ffprobe.exe beside the standalone ffmpeg.exe.");
            CheckBinary(probe, "ffprobe", CancellationToken.None);
        }

        internal static string CheckBinary(string file, string program, CancellationToken token)
        {
            var data = RecentRecordings.Run(file, "-version", 32768, token);
            string prefix = program + " version ";
            string output = Encoding.UTF8.GetString(data);
            if (!output.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Couldn't run " + program + ". Use a standalone Windows build compatible with this PC.");
            var fields = output.Substring(prefix.Length).Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0) throw new InvalidDataException("Missing version details from " + program + ".");
            return fields[0];
        }

        internal static string EncoderPath(string root)
        {
            string preferred = Path.Combine(root, "encoder", "ffmpeg.exe");
            if (File.Exists(preferred)) return preferred;
            string legacy = Path.Combine(root, "ffmpeg.exe");
            return File.Exists(legacy) ? legacy : preferred;
        }

        internal static string GetEncoderPath()
        {
            string path = EncoderPath(InstallationRoot);
            if (File.Exists(path)) return path;
            throw new FileNotFoundException("Put a standalone ffmpeg.exe in " + Path.GetDirectoryName(path) + ".");
        }
    }
}
