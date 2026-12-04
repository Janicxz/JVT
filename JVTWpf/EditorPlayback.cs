using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace JVTWpf
{
    // WPF owns the surface and its placement. The editor owns clip ranges, the
    // timeline and sequence revisions. Neither owns native playback commands.
    internal interface IEditorPlayback
    {
        event EventHandler Opening;
        event EventHandler Ready;
        event EventHandler Failed;
        FrameworkElement View { get; }
        bool CanMirrorVisual { get; }
        int VideoWidth { get; }
        int VideoHeight { get; }
        BitmapSource Snapshot(int width = 0);
        bool UndockNative();
        void DockNative();
        bool IsNativeDetached { get; }
        void BindNativeInput(KeyEventHandler keys, DragEventHandler dropped, Action docked);
        event Action<TimeSpan> PositionChanged;
        bool IsOpen { get; }
        bool IsPaused { get; }
        bool IsSeeking { get; }
        bool IsPlaying { get; }
        bool HasVideo { get; }
        bool HasAudio { get; }
        bool HasEnded { get; }
        TimeSpan Position { get; }
        TimeSpan ActualPosition { get; }
        TimeSpan Duration { get; }
        double FrameRate { get; }
        string MediaPath { get; }
        string VideoCodec { get; }
        int StreamCount { get; }
        double Speed { get; set; }
        double Volume { get; set; }
        void EnableSourceLoop();
        void OpenSource(string path, bool paused = false);
        void RequestSeek(TimeSpan target);
        Task<bool> OpenReadyAsync(string path);
        Task<bool> SeekAsync(TimeSpan target, Func<bool> isCurrent);
        Task<bool> SeekReadyAsync(TimeSpan target, Func<bool> isCurrent);
        Task<bool> PauseAsync(Func<bool> isCurrent = null);
        Task<bool> PlayAsync(Func<bool> isCurrent = null);
        Task<bool> StepAsync(bool forward);
        Task<bool> CloseAsync();
        Task ReleaseAsync();
    }

    internal static class EditorPlayback
    {
        internal static IEditorPlayback Create(bool startPaused)
        {
            return new FlyleafEditorPlayback(startPaused);
        }
    }

}
