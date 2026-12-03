using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class FrameCaptureWindow : Window
    {
        private readonly VideoClip clip;
        private readonly TimeSpan at;
        private readonly Func<ExportPreset> getPreset;
        private readonly Image preview = new Image { Margin = new Thickness(0, 8, 0, 8) };
        private readonly ComboBox modes = new ComboBox { MinWidth = 160 };
        private readonly TextBlock details = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
        private readonly Button copy = new Button { IsEnabled = false, Margin = new Thickness(0, 0, 6, 0) };
        private readonly Button save = new Button { IsEnabled = false };
        private CancellationTokenSource request;
        private FrameCapture result;
        private string savedPath;
        private bool closed;

        internal FrameCaptureWindow(VideoClip clip, TimeSpan at, Func<ExportPreset> getPreset)
        {
            this.clip = clip;
            this.at = at;
            this.getPreset = getPreset;
            Title = UiText.Get("Capture video frame");
            Width = 680; Height = 470; MinWidth = 400; MinHeight = 250;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            var root = new DockPanel { Margin = new Thickness(14) };
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock { Text = UiText.Get("Frame mode"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            modes.Items.Add(UiText.Get("Source frame"));
            modes.Items.Add(UiText.Get("Rendered clip frame"));
            modes.SelectedIndex = 0;
            header.Children.Add(modes);
            DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
            var footer = new StackPanel();
            footer.Children.Add(details);
            var actions = new WrapPanel();
            copy.Content = UiText.Get("Copy image"); save.Content = UiText.Get("Save PNG…");
            actions.Children.Add(copy); actions.Children.Add(save);
            var openFolder = new Button { Content = UiText.Get("Open output folder"), IsEnabled = false, Margin = new Thickness(6, 0, 0, 0) };
            actions.Children.Add(openFolder);
            openFolder.Click += (s, e) =>
            {
                if (savedPath == null) return;
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(savedPath) + "\""); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                { details.Text = UiText.Get("Could not open output folder: ") + ex.Message; }
            };
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
            var surface = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 10, 0, 0), Child = preview };
            surface.SetResourceReference(Border.BackgroundProperty, "UiVideo");
            root.Children.Add(surface);
            Content = root;

            var names = new NameScope();
            NameScope.SetNameScope(this, names);
            RegisterName("frameMode", modes);
            RegisterName("frameImage", preview);
            RegisterName("frameDetails", details);
            RegisterName("copyFrameButton", copy);
            RegisterName("saveFrameButton", save);
            Loaded += async (s, e) => await Capture();
            modes.SelectionChanged += async (s, e) => { if (IsLoaded) await Capture(); };
            Closed += (s, e) => { closed = true; request?.Cancel(); };
            copy.Click += (s, e) =>
            {
                if (result == null) return;
                try
                {
                    CopyBitmapToClipboard();
                    details.Text = Describe() + " · " + UiText.Get("Image copied.");
                }
                catch (ExternalException) { details.Text = UiText.Get("Clipboard is busy. Try again."); }
            };
            save.Click += (s, e) =>
            {
                if (result == null) return;
                var picker = new Microsoft.Win32.SaveFileDialog { Filter = UiText.Get("PNG images") + "|*.png",
                    FileName = SuggestedName(), OverwritePrompt = false, AddExtension = true };
                if (picker.ShowDialog(this) != true) return;
                try
                {
                    savedPath = result.SaveWithoutOverwrite(picker.FileName);
                    details.Text = UiText.Get("Saved PNG: ") + savedPath;
                    openFolder.IsEnabled = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                { details.Text = UiText.Get("Could not save PNG: ") + ex.Message; }
            };
        }

        // A native DIB avoids WPF's delayed Bitmap/OLE serialization on some Windows hosts.
        // Also supply the original PNG through its registered clipboard format.
        private void CopyBitmapToClipboard()
        {
            var pixels = new System.Windows.Media.Imaging.FormatConvertedBitmap(result.Image,
                System.Windows.Media.PixelFormats.Bgr24, null, 0);
            int stride = checked((pixels.PixelWidth * 3 + 3) & ~3);
            int size = checked(stride * pixels.PixelHeight);
            var dib = new byte[checked(40 + size)];
            using (var buffer = new MemoryStream(dib, true))
            using (var header = new BinaryWriter(buffer))
            {
                header.Write(40); header.Write(pixels.PixelWidth); header.Write(-pixels.PixelHeight);
                header.Write((short)1); header.Write((short)24); header.Write(0); header.Write(size);
                header.Write(0); header.Write(0); header.Write(0); header.Write(0);
            }
            pixels.CopyPixels(Int32Rect.Empty, dib, stride, 40);
            uint pngFormat = RegisterClipboardFormat("PNG");
            IntPtr bitmap = IntPtr.Zero, png = IntPtr.Zero;
            try
            {
                bitmap = ClipboardBytes(dib);
                if (pngFormat != 0) png = ClipboardBytes(result.Png);
                if (!OpenClipboard(new System.Windows.Interop.WindowInteropHelper(this).Handle))
                    throw new ExternalException("Could not open clipboard.");
                try
                {
                    if (!EmptyClipboard() || SetClipboardData(8, bitmap) == IntPtr.Zero)
                        throw new ExternalException("Could not publish bitmap.");
                    bitmap = IntPtr.Zero; // Windows owns the memory after a successful call.
                    if (png != IntPtr.Zero && SetClipboardData(pngFormat, png) != IntPtr.Zero) png = IntPtr.Zero;
                }
                finally { CloseClipboard(); }
            }
            finally
            {
                if (bitmap != IntPtr.Zero) GlobalFree(bitmap);
                if (png != IntPtr.Zero) GlobalFree(png);
            }
        }

        private static IntPtr ClipboardBytes(byte[] bytes)
        {
            var block = GlobalAlloc(2, (UIntPtr)bytes.Length);
            if (block == IntPtr.Zero) throw new ExternalException("Could not allocate clipboard data.");
            var pointer = GlobalLock(block);
            if (pointer == IntPtr.Zero) { GlobalFree(block); throw new ExternalException("Could not lock clipboard data."); }
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
            finally { GlobalUnlock(block); }
            return block;
        }

        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);

        private string SuggestedName()
        {
            return Path.GetFileNameWithoutExtension(clip.filePath) + "-" +
                ((long)at.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "ms.png";
        }

        private string Describe()
        {
            return at.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture) + " · " + result.Image.PixelWidth + " × " +
                result.Image.PixelHeight + " · " + SuggestedName();
        }

        private async Task Capture()
        {
            request?.Cancel();
            var own = new CancellationTokenSource();
            request = own;
            result = null; preview.Source = null; copy.IsEnabled = save.IsEnabled = false;
            details.Text = UiText.Get("Decoding frame…");
            try
            {
                ExportPreset preset = modes.SelectedIndex == 1 ? getPreset() : null;
                var frame = await Task.Run(() => FrameCapture.Read(clip, at, preset, own.Token), own.Token);
                if (closed || request != own) return;
                result = frame; preview.Source = frame.Image;
                copy.IsEnabled = save.IsEnabled = true;
                details.Text = Describe();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException ||
                ex is ArgumentException || ex is NotSupportedException || ex is FormatException || ex is System.ComponentModel.Win32Exception)
            {
                if (!closed && request == own) details.Text = UiText.Get("Could not capture frame: ") + ex.Message;
            }
            finally
            {
                if (request == own) request = null;
                own.Dispose();
            }
        }
    }

    public partial class MainWindow
    {
        private void OpenFrameCapture()
        {
            if (!mediaReadyToPlay || !ffmePlayer.IsOpen || currentClip == null)
            {
                recordingStatus.Text = UiText.Get("Open a recording before capturing a frame.");
                return;
            }
            if (!ffmePlayer.IsPaused || ffmePlayer.IsSeeking)
            {
                recordingStatus.Text = UiText.Get("Pause the recording and wait for seeking to finish before capturing.");
                return;
            }
            var source = currentClip.CopyForEditingOrExport();
            var at = ffmePlayer.ActualPosition ?? ffmePlayer.Position;
            var dialog = new FrameCaptureWindow(source, at, () =>
            {
                var preset = managerWindow == null ? sessionPreset : managerWindow.SessionPreset();
                if (preset != null) return preset;
                string warning;
                var presets = ExportPresets.Load(ExportPresets.DefaultPath, out warning);
                return presets.Items.Find(item => item.Name == presets.Active);
            }) { Owner = this };
            dialog.ShowDialog();
        }
    }
}
