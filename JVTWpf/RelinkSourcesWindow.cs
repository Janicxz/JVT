using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class RelinkSourcesWindow : Window
    {
        private readonly ListBox list;
        private readonly TextBlock status;
        internal readonly Dictionary<string, string> Replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal RelinkSourcesWindow(IEnumerable<string> sources)
        {
            Title = UiText.Get("Relink missing recordings");
            Width = 690;
            Height = 345;
            MinWidth = 475;
            MinHeight = 250;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var panel = new DockPanel { Margin = new Thickness(18) };
            Content = panel;
            var heading = new TextBlock { Text = UiText.Get("Missing recordings"), FontSize = 23, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(heading, Dock.Top);
            panel.Children.Add(heading);
            var hint = new TextBlock { Text = UiText.Get("Choose a moved recording and point JVT to its new location. Clip cuts and ordering stay the same."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
            DockPanel.SetDock(hint, Dock.Top);
            panel.Children.Add(hint);
            var bottom = new StackPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(bottom);
            status = new TextBlock { Margin = new Thickness(0, 8, 0, 6), TextWrapping = TextWrapping.Wrap };
            bottom.Children.Add(status);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            bottom.Children.Add(buttons);
            var fix = new Button { Content = UiText.Get("Relink selected…"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
            fix.Click += RelinkSelected;
            buttons.Children.Add(fix);
            var close = new Button { Content = UiText.Get("Done"), Padding = new Thickness(10, 4, 10, 4), IsCancel = true };
            buttons.Children.Add(close);
            list = new ListBox();
            foreach (string source in sources) list.Items.Add(source);
            list.SelectedIndex = 0;
            panel.Children.Add(list);
            list.SelectionChanged += (sender, args) => fix.IsEnabled = list.SelectedIndex >= 0;
            fix.IsEnabled = list.SelectedIndex >= 0;
        }

        private void RelinkSelected(object sender, RoutedEventArgs e)
        {
            string oldPath = list.SelectedItem as string;
            if (oldPath == null) return;
            var pick = new Microsoft.Win32.OpenFileDialog { Title = UiText.Format("Find {0}", System.IO.Path.GetFileName(oldPath)),
                CheckFileExists = true, Filter = UiText.Get("Video files") + "|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.ts|" + UiText.Get("All files") + "|*.*" };
            if (pick.ShowDialog(this) != true) return;
            try
            {
                EditingSession.ValidateRelink(pick.FileName);
                Replacements[oldPath] = pick.FileName;
                list.Items.Remove(oldPath);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                status.Text = UiText.Format("Relinked {0}.", System.IO.Path.GetFileName(oldPath));
            }
            catch (System.IO.InvalidDataException ex) { status.Text = UiText.Get(ex.Message); }
        }
    }
}
