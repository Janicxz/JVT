using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using PixelRect = System.Drawing.Rectangle;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private DetachedPreviewWindow detachedPreview;
        private bool updatingDetachedPosition;

        private void ToggleDetachedPreview()
        {
            if (!sourcePlayback.CanMirrorVisual)
            {
                if (sourcePlayback.IsNativeDetached) sourcePlayback.DockNative();
                else if (CanScrubSource() && sourcePlayback.HasVideo) sourcePlayback.UndockNative();
                detachedSourcePlaceholder.Visibility = sourcePlayback.IsNativeDetached ? Visibility.Visible : Visibility.Collapsed;
                RefreshDetachMenu();
                return;
            }
            if (detachedPreview != null)
            {
                DockSourcePreview();
                return;
            }
            if (!CanScrubSource() || !sourcePlayback.HasVideo) return;
            string placement = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workspaceSettingsPath)), "preview-window.txt");
            var window = new DetachedPreviewWindow(sourcePlayback.View, placement) { Owner = this };
            detachedPreview = window;
            window.DockBack.Click += (sender, args) => DockSourcePreview();
            window.PlayPause.Click += (sender, args) => togglePlayerPause(false);
            window.MarkIn.Click += (sender, args) => SetClipStart();
            window.MarkOut.Click += (sender, args) => SetClipEnd();
            window.Playhead.ValueChanged += (sender, args) =>
            {
                if (!updatingDetachedPosition && !window.Playhead.IsMouseCaptured && sourceScrub == null && CanScrubSource())
                    SeekClamped(TimeSpan.FromMilliseconds(args.NewValue));
            };
            window.Playhead.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (!CanScrubSource() || !TryReadSliderPoint(window.Playhead, args, out var target)) return;
                if (!window.Playhead.CaptureMouse()) return;
                window.Playhead.Focus();
                BeginSourceScrub(target);
                args.Handled = true;
            };
            window.Playhead.PreviewMouseMove += (sender, args) =>
            {
                if (sourceScrub?.Held != true || !window.Playhead.IsMouseCaptured) return;
                if (TryReadSliderPoint(window.Playhead, args, out var target))
                    MoveSourceScrub(target, args.LeftButton == MouseButtonState.Pressed);
                if (sourceScrub?.Held != true) window.Playhead.ReleaseMouseCapture();
                args.Handled = true;
            };
            window.Playhead.PreviewMouseLeftButtonUp += (sender, args) =>
            {
                if (sourceScrub?.Held != true || !window.Playhead.IsMouseCaptured) return;
                MoveSourceScrub(TryReadSliderPoint(window.Playhead, args, out var target) ? target : sourceScrub.Target, false);
                window.Playhead.ReleaseMouseCapture();
                args.Handled = true;
            };
            window.Playhead.LostMouseCapture += (sender, args) =>
            {
                if (sourceScrub?.Held == true && !window.Playhead.IsMouseCaptured)
                    MoveSourceScrub(sourceScrub.Target, false);
            };
            window.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Escape) { args.Handled = true; DockSourcePreview(); return; }
                if (args.Key == Key.Space && SpaceBelongsToControl(args.OriginalSource as DependencyObject)) return;
                var command = ShortcutMap.Current.Find(args);
                switch (command)
                {
                    case EditorCommand.TogglePlayback:
                    case EditorCommand.MarkIn:
                    case EditorCommand.MarkOut:
                    case EditorCommand.JumpIn:
                    case EditorCommand.JumpOut:
                    case EditorCommand.JumpStart:
                    case EditorCommand.JumpEnd:
                    case EditorCommand.SeekForward:
                    case EditorCommand.SeekBackward:
                    case EditorCommand.StepBack:
                    case EditorCommand.StepForward:
                        break;
                    default: return;
                }
                args.Handled = HandleEditorShortcut(command, args.Key, args.IsRepeat);
            };

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (sender, args) => RefreshDetachedPreview();
            window.Closed += (sender, args) =>
            {
                timer.Stop();
                if (sourceScrub?.Held == true) MoveSourceScrub(sourceScrub.Target, false);
                detachedPreview = null;
                detachedSourcePlaceholder.Visibility = Visibility.Collapsed;
                RefreshDetachMenu();
            };
            detachedSourcePlaceholder.Visibility = Visibility.Visible;
            RefreshDetachMenu();
            RefreshDetachedPreview();
            window.Show();
            timer.Start();
        }

        private void DockSourcePreview()
        {
            detachedPreview?.Close();
            if (sourcePlayback.IsNativeDetached)
            {
                sourcePlayback.DockNative();
                detachedSourcePlaceholder.Visibility = Visibility.Collapsed;
                RefreshDetachMenu();
            }
        }

        private void RefreshDetachMenu()
        {
            detachSourceMenu.Header = UiText.Get(detachedPreview == null && !sourcePlayback.IsNativeDetached ? "Undock source preview…" : "Dock source preview");
            detachSourceMenu.IsEnabled = detachedPreview != null || sourcePlayback.IsNativeDetached || (CanScrubSource() && sourcePlayback.HasVideo);
        }

        private void RefreshDetachedPreview()
        {
            var window = detachedPreview;
            if (window == null) return;
            bool available = CanScrubSource();
            window.PlayPause.IsEnabled = window.Playhead.IsEnabled = window.MarkIn.IsEnabled = window.MarkOut.IsEnabled = available;
            window.PlayPause.Content = UiText.Get(sourcePlayback.IsPlaying ? "⏸ Pause" : "▶️ Resume");
            window.Title = UiText.Get("Detached source preview") + (currentClip?.filePath == null ? "" : " · " + Path.GetFileName(currentClip.filePath));
            window.UpdateViewport(sourcePlayback.View.ActualWidth, sourcePlayback.View.ActualHeight,
                sourcePlayback.VideoWidth, sourcePlayback.VideoHeight);
            SyncDetachedPlayhead(sourceScrub?.Target ?? (sourcePlayback.IsPaused ? sourcePlayback.ActualPosition : sourcePlayback.Position));
        }

        private void SyncDetachedPlayhead(TimeSpan position)
        {
            var window = detachedPreview;
            if (window == null) return;
            var duration = SourceTimelineDuration;
            window.Readout.Text = SequencePreviewWindow.Clock(position) + " / " + SequencePreviewWindow.Clock(duration);
            updatingDetachedPosition = true;
            try
            {
                window.Playhead.Maximum = duration.TotalMilliseconds;
                window.Playhead.Value = HighlightSelection.Clamp(position, duration).TotalMilliseconds;
            }
            finally { updatingDetachedPosition = false; }
        }
    }

    internal sealed class DetachedPreviewWindow : Window
    {
        internal readonly Slider Playhead = new Slider { Margin = new Thickness(5, 6, 5, 2) };
        internal readonly Button DockBack = ActionButton("Dock back");
        internal readonly Button PlayPause = ActionButton("Play / pause");
        internal readonly Button MarkIn = ActionButton("Mark in");
        internal readonly Button MarkOut = ActionButton("Mark out");
        internal readonly TextBlock Readout = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
        internal readonly Border Video = new Border();
        private readonly VisualBrush mirror;
        private readonly string placementPath;
        private IntPtr handle;
        private PixelRect normalBounds;

        internal DetachedPreviewWindow(Visual source, string placementPath)
        {
            this.placementPath = placementPath;
            Width = 820;
            Height = 540;
            MinWidth = 390;
            MinHeight = 220;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Title = UiText.Get("Detached source preview");
            SetResourceReference(BackgroundProperty, "UiCanvas");

            var root = new DockPanel { Margin = new Thickness(8) };
            var chrome = new StackPanel();
            var actions = new WrapPanel();
            foreach (var button in new[] { PlayPause, MarkIn, MarkOut, DockBack }) actions.Children.Add(button);
            actions.Children.Add(Readout);
            System.Windows.Automation.AutomationProperties.SetName(Playhead, UiText.Get("Playhead"));
            chrome.Children.Add(Playhead);
            chrome.Children.Add(actions);
            DockPanel.SetDock(chrome, Dock.Bottom);
            root.Children.Add(chrome);
            mirror = new VisualBrush(source)
            {
                Stretch = Stretch.Uniform, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center, Viewbox = new Rect(0, 0, 1, 1)
            };
            Video.SetResourceReference(Border.BackgroundProperty, "UiVideo");
            Video.Child = new System.Windows.Shapes.Rectangle { Fill = mirror };
            root.Children.Add(Video);
            Content = root;

            SourceInitialized += (sender, args) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(handle)?.AddHook(OnWindowMessage);
                var saved = ReadPlacement();
                if (!saved.IsEmpty) Dispatcher.BeginInvoke(new Action(() => BringIntoWorkArea(saved)));
            };
            LocationChanged += (sender, args) => RecordNormalBounds();
            SizeChanged += (sender, args) => RecordNormalBounds();
            Closed += (sender, args) =>
            {
                mirror.Visual = null;
                SavePlacement();
            };
        }

        internal void UpdateViewport(double width, double height, double videoWidth, double videoHeight)
        {
            if (width <= 0 || height <= 0 || videoWidth <= 0 || videoHeight <= 0) return;
            double aspect = videoWidth / videoHeight;
            double w = Math.Min(1, height * aspect / width);
            double h = Math.Min(1, width / aspect / height);
            var view = new Rect((1 - w) / 2, (1 - h) / 2, w, h);
            if (mirror.Viewbox != view) mirror.Viewbox = view;
        }

        private static Button ActionButton(string caption)
        {
            return new Button { Content = UiText.Get(caption), Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 3, 5, 1) };
        }

        private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message == 0x007e || message == 0x02e0) // WM_DISPLAYCHANGE / WM_DPICHANGED
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (IsVisible && WindowState == WindowState.Normal && GetWindowRect(handle, out var current))
                        BringIntoWorkArea(current.Bounds);
                }));
            return IntPtr.Zero;
        }

        private void BringIntoWorkArea(PixelRect desired)
        {
            var area = Screen.FromRectangle(desired).WorkingArea;
            int width = Math.Max(1, Math.Min(area.Width, desired.Width));
            int height = Math.Max(1, Math.Min(area.Height, desired.Height));
            int left = Math.Max(area.Left, Math.Min(area.Right - width, desired.Left));
            int top = Math.Max(area.Top, Math.Min(area.Bottom - height, desired.Top));
            if (desired != new PixelRect(left, top, width, height) || normalBounds != desired)
                SetWindowPos(handle, IntPtr.Zero, left, top, width, height, 0x0014); // NOZORDER | NOACTIVATE
            RecordNormalBounds();
        }

        private void RecordNormalBounds()
        {
            if (handle != IntPtr.Zero && WindowState == WindowState.Normal && GetWindowRect(handle, out var rect) &&
                rect.Bounds.Width > 0 && rect.Bounds.Height > 0) normalBounds = rect.Bounds;
        }

        private PixelRect ReadPlacement()
        {
            try
            {
                var fields = File.ReadAllText(placementPath).Trim().Split(',');
                if (fields.Length != 4) return PixelRect.Empty;
                int[] values = Array.ConvertAll(fields, s => int.Parse(s, CultureInfo.InvariantCulture));
                if (Math.Abs((long)values[0]) > 200000 || Math.Abs((long)values[1]) > 200000 ||
                    values[2] < 100 || values[3] < 100 || values[2] > 20000 || values[3] > 20000)
                    return PixelRect.Empty;
                return new PixelRect(values[0], values[1], values[2], values[3]);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is FormatException || ex is OverflowException) { return PixelRect.Empty; }
        }

        private void SavePlacement()
        {
            if (normalBounds.IsEmpty) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(placementPath));
                var r = normalBounds;
                File.WriteAllText(placementPath, string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}",
                    r.X, r.Y, r.Width, r.Height));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { Console.WriteLine("Could not save preview placement: " + ex.Message); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
            internal PixelRect Bounds => PixelRect.FromLTRB(Left, Top, Right, Bottom);
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    }
}
