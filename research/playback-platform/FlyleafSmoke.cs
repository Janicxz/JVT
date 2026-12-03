using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    public partial class MainWindow
    {
        internal void AttachFlyleafSmoke(string output)
        {
            Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ContentRendered += async (sender, args) =>
            {
                if (flyleafSmokeStarted) return;
                flyleafSmokeStarted = true;
                string result = Path.Combine(output, "flyleaf-smoke.txt");
                try
                {
                    Directory.CreateDirectory(output);
                    var primary = sourcePlayback as FlyleafEditorPlayback;
                    if (primary == null || !Environment.Is64BitProcess || !Environment.Version.ToString().StartsWith("10."))
                        throw new Exception("The actual editor was not running Flyleaf on x64 .NET 10.");
                    await Until(() => mediaReadyToPlay && primary.IsOpen && primary.IsPlaying && primary.HasVideo &&
                        primary.VideoWidth == 320, "The editor did not autoplay the real fixture.");
                    buttonPauseToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => primary.IsPaused, "The JVT pause button did not pause Flyleaf.");
                    var at = TimeSpan.FromSeconds(1.5);
                    if (!await primary.SeekReadyAsync(at, () => !closing))
                        throw new Exception("Flyleaf failed to acknowledge an accurate paused seek.");
                    await ExpectPixel(primary, 20, 20, 225, "paused seek to frame 6");
                    if (Math.Abs((primary.ActualPosition - at).TotalSeconds) > .13)
                        throw new Exception("Seek decoded the correct color but reported an inconsistent playhead.");
                    var nativeView = (FlyleafLib.Controls.WPF.FlyleafHost)primary.View;
                    await Until(() => nativeView.Surface != null && PresentationSource.FromVisual(nativeView.Surface) != null,
                        "The native Flyleaf surface did not join the editor.");
                    var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(nativeView.Surface),
                        Environment.TickCount, Key.I) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    nativeView.Surface.RaiseEvent(key);
                    if (!key.Handled || Math.Abs((currentClip.Start - at).TotalSeconds) > .13)
                        throw new Exception("The native surface did not route the JVT Mark In shortcut.");
                    if (!await primary.StepAsync(false)) throw new Exception("The backward decoded step did not move.");
                    await ExpectPixel(primary, 20, 225, 20, "backward step to frame 5");
                    if (!await primary.StepAsync(true)) throw new Exception("The forward decoded step did not move.");
                    var snapshot = await ExpectPixel(primary, 20, 20, 225, "forward step to frame 6");
                    SaveImage(Path.Combine(output, "flyleaf-decoded-frame.png"), snapshot);
                    TryCaptureVisibleWindow(Path.Combine(output, "flyleaf-editor.png"));

                    var clip = currentClip.CopyForEditingOrExport();
                    clip.Start = TimeSpan.FromSeconds(0.25);
                    clip.End = TimeSpan.FromSeconds(2);
                    var sequence = new SequencePreviewWindow(new ObservableCollection<VideoClip> { clip }) { Owner = this };
                    sequence.Show();
                    try
                    {
                        var moved = sequence.SeekStoryboard(new StoryboardPosition(clip, TimeSpan.FromSeconds(1.25)));
                        if (await Task.WhenAny(moved, Task.Delay(15000)) != moved)
                            throw new Exception("Sequence preview could not finish opening and seeking.");
                        await moved;
                        if (!(sequence.FindName("sequencePlayer") is FlyleafLib.Controls.WPF.FlyleafHost stage) || !stage.Player.CanPlay)
                            throw new Exception("Sequence preview did not open a second Flyleaf renderer.");
                    }
                    finally { sequence.Close(); }

                    var preset = new ExportPreset { Name = "Flyleaf smoke", Width = 320, Height = 240,
                        Fps = 4, Bitrate = 320, Codec = "H.264" };
                    var rendered = new RenderedPreviewWindow((start, length, cut) =>
                        new RenderedPreview(new[] { clip }, preset, null, false, null, start, length, cut),
                        cut => clip.OutputName) { Owner = this };
                    rendered.Show();
                    try
                    {
                        ((TextBox)rendered.FindName("renderedPreviewLength")).Text = "1";
                        ((Button)rendered.FindName("renderedPreviewRender")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var surface = rendered.FindName("renderedPreviewPlayer") as FlyleafLib.Controls.WPF.FlyleafHost;
                        var status = (TextBlock)rendered.FindName("renderedPreviewStatus");
                        await Until(() => surface?.Player?.CanPlay == true && status.Text.StartsWith("Ready"),
                            "The rendered preview didn't play its FFmpeg segment with Flyleaf: " + status.Text);
                    }
                    finally { rendered.Close(); }

                    string alternate = Path.Combine(Path.GetDirectoryName(InitialRecording), "reopen.mp4");
                    File.Copy(InitialRecording, alternate, true);
                    if (!await primary.CloseAsync() || primary.IsOpen) throw new Exception("The source decoder did not close.");
                    OpenVideo(alternate, pauseOnLoad: true);
                    await Until(() => mediaReadyToPlay && primary.IsOpen && primary.IsPaused &&
                        string.Equals(primary.MediaPath, alternate, StringComparison.OrdinalIgnoreCase),
                        "The editor did not reopen a different source paused.");
                    ToggleDetachedPreview();
                    if (!primary.IsNativeDetached || !primary.IsOpen) throw new Exception("Native detach did not keep the source open.");
                    DockSourcePreview();
                    if (primary.IsNativeDetached || !primary.IsOpen) throw new Exception("Native redock did not keep the source open.");
                    await primary.ReleaseAsync();
                    File.WriteAllText(result, "PASS: .NET 10 x64, actual JVT source, native-window Mark In, decoded seek/back/forward pixels, sequence and rendered hosts, native detach and redock, close and reopen. Software decode; audio output and physical GPU/display behavior not tested.");
                    Application.Current.Shutdown(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    File.WriteAllText(result, ex.ToString());
                    Application.Current.Shutdown(5);
                }
            };
        }

        private bool flyleafSmokeStarted;

        private static async Task Until(Func<bool> done, string failure)
        {
            var limit = DateTime.UtcNow.AddSeconds(12);
            while (!done())
            {
                if (DateTime.UtcNow >= limit) throw new Exception(failure);
                await Task.Delay(50);
            }
        }

        private static async Task<BitmapSource> ExpectPixel(FlyleafEditorPlayback player, int r, int g, int b, string operation)
        {
            BitmapSource last = null;
            byte[] pixel = new byte[4];
            try
            {
                await Until(() =>
                {
                    last = player.Snapshot();
                    if (last == null || last.PixelWidth < 16 || last.PixelHeight < 16) return false;
                    var image = new FormatConvertedBitmap(last, PixelFormats.Bgra32, null, 0);
                    image.CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight / 2, 1, 1), pixel, 4, 0);
                    return Math.Abs(pixel[2] - r) <= 55 && Math.Abs(pixel[1] - g) <= 55 && Math.Abs(pixel[0] - b) <= 55;
                }, "Wrong decoded pixel after " + operation + ".");
            }
            catch (Exception ex)
            {
                throw new Exception(ex.Message + " RGB=" + pixel[2] + "," + pixel[1] + "," + pixel[0] +
                    " at " + player.ActualPosition + ".", ex);
            }
            return last;
        }

        private static void SaveImage(string path, BitmapSource snapshot)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(snapshot));
            using (var stream = File.Create(path)) png.Save(stream);
        }

        private void TryCaptureVisibleWindow(string output)
        {
            try
            {
                Activate();
                var origin = PointToScreen(new Point(0, 0));
                var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
                int width = (int)(ActualWidth * transform.M11), height = (int)(ActualHeight * transform.M22);
                if (width < 400 || height < 300) return;
                using (var image = new System.Drawing.Bitmap(width, height))
                {
                    using (var g = System.Drawing.Graphics.FromImage(image))
                        g.CopyFromScreen((int)origin.X, (int)origin.Y, 0, 0, image.Size);
                    image.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) { Console.WriteLine("Screenshot unavailable: " + ex.Message); }
        }
    }
}
