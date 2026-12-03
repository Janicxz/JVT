using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Unosquare.FFME;

namespace JVTWpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool checkOnly = e.Args.Length == 1 && e.Args[0] == "--check-ffmpeg";
            if (!checkOnly) UiText.LoadPreference();
            string initialRecording = null;
            if (!checkOnly)
            {
                try { initialRecording = AppPaths.StartupRecording(e.Args); }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException)
                {
                    MessageBox.Show(ex.Message, UiText.Get("Open recording"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                    return;
                }
            }
            try
            {
                Library.FFmpegDirectory = FFmpegRuntime.GetPlaybackDirectory();
                Library.LoadFFmpeg();
                if (checkOnly) Task.Run((Action)FFmpegRuntime.CheckEncoder).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                string details = UiText.Get("JVT could not initialize FFmpeg.\n\n") + ex.Message;
                if (!checkOnly)
                    new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot, details).ShowDialog();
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
            var window = new MainWindow { InitialRecording = initialRecording, EncoderWarning = encoderWarning };
            MainWindow = window;
            window.Show();
            if (encoderWarning != null && FFmpegSetupWindow.TakeEncoderSetupHint())
            {
                var guide = new FFmpegSetupWindow(FFmpegRuntime.InstallationRoot,
                    UiText.Get("You can close this assistant and use playback without the export tools."))
                    { Owner = window };
                guide.Show();
            }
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
            string directory = PlaybackPath(InstallationRoot);
            foreach (string dll in PlaybackDlls)
            {
                if (!File.Exists(Path.Combine(directory, dll)))
                    throw new FileNotFoundException(
                        "Preview needs the 32-bit FFmpeg 4.1 shared DLLs in " + directory +
                        ". Missing " + dll + ". Put newer ffmpeg.exe builds in the encoder folder, not here.");
            }
            return directory;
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
