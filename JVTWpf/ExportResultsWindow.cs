using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class ExportResultsWindow : Window
    {
        internal readonly ListBox Outputs;
        internal readonly Button CopyPath;
        private readonly TextBox path;
        private readonly TextBlock status;

        public ExportResultsWindow(IList<ExportResult> results)
        {
            Title = UiText.Get("Export results");
            Width = 620;
            Height = 355;
            MinWidth = 390;
            MinHeight = 270;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var body = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
            Content = body;
            var heading = new TextBlock { Text = UiText.Get("Completed exports"), FontSize = 19, Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(heading, Dock.Top);
            body.Children.Add(heading);
            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);

            path = new TextBox { IsReadOnly = true, Margin = new Thickness(0, 10, 0, 8),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            footer.Children.Add(path);
            var buttons = new WrapPanel();
            footer.Children.Add(buttons);
            CopyPath = AddButton(buttons, UiText.Get("Copy output path"));
            var open = AddButton(buttons, UiText.Get("Open output folder"));
            var close = AddButton(buttons, UiText.Get("Close"));
            close.IsCancel = true;
            close.Click += (sender, args) => Close();
            status = new TextBlock { Margin = new Thickness(0, 7, 0, 0), TextWrapping = TextWrapping.Wrap, MinHeight = 24 };
            footer.Children.Add(status);

            Outputs = new ListBox { ItemsSource = results, DisplayMemberPath = "Summary" };
            body.Children.Add(Outputs);
            Outputs.SelectionChanged += (sender, args) =>
            {
                var selected = Outputs.SelectedItem as ExportResult;
                path.Text = selected == null ? "" : selected.Path;
                CopyPath.IsEnabled = open.IsEnabled = selected != null;
                status.Text = "";
            };
            CopyPath.Click += (sender, args) =>
            {
                var selected = Outputs.SelectedItem as ExportResult;
                if (selected == null) return;
                try { Clipboard.SetDataObject(selected.Path, true); status.Text = UiText.Get("Path copied."); }
                catch (ExternalException) { status.Text = UiText.Get("Clipboard is busy. Try again or copy from the path field."); }
            };
            open.Click += (sender, args) =>
            {
                var selected = Outputs.SelectedItem as ExportResult;
                if (selected == null) return;
                try { Process.Start(new ProcessStartInfo { FileName = Path.GetDirectoryName(selected.Path), UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception ex) { status.Text = UiText.Get(ex.Message); }
            };
            Outputs.SelectedIndex = 0;
        }

        private static Button AddButton(Panel panel, string caption)
        {
            var button = new Button { Content = caption, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
            panel.Children.Add(button);
            return button;
        }
    }
}
