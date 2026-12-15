using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace JVTWpf
{
    internal enum ExportClipboardOutcome { NotRequested, Copied, Failed }
    internal enum ExportShellOutcome { Accepted, Suppressed, Unavailable }

    // Only explicit user actions submit to this service. Watch-folder work and
    // individual encoder attempts never enter it.
    internal sealed class ExportCompletionNotifications : IDisposable
    {
        internal const string PreferenceLabel = "Show export completion notifications";
        internal const string CornerLabel = "Use Windows notification corner";
        private readonly string preferencePath;
        private readonly string cornerPath;
        private readonly Grid host;
        private readonly Func<bool> isForeground;
        private readonly Func<string, string, ExportShellOutcome> systemNotification;
        private readonly Func<DateTime> utcNow;
        private readonly Border toast;
        private readonly TextBlock heading = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock detail = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Button copy = new Button { Content = UiText.Get("Copy video file") };
        private readonly DispatcherTimer collect;
        private readonly DispatcherTimer dismiss;
        private readonly List<Completion> waiting = new List<Completion>();
        private List<Completion> shown = new List<Completion>();
        private DateTime lastSystemUtc = DateTime.MinValue;
        private bool disposed;

        private sealed class Completion
        {
            internal ExportResult[] Outputs;
            internal ExportClipboardOutcome Clipboard;
        }

        internal ExportCompletionNotifications(Grid host, Dispatcher dispatcher, string preferencePath,
            Func<bool> isForeground, Func<string, string, ExportShellOutcome> systemNotification, Func<DateTime> utcNow = null)
        {
            this.host = host;
            this.preferencePath = preferencePath;
            this.isForeground = isForeground;
            this.systemNotification = systemNotification;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            cornerPath = Path.ChangeExtension(preferencePath, ".corner.txt");
            PreferWindows = ReadPreference(cornerPath);
            Enabled = ReadPreference(preferencePath);
            toast = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                MaxWidth = 415, Margin = new Thickness(12, 12, 16, 0), Padding = new Thickness(12, 9, 8, 9),
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed
            };
            toast.SetResourceReference(Border.BackgroundProperty, "UiSurface");
            toast.SetResourceReference(Border.BorderBrushProperty, "UiAccent");
            Panel.SetZIndex(toast, 1000);
            Grid.SetRow(toast, host.RowDefinitions.Count > 1 ? 1 : 0);
            Grid.SetRowSpan(toast, Math.Max(1, host.RowDefinitions.Count - 1));
            var body = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(actions, Dock.Right);
            body.Children.Add(actions);
            var close = new Button { Content = "×", Margin = new Thickness(5, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            AutomationProperties.SetName(close, UiText.Get("Dismiss notification"));
            close.Click += (s, e) => Hide();
            copy.Click += (s, e) => CopyAgain();
            actions.Children.Add(copy);
            actions.Children.Add(close);
            var text = new StackPanel();
            text.Children.Add(heading);
            text.Children.Add(detail);
            AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Polite);
            body.Children.Add(text);
            toast.Child = body;
            host.Children.Add(toast);
            collect = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(650) };
            collect.Tick += (s, e) => Flush();
            dismiss = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(4500) };
            dismiss.Tick += (s, e) => Hide();
        }

        internal bool Enabled { get; private set; }
        internal bool PreferWindows { get; private set; }
        internal bool InAppVisible { get { return toast.IsVisible; } }
        internal string LastHeading { get { return heading.Text; } }
        internal string LastDetail { get { return detail.Text; } }
        internal bool RetryCopyVisible { get { return copy.Visibility == Visibility.Visible; } }

        internal static bool ReadPreference(string path)
        {
            try { return File.ReadAllText(path).Trim() != "off"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return true; }
        }

        internal void SaveEnabled(bool value)
        {
            WriteToggle(preferencePath, value);
            Enabled = value;
            if (!value) { collect.Stop(); waiting.Clear(); Hide(); }
        }

        internal void SavePreferWindows(bool value)
        {
            WriteToggle(cornerPath, value);
            PreferWindows = value;
            Hide();
        }

        private static void WriteToggle(string path, bool value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, value ? "on" : "off");
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Submit(IEnumerable<ExportResult> results, ExportClipboardOutcome clipboard,
            bool userInitiated = true)
        {
            if (disposed || !Enabled || !userInitiated || results == null) return;
            var outputs = results.Where(o => o != null && o.Bytes > 0).ToArray();
            if (outputs.Length == 0) return;
            waiting.Add(new Completion { Outputs = outputs, Clipboard = clipboard });
            if (!collect.IsEnabled)
            {
                collect.Interval = TimeSpan.FromMilliseconds(650);
                collect.Start();
            }
        }

        internal void Flush()
        {
            collect.Stop();
            if (disposed || !Enabled || waiting.Count == 0) return;
            try
            {
                bool foreground = isForeground();
                bool useShell = !foreground || PreferWindows;
                var now = utcNow();
                var remaining = lastSystemUtc.AddSeconds(5) - now;
                if (useShell && remaining > TimeSpan.Zero)
                {
                    collect.Interval = remaining;
                    collect.Start();
                    return;
                }
                var completed = waiting.ToList();
                waiting.Clear();
                if (useShell)
                {
                    string shellTitle, shellBody;
                    Describe(completed, out shellTitle, out shellBody);
                    var result = systemNotification(shellTitle, shellBody);
                    if (result != ExportShellOutcome.Unavailable || !foreground)
                    {
                        // Never bypass system silence/fullscreen by opening an in-app toast.
                        // Windows owns the placement and chooses whether to show the banner.
                        Hide();
                        lastSystemUtc = now;
                        return;
                    }
                }
                if (toast.Visibility == Visibility.Visible) shown.AddRange(completed);
                else shown = completed;
                string title, body;
                Describe(shown, out title, out body);
                heading.Text = title;
                detail.Text = body;
                copy.Visibility = shown.Any(x => x.Clipboard == ExportClipboardOutcome.Failed)
                    ? Visibility.Visible : Visibility.Collapsed;
                toast.Visibility = Visibility.Visible; // Never activate, focus, or create a window.
                UIElementAutomationPeer.CreatePeerForElement(heading)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                dismiss.Stop();
                dismiss.Start();
            }
            catch (Exception ex)
            {
                waiting.Clear();
                Trace.WriteLine("Export notification skipped: " + ex.GetType().Name);
            }
        }

        private static void Describe(IEnumerable<Completion> jobs, out string title, out string detailText)
        {
            var completed = jobs.ToArray();
            var all = completed.SelectMany(x => x.Outputs).ToArray();
            bool failed = completed.Any(x => x.Clipboard == ExportClipboardOutcome.Failed);
            bool copied = completed.All(x => x.Clipboard == ExportClipboardOutcome.Copied);
            title = UiText.Get(failed ? "Export complete · Couldn't copy to clipboard" :
                copied ? "Export complete · Copied to clipboard" : "Export complete");
            detailText = all.Length == 1
                ? UiText.Format("{0} · {1:N2} MiB", Path.GetFileName(all[0].Path), all[0].Bytes / 1048576d)
                : UiText.Format("{0} output(s) saved.", all.Length);
        }

        private void CopyAgain()
        {
            try
            {
                var files = new StringCollection();
                foreach (var item in shown.Where(x => x.Clipboard == ExportClipboardOutcome.Failed)
                    .SelectMany(x => x.Outputs).GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()))
                {
                    using (var file = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (file.Length != item.Bytes) throw new IOException();
                    }
                    files.Add(item.Path);
                }
                if (files.Count == 0) return;
                System.Windows.Clipboard.SetFileDropList(files);
                foreach (var job in shown.Where(x => x.Clipboard == ExportClipboardOutcome.Failed))
                    job.Clipboard = ExportClipboardOutcome.Copied;
                string title, body;
                Describe(shown, out title, out body);
                heading.Text = title;
                detail.Text = body;
                copy.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ExternalException)
            { detail.Text = UiText.Get("Couldn't copy the output. Try Export history."); }
        }

        internal void Hide()
        {
            dismiss.Stop();
            toast.Visibility = Visibility.Collapsed;
            shown.Clear();
        }

        public void Dispose()
        {
            disposed = true;
            collect.Stop();
            waiting.Clear();
            Hide();
            host.Children.Remove(toast);
        }
    }

    // Use the Windows shell channel instead of a custom topmost window. Allow
    // Windows to suppress/defer according to its notification settings; omit
    // sound, do not queue stale balloons, and never handle an activation callback.
    internal sealed class SilentExportShellNotification : IDisposable
    {
        private readonly Window owner;
        private NotifyIconData data;
        private bool registered;
        private IntPtr icon;

        internal SilentExportShellNotification(Window owner) { this.owner = owner; }

        internal ExportShellOutcome Show(string title, string body)
        {
            // Accepts notifications (5); the shell suppresses interruptions for
            // fullscreen, presentations, quiet time and OS-configured policies.
            int state;
            if (SHQueryUserNotificationState(out state) != 0) return ExportShellOutcome.Unavailable;
            if (state != 5) return ExportShellOutcome.Suppressed;
            var window = new WindowInteropHelper(owner).Handle;
            if (window == IntPtr.Zero) return ExportShellOutcome.Unavailable;
            if (!registered)
            {
                icon = LoadIcon(IntPtr.Zero, new IntPtr(32512)); // Shared IDI_APPLICATION; no disposal.
                data = new NotifyIconData { Size = Marshal.SizeOf(typeof(NotifyIconData)), Window = window,
                    Id = 0x4A5654, Flags = 0x2 | 0x4, Icon = icon, Tip = "JVT", Title = "", Info = "" };
                if (!ShellNotifyIcon(0, ref data)) return ExportShellOutcome.Unavailable;
                registered = true;
            }
            data.Flags = 0x10 | 0x40; // NIF_INFO | NIF_REALTIME
            data.InfoFlags = 0x1 | 0x10 | 0x80; // NIIF_INFO | NIIF_NOSOUND | NIIF_RESPECT_QUIET_TIME
            data.Timeout = 5000;
            data.Title = Limit(title, 63);
            data.Info = Limit(body, 255);
            if (ShellNotifyIcon(1, ref data)) return ExportShellOutcome.Accepted;
            ShellNotifyIcon(2, ref data);
            registered = false;
            return ExportShellOutcome.Suppressed;
        }

        private static string Limit(string text, int length) =>
            text.Length <= length ? text : text.Substring(0, char.IsHighSurrogate(text[length - 2]) ? length - 2 : length - 1) + "…";

        public void Dispose()
        {
            if (registered) ShellNotifyIcon(2, ref data);
            registered = false;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyIconData
        {
            internal int Size;
            internal IntPtr Window;
            internal uint Id, Flags, Callback;
            internal IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
            internal uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
            internal uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string Title;
            internal uint InfoFlags;
            internal Guid Item;
            internal IntPtr BalloonIcon;
        }

        [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll", EntryPoint = "LoadIconW")] private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);
    }
}
