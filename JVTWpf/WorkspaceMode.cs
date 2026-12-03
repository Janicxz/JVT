using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JVTWpf
{
    internal enum WorkspaceMode { Simple, Advanced }

    internal static class WorkspaceModePreference
    {
        private const string Header = "JVT-workspace-mode-1";

        internal static WorkspaceMode? Load(string path)
        {
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length != 2 || lines[0] != Header) return null;
                if (lines[1] == "simple") return WorkspaceMode.Simple;
                if (lines[1] == "advanced") return WorkspaceMode.Advanced;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return null;
        }

        internal static void Save(string path, WorkspaceMode mode)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, new[] { Header, mode == WorkspaceMode.Advanced ? "advanced" : "simple" });
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    internal sealed class WorkspaceModePicker : Window
    {
        private readonly RadioButton simple;
        private readonly RadioButton advanced;
        private readonly TextBlock status;
        internal WorkspaceMode? ConfirmedMode { get; private set; }

        internal WorkspaceModePicker(string path)
        {
            Title = UiText.Get("Welcome to JVT");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SizeToContent = SizeToContent.Height;
            Width = Math.Min(760, SystemParameters.WorkArea.Width);
            MaxHeight = SystemParameters.WorkArea.Height;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            var root = new StackPanel { Margin = new Thickness(24) };
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(Label("How would you like to use JVT?", 23, true));
            root.Children.Add(Label("Choose a workspace that fits your workflow. You can switch anytime.", 14));
            var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 15, 0, 10) };
            simple = BuildChoice("Simple mode (recommended)", "Drop a recording, trim, combine clips and export.",
                new[] { "Video preview", "Mark in", "Mark out", "Quick export" });
            advanced = BuildChoice("Advanced mode", "Organize media, arrange clips, use effects, mix audio and manage detailed exports.",
                new[] { "Editor", "Media", "Exports", "Settings" });
            simple.Name = "welcomeSimpleMode";
            advanced.Name = "welcomeAdvancedMode";
            simple.IsChecked = true;
            choices.Children.Add(simple);
            choices.Children.Add(advanced);
            root.Children.Add(choices);
            root.Children.Add(Label("Your choice is saved. Switch modes anytime using the toggle in the header.", 13));
            status = Label("", 13);
            status.Visibility = Visibility.Collapsed;
            root.Children.Add(status);
            var accept = new Button { Name = "confirmWorkspaceMode", Content = UiText.Get("Get started"), IsDefault = true,
                Padding = new Thickness(16, 5, 16, 5), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            accept.Click += (sender, args) =>
            {
                var mode = advanced.IsChecked == true ? WorkspaceMode.Advanced : WorkspaceMode.Simple;
                try { WorkspaceModePreference.Save(path, mode); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    status.Text = UiText.Get("Couldn't save the workspace mode: ") + ex.Message;
                    status.Visibility = Visibility.Visible;
                    return;
                }
                ConfirmedMode = mode;
                DialogResult = true;
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(accept, "confirmWorkspaceMode");
            NameScope.SetNameScope(this, new NameScope());
            RegisterName(accept.Name, accept);
            RegisterName(simple.Name, simple);
            RegisterName(advanced.Name, advanced);
            root.Children.Add(accept);
            Loaded += (sender, args) => simple.Focus();
            PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == System.Windows.Input.Key.Escape) { args.Handled = true; Close(); }
            };
        }

        private static TextBlock Label(string text, double size, bool bold = false)
        {
            return new TextBlock { Text = UiText.Get(text), FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, 5) };
        }

        private static RadioButton BuildChoice(string title, string description, string[] previewLabels)
        {
            var content = new StackPanel { Margin = new Thickness(9) };
            var diagram = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(9), MinHeight = 75,
                Margin = new Thickness(0, 0, 0, 9) };
            diagram.SetResourceReference(Border.BackgroundProperty, "UiSubtle");
            var chips = new WrapPanel();
            foreach (var tag in previewLabels)
                chips.Children.Add(new Border { Padding = new Thickness(5, 4, 5, 4), Margin = new Thickness(0, 0, 4, 4), Child = Label(tag, 11) });
            diagram.Child = chips;
            content.Children.Add(diagram);
            content.Children.Add(Label(title, 17, true));
            content.Children.Add(Label(description, 13));
            var radio = new RadioButton { GroupName = "WelcomeMode", Content = content, Margin = new Thickness(0, 0, 6, 0),
                VerticalContentAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(radio, UiText.Get(title));
            return radio;
        }
    }
}
