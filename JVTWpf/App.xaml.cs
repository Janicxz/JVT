using System;
using System.IO;
using System.Windows;
using Unosquare.FFME;

namespace JVTWpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool checkOnly = Array.IndexOf(e.Args, "--check-ffmpeg") >= 0;
            try
            {
                Library.FFmpegDirectory = FFmpegRuntime.GetPlaybackDirectory();
                Library.LoadFFmpeg();
                if (checkOnly)
                    FFmpegRuntime.GetEncoderPath();
            }
            catch (Exception ex)
            {
                string details = "JVT could not initialize FFmpeg.\n\n" + ex.Message;
                if (!checkOnly)
                    MessageBox.Show(details, "FFmpeg setup", MessageBoxButton.OK, MessageBoxImage.Error);
                Console.Error.WriteLine(details);
                Shutdown(2);
                return;
            }

            if (checkOnly)
            {
                Shutdown(0);
                return;
            }

            MainWindow = new MainWindow();
            MainWindow.Show();
        }
    }

    internal static class FFmpegRuntime
    {
        private static readonly string Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg");
        private static readonly string[] PlaybackDlls =
        {
            "avcodec-58.dll", "avdevice-58.dll", "avfilter-7.dll", "avformat-58.dll",
            "avutil-56.dll", "postproc-55.dll", "swresample-3.dll", "swscale-5.dll"
        };

        internal static string GetPlaybackDirectory()
        {
            string separate = Path.Combine(Root, "playback");
            string directory = Directory.Exists(separate) ? separate : Root;
            foreach (string dll in PlaybackDlls)
            {
                if (!File.Exists(Path.Combine(directory, dll)))
                    throw new FileNotFoundException(
                        "Preview needs the 32-bit FFmpeg 4.1 shared DLLs in " + directory +
                        ". Missing " + dll + ". Put newer ffmpeg.exe builds in the encoder folder, not here.");
            }
            return directory;
        }

        internal static string GetEncoderPath()
        {
            string preferred = Path.Combine(Root, "encoder", "ffmpeg.exe");
            if (File.Exists(preferred))
                return preferred;
            string legacy = Path.Combine(Root, "ffmpeg.exe");
            if (File.Exists(legacy))
                return legacy;
            throw new FileNotFoundException("Put a standalone ffmpeg.exe in " + Path.GetDirectoryName(preferred) + ".");
        }
    }
}
