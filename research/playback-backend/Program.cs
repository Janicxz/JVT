using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using LibVLCSharp.Shared;
using LibVLCSharp.WPF;

namespace JVT.PlaybackResearch;

// Narrow playback use cases are independent of clip state and of the standalone FFmpeg encoder.
internal interface IPlaybackProbe
{
    bool OpeningFailed { get; }
    bool Rendering { get; }
    bool Paused { get; }
    bool Seekable { get; }
    long Time { get; }
    long Duration { get; }
    int[] AudioTracks { get; }
    int ActiveAudioTrack { get; }
    void Open(string path);
    void Seek(long milliseconds);
    void Pause();
    void StepForward();
    bool SetAudioTrack(int id);
}

internal sealed class VlcProbe : IPlaybackProbe, IDisposable
{
    private readonly LibVLC library;
    private readonly MediaPlayer player;
    private Media? media;
    internal VlcProbe(LibVLC library, VideoView view)
    {
        this.library = library;
        player = new MediaPlayer(library);
        view.MediaPlayer = player;
    }

    public bool OpeningFailed => player.State == VLCState.Error;
    public bool Rendering => player.VoutCount > 0 && player.Time >= 50;
    public bool Paused => player.State == VLCState.Paused;
    public bool Seekable => player.IsSeekable;
    public long Time => player.Time;
    public long Duration => player.Length;
    public int[] AudioTracks => player.AudioTrackDescription?.Where(track => track.Id >= 0).Select(track => track.Id).ToArray() ?? Array.Empty<int>();
    public int ActiveAudioTrack => player.AudioTrack;

    public void Open(string path)
    {
        if (media != null)
        {
            player.Stop();
            media.Dispose();
        }
        media = new Media(library, Path.GetFullPath(path), FromType.FromPath);
        if (!player.Play(media)) throw new InvalidOperationException("VLC refused to start playback.");
    }

    public void Seek(long milliseconds) => player.Time = milliseconds;
    public void Pause() => player.SetPause(true);
    public void StepForward() => player.NextFrame();
    public bool SetAudioTrack(int id) => player.SetAudioTrack(id);

    public void Dispose()
    {
        player.Stop();
        media?.Dispose();
        player.Dispose();
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2 || args.Any(path => !File.Exists(path)))
        {
            Console.Error.WriteLine("Provide a two-audio-track H.264 MP4 and an AV1 fixture.");
            return 2;
        }

        string root = AppContext.BaseDirectory;
        string? lib = Directory.EnumerateFiles(root, "libvlc.dll", SearchOption.AllDirectories)
            .FirstOrDefault(path => path.Contains("x64", StringComparison.OrdinalIgnoreCase));
        if (lib == null) throw new FileNotFoundException("The local x64 libvlc.dll was not copied to the build.");
        string native = Path.GetDirectoryName(lib)!;
        // Explicit path verifies this prototype doesn't need a globally installed VLC or the runner's CWD.
        var start = Stopwatch.StartNew();
        Core.Initialize(native);
        using var vlc = new LibVLC("--quiet", "--no-video-title-show", "--avcodec-hw=none", "--aout=dummy");
        long nativeInitMs = start.ElapsedMilliseconds;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var view = new VideoView();
        var window = new Window { Title = "JVT playback backend probe", Width = 580, Height = 380, Content = view };
        using var probe = new VlcProbe(vlc, view);
        window.Loaded += async (sender, eventArgs) =>
        {
            try
            {
                var metrics = await Measure(probe, args[0], args[1]);
                var payloadBytes = Directory.EnumerateFiles(native, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    backend = "LibVLCSharp.WPF 3.10.2 / LibVLC 3.0.24",
                    target = ".NET 10 WPF win-x64",
                    nativeInitMs,
                    nativePayloadBytes = payloadBytes,
                    metrics.h264OpenMs,
                    metrics.seekMs,
                    metrics.seekClockMs,
                    metrics.audioTracks,
                    metrics.switchedAudio,
                    metrics.forwardStepChangedClock,
                    backwardStepApi = false,
                    metrics.av1OpenMs,
                    audioOutput = "Dummy output on CI; physical playback not checked"
                }, new JsonSerializerOptions { WriteIndented = true }));
                view.MediaPlayer = null;
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                view.MediaPlayer = null;
                app.Shutdown(1);
            }
        };
        return app.Run(window);
    }

    private static async Task<(long h264OpenMs, long seekMs, long seekClockMs,
        int audioTracks, bool switchedAudio, bool forwardStepChangedClock, long av1OpenMs)> Measure(
        IPlaybackProbe player, string h264, string av1)
    {
        var watch = Stopwatch.StartNew();
        player.Open(h264);
        await Wait(player, () => player.Rendering && player.Seekable, "H.264 video output");
        long h264OpenMs = watch.ElapsedMilliseconds;
        await Wait(player, () => player.AudioTracks.Length == 2, "two selectable AAC tracks");
        var tracks = player.AudioTracks;
        int other = tracks.First(track => track != player.ActiveAudioTrack);
        if (!player.SetAudioTrack(other)) throw new InvalidOperationException("VLC refused the alternate track.");
        await Wait(player, () => player.ActiveAudioTrack == other, "the alternate track to become active");

        player.Pause();
        await Wait(player, () => player.Paused, "paused playback");
        watch.Restart();
        const long seekTarget = 1800;
        player.Seek(seekTarget);
        await Wait(player, () => Math.Abs(player.Time - seekTarget) <= 180, "a paused seek within 180 ms");
        long seekMs = watch.ElapsedMilliseconds, seekClock = player.Time;
        player.StepForward();
        bool stepped = await TryWait(player, () => player.Time > seekClock, 1000);
        watch.Restart();
        player.Open(av1);
        await Wait(player, () => player.Rendering && player.Seekable && player.Duration is >= 1500 and <= 2500, "AV1 video output");
        return (h264OpenMs, seekMs, seekClock, tracks.Length, true, stepped, watch.ElapsedMilliseconds);
    }

    private static async Task Wait(IPlaybackProbe probe, Func<bool> test, string label)
    {
        if (!await TryWait(probe, test, 15000)) throw new TimeoutException("Timed out waiting for " + label + ".");
    }

    private static async Task<bool> TryWait(IPlaybackProbe probe, Func<bool> test, int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < milliseconds)
        {
            if (probe.OpeningFailed) throw new InvalidOperationException("The playback backend reported a native error.");
            if (test()) return true;
            await Task.Delay(25);
        }
        return false;
    }
}
