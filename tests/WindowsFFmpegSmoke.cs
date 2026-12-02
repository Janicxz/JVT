using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using JVTWpf;
using Unosquare.FFME;

internal static class WindowsFFmpegSmoke
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string sample = Path.GetFullPath(args[0]);
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Library.FFmpegDirectory = Path.Combine(dir, @"ffmpeg\playback");
            Library.LoadFFmpeg();

            var window = new MainWindow();
            var player = (Unosquare.FFME.MediaElement)window.FindName("ffmePlayer");
            var frame = new DispatcherFrame();
            bool ready = false;
            var timeout = new DispatcherTimer() { Interval = TimeSpan.FromSeconds(35) };
            timeout.Tick += (s, e) => { frame.Continue = false; };
            player.MediaReady += (s, e) => { ready = true; frame.Continue = false; };
            window.Loaded += (s, e) => window.GetType().GetMethod("loadVideo",
                BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, new object[] { sample });
            window.Show();
            timeout.Start();
            if (!ready) Dispatcher.PushFrame(frame);
            timeout.Stop();
            if (!ready) throw new Exception("JVT playback never reached MediaReady for the test MP4.");
            Console.WriteLine("The JVT window opened the test clip and reached MediaReady.");
            window.Close();
            app.Shutdown();

            var clips = new ObservableCollection<VideoClip>();
            for (int i = 1; i <= 2; i++)
                clips.Add(new VideoClip { filePath = sample, OutputName = "segment-" + i + ".mp4",
                    Start = TimeSpan.FromSeconds(i - 1), End = TimeSpan.FromSeconds(i),
                    Volume = 100, HasAudio = true, Merge = true, Encode = true });
            var encoderType = typeof(VideoClip).Assembly.GetType("JVTWpf.FFmpegEncoder", true);
            var encoder = Activator.CreateInstance(encoderType, new object[] { clips });
            encoderType.GetMethod("Encode").Invoke(encoder, new object[] { 320, 240, 1000, 24, false });

            foreach (var name in new[] { "segment-1.mp4", "segment-2.mp4", "segment-1.mp4_merged.mp4" })
            {
                var file = new FileInfo(Path.Combine(Environment.CurrentDirectory, "videos", name));
                if (!file.Exists || file.Length < 1000) throw new Exception("Missing output: " + name);
                using (var probe = Process.Start(new ProcessStartInfo {
                    FileName = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe"),
                    Arguments = "-hide_banner -loglevel error -i \"" + file.FullName +
                        "\" -map 0:v:0 -map 0:a:0 -f null NUL",
                    UseShellExecute = false }))
                {
                    probe.WaitForExit();
                    if (probe.ExitCode != 0) throw new Exception("Cannot decode video and audio in " + name);
                }
            }
            Console.WriteLine("Each clip and the merged MP4 have decodable video and audio.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
