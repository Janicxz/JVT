using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JVTWpf
{
    internal static class AppPaths
    {
        internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        private static bool IsPortable => File.Exists(Path.Combine(Root, "JVT.portable"));
        internal static string Output
        {
            get
            {
                if (IsPortable) return Path.Combine(Root, "videos");
                string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                return string.IsNullOrEmpty(videos) ? Path.Combine(Settings, "videos") : Path.Combine(videos, "JVT");
            }
        }
        internal static string Settings
        {
            get
            {
                return IsPortable ? Path.Combine(Root, "settings")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JVT");
            }
        }

        internal static string StartupRecording(string[] args)
        {
            if (args.Length == 0) return null;
            string file;
            if (args.Length == 2 && args[0] == "--open") file = args[1];
            else if (args.Length == 1 && !args[0].StartsWith("-", StringComparison.Ordinal)) file = args[0];
            else throw new ArgumentException("Use JVTWpf.exe --open \"C:\\path to\\recording.mp4\".");
            file = Path.GetFullPath(file);
            if (!File.Exists(file) || !RecentRecordings.Supported(file))
                throw new FileNotFoundException("Choose an existing supported recording: " + file);
            return file;
        }
    }

    internal static class ExplorerIntegration
    {
        private const string OpenWith = @"Applications\JVTWpf.exe";
        private const string VideoCommand = @"SystemFileAssociations\video\shell\JVT.Open";
        private const string OwnerValue = "JVT.PortableOwner";
        private static readonly string[] Types = { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".m4v", ".ts" };

        internal static string Command(string executable) { return "\"" + executable + "\" --open \"%1\""; }

        internal static string RegisteredCopy(RegistryKey classes)
        {
            using (var app = classes.OpenSubKey(OpenWith))
                return app?.GetValue(OwnerValue) as string;
        }

        internal static void Install(RegistryKey classes, string executable)
        {
            // Validate both registrations before changing either one.
            foreach (var path in new[] { OpenWith, VideoCommand })
                using (var existing = classes.OpenSubKey(path))
                    if (existing != null && !(existing.GetValue(OwnerValue) is string))
                        throw new InvalidOperationException("An existing non-JVT registration uses this name; it was not changed.");
            using (var app = classes.CreateSubKey(OpenWith))
            {
                app.SetValue(OwnerValue, executable);
                app.SetValue("FriendlyAppName", "JVT");
                using (var types = app.CreateSubKey("SupportedTypes"))
                    foreach (string extension in Types) types.SetValue(extension, "");
                using (var command = app.CreateSubKey(@"shell\open\command"))
                    command.SetValue("", Command(executable));
            }
            using (var verb = classes.CreateSubKey(VideoCommand))
            {
                verb.SetValue(OwnerValue, executable);
                verb.SetValue("", "Open with JVT");
                verb.SetValue("MultiSelectModel", "Single");
                using (var command = verb.CreateSubKey("command")) command.SetValue("", Command(executable));
            }
        }

        internal static void Remove(RegistryKey classes, string executable)
        {
            foreach (var path in new[] { OpenWith, VideoCommand })
            {
                bool owned;
                using (var key = classes.OpenSubKey(path))
                    owned = string.Equals(key?.GetValue(OwnerValue) as string, executable, StringComparison.OrdinalIgnoreCase);
                if (owned) classes.DeleteSubKeyTree(path, false);
            }
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

        internal static void RefreshExplorer() { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }
    }

    internal sealed class ExplorerSetupWindow : Window
    {
        private readonly TextBlock status;
        private readonly string executable;

        internal ExplorerSetupWindow()
        {
            executable = Path.Combine(AppPaths.Root, "JVTWpf.exe");
            Title = UiText.Get("Windows Explorer integration");
            Width = 560; Height = 260;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var panel = new StackPanel { Margin = new Thickness(20) };
            Content = panel;
            panel.Children.Add(new TextBlock { Text = UiText.Get("Windows Explorer integration"), FontSize = 20,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            panel.Children.Add(new TextBlock { Text = UiText.Get("Add Open with JVT for your Windows account. No administrator access needed. JVT will not take over your default player."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            status = new TextBlock { Name = "explorerState", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            panel.Children.Add(status);
            var buttons = new WrapPanel();
            panel.Children.Add(buttons);
            var install = AddButton(buttons, UiText.Get("Add / update"));
            var remove = AddButton(buttons, UiText.Get("Remove"));
            AddButton(buttons, UiText.Get("Close")).IsCancel = true;
            install.Click += (s, e) => Change(true);
            remove.Click += (s, e) => Change(false);
            Refresh();
        }

        private void Refresh()
        {
            try
            {
                using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes"))
                {
                    var path = classes == null ? null : ExplorerIntegration.RegisteredCopy(classes);
                    status.Text = path == null ? UiText.Get("Not registered. On Windows 11, the verb may appear under Show more options.")
                        : string.Equals(path, executable, StringComparison.OrdinalIgnoreCase)
                        ? UiText.Get("This copy is registered. Remove the entry before deleting the portable folder.")
                        : UiText.Get("Another JVT copy is registered. Add / update will point Explorer to this copy.");
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            { status.Text = UiText.Get(ex.Message); }
        }

        private void Change(bool enable)
        {
            try
            {
                using (var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
                {
                    if (enable) ExplorerIntegration.Install(classes, executable);
                    else ExplorerIntegration.Remove(classes, executable);
                }
                ExplorerIntegration.RefreshExplorer();
                Refresh();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is System.Security.SecurityException)
            { status.Text = UiText.Get(ex.Message); }
        }

        private static Button AddButton(Panel panel, string text)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 7, 0) };
            panel.Children.Add(button);
            return button;
        }
    }
}
