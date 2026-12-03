using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
#if !JVT_FLYLEAF_EVALUATION
using Unosquare.FFME;
#endif

namespace JVTWpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool checkOnly = e.Args.Length == 1 && e.Args[0] == "--check-ffmpeg";
#if JVT_FLYLEAF_EVALUATION
            bool flyleafSmoke = e.Args.Length == 3 && e.Args[0] == "--smoke-flyleaf";
#endif
#if JVT_X64_EVALUATION
            if (e.Args.Length == 1 && e.Args[0] == "--check-evaluation-host")
            {
                Shutdown(Environment.Is64BitProcess && AppPaths.IsX64Evaluation ? 0 : 2);
                return;
            }
            // Never opt into this host by double-clicking or registering it in Explorer.
            // Evaluation can read an exported session, but cannot use production settings/output.
            bool allowed = checkOnly || e.Args.Length > 0 && e.Args[0] == "--evaluate-playback";
#if JVT_FLYLEAF_EVALUATION
            allowed |= flyleafSmoke;
#endif
            if (!allowed)
            {
                MessageBox.Show(UiText.Get("This is an isolated playback evaluation. Use --evaluate-playback."),
                    UiText.Get("FFmpeg setup"), MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(3);
                return;
            }
            var recordingArgs = checkOnly ? e.Args : Array.FindAll(e.Args, value => value != "--evaluate-playback");
#if JVT_FLYLEAF_EVALUATION
            if (flyleafSmoke) recordingArgs = new[] { e.Args[1] };
#endif
#else
            var recordingArgs = e.Args;
#endif
            if (!checkOnly) UiText.LoadPreference();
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
#if JVT_FLYLEAF_EVALUATION
                FlyleafEvaluationRuntime.Initialize();
#else
                Library.FFmpegDirectory = FFmpegRuntime.GetPlaybackDirectory();
                Library.LoadFFmpeg();
#endif
                if (checkOnly) Task.Run((Action)FFmpegRuntime.CheckEncoder).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                string details = UiText.Get("JVT could not initialize FFmpeg.\n\n") + ex.Message;
                if (!checkOnly
#if JVT_FLYLEAF_EVALUATION
                    && !flyleafSmoke
#endif
                    )
                {
                    if (AppPaths.IsX64Evaluation) new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot, details).ShowDialog();
                    else new RecordingSetupWizard(details).ShowDialog();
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
            if (!AppPaths.IsX64Evaluation && ShouldOfferRecordingSetup())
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
            if (!AppPaths.IsX64Evaluation)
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
            var window = new MainWindow(null, mode) { InitialRecording = initialRecording, EncoderWarning = encoderWarning, StartupRecoveryEnabled = !AppPaths.IsX64Evaluation };
            MainWindow = window;
#if JVT_FLYLEAF_EVALUATION
            if (flyleafSmoke) window.AttachFlyleafSmoke(e.Args[2]);
#endif
            window.Show();
            if (encoderWarning != null && !setupShown && FFmpegSetupWindow.TakeEncoderSetupHint())
            {
                var guide = new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot,
                    UiText.Get("You can close this assistant and use playback without the export tools."))
                    { Owner = window };
                guide.Show();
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
        internal static readonly string[] PlaybackDlls =
        {
            "avcodec-58.dll", "avdevice-58.dll", "avfilter-7.dll", "avformat-58.dll",
            "avutil-56.dll", "postproc-55.dll", "swresample-3.dll", "swscale-5.dll"
        };

        internal static string GetPlaybackDirectory()
        {
            bool x64 = AppPaths.IsX64Evaluation;
            string directory = x64 ? Path.Combine(InstallationRoot, "playback-x64-evaluation") : PlaybackPath(InstallationRoot);
            if (Environment.Is64BitProcess != x64)
                throw new InvalidDataException(UiText.Get("The JVT host does not match the expected playback architecture."));
            foreach (string dll in PlaybackDlls)
            {
                string path = Path.Combine(directory, dll);
                if (!File.Exists(path))
                    throw new FileNotFoundException(UiText.Format(
                        "Preview needs matching {0} FFmpeg 4.1 shared DLLs in {1}. Missing {2}. The encoder executable belongs in the encoder folder.",
                        x64 ? "x64" : "x86", directory, dll));
                if (!PlaybackMachineMatches(path, x64))
                    throw new InvalidDataException(UiText.Format("Playback DLL {0} does not match the required {1} architecture.",
                        dll, x64 ? "x64" : "x86"));
            }
            return directory;
        }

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

        internal static string PlaybackPath(string root)
        {
            string separate = Path.Combine(root, "playback");
            return Directory.Exists(separate) ? separate : root;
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
