using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JVTWpf
{
    internal sealed class ExportResultsWindow : Window
    {
        internal readonly ListBox Outputs;
        internal readonly Button CopyPath;
        internal readonly Button CopyFiles;
        private readonly TextBox path;
        private readonly TextBlock status;
        private Point dragOrigin;
        private ExportResult dragItem;
        private bool keepDragSelection;

        public ExportResultsWindow(IList<ExportResult> results)
        {
            Title = UiText.Get("Export results");
            Width = 690;
            Height = 410;
            MinWidth = 390;
            MinHeight = 340;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var body = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
            Content = body;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(new TextBlock { Text = UiText.Get("Completed exports"), FontSize = 21,
                FontWeight = FontWeights.SemiBold });
            var hint = new TextBlock { Text = UiText.Get("Copy or drag completed files to an app that accepts files."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            header.Children.Add(hint);
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);
            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);

            path = new TextBox { IsReadOnly = true, Margin = new Thickness(0, 10, 0, 8),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            footer.Children.Add(path);
            var buttons = new WrapPanel();
            footer.Children.Add(buttons);
            CopyFiles = AddButton(buttons, UiText.Get("Copy video file"));
            CopyFiles.SetResourceReference(StyleProperty, "UiPrimaryButton");
            CopyPath = AddButton(buttons, UiText.Get("Copy output path"));
            var open = AddButton(buttons, UiText.Get("Open output folder"));
            var close = AddButton(buttons, UiText.Get("Close"));
            close.IsCancel = true;
            close.Click += (sender, args) => Close();
            status = new TextBlock { Margin = new Thickness(0, 7, 0, 0), TextWrapping = TextWrapping.Wrap, MinHeight = 24 };
            status.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            footer.Children.Add(status);

            Outputs = new ListBox { ItemsSource = results, DisplayMemberPath = "Summary",
                SelectionMode = SelectionMode.Extended };
            body.Children.Add(Outputs);
            Outputs.SelectionChanged += (sender, args) =>
            {
                var selected = Outputs.SelectedItem as ExportResult;
                path.Text = selected == null ? "" : selected.Path;
                CopyPath.IsEnabled = open.IsEnabled = selected != null;
                CopyFiles.IsEnabled = Outputs.SelectedItems.Count != 0;
                status.Text = "";
            };
            CopyFiles.Click += (sender, args) => CopySelectedFiles();
            Outputs.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                var row = ItemsControl.ContainerFromElement(Outputs, args.OriginalSource as DependencyObject) as ListBoxItem;
                if (RememberDrag(row, args.GetPosition(Outputs), Keyboard.Modifiers)) args.Handled = true;
            };
            Outputs.PreviewMouseMove += (sender, args) =>
            {
                if (TryDragFiles(args.GetPosition(Outputs), args.LeftButton == MouseButtonState.Pressed,
                    (data, effects) => DragDrop.DoDragDrop(Outputs, data, effects)))
                    args.Handled = true;
            };
            Outputs.PreviewMouseLeftButtonUp += (sender, args) => FinishSelection();
            Outputs.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control || !CopyFiles.IsEnabled) return;
                CopySelectedFiles();
                args.Handled = true;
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
            Outputs.SelectedIndex = results.Count == 0 ? -1 : 0;
            CopyFiles.IsEnabled = CopyPath.IsEnabled = open.IsEnabled = Outputs.SelectedIndex >= 0;
        }

        private void CopySelectedFiles()
        {
            int count;
            var data = SelectedFileDrop(out count);
            if (data == null) return;
            try
            {
                // Persist the file list when JVT exits. The payload contains paths, not video bytes.
                Clipboard.SetDataObject(data, true);
                status.Text = count == 1 ? UiText.Get("Video file copied.")
                    : UiText.Format("{0} video files copied.", count);
            }
            catch (ExternalException)
            {
                status.Text = UiText.Get("Clipboard is busy. Try copying the video files again.");
            }
        }

        private bool RememberDrag(ListBoxItem row, Point position, ModifierKeys modifiers)
        {
            dragOrigin = position;
            dragItem = modifiers == ModifierKeys.None && row != null
                ? Outputs.ItemContainerGenerator.ItemFromContainer(row) as ExportResult : null;
            // Clicking a selected row normally collapses extended selection on mouse down.
            // Delay that collapse until mouse up, so the entire selection is available to drag.
            keepDragSelection = dragItem != null && row.IsSelected && Outputs.SelectedItems.Count > 1;
            return keepDragSelection;
        }

        private void FinishSelection()
        {
            var item = dragItem;
            dragItem = null;
            if (!keepDragSelection) return;
            keepDragSelection = false;
            if (item != null)
            {
                Outputs.SelectedItems.Clear();
                Outputs.SelectedItem = item;
            }
        }

        private bool TryDragFiles(Point position, bool pressed, Func<DataObject, DragDropEffects, DragDropEffects> transfer)
        {
            if (!pressed)
            {
                dragItem = null;
                keepDragSelection = false;
                return false;
            }
            if (dragItem == null ||
                (Math.Abs(position.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                 Math.Abs(position.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance))
                return false;

            var item = dragItem;
            dragItem = null;
            keepDragSelection = false;
            if (!Outputs.SelectedItems.Contains(item)) return false;

            int count;
            var data = SelectedFileDrop(out count);
            if (data == null) return true;
            try { transfer(data, DragDropEffects.Copy); }
            catch (ExternalException)
            { status.Text = UiText.Get("Couldn’t drag the video files. Try copying them instead."); }
            return true;
        }

        private DataObject SelectedFileDrop(out int count)
        {
            var data = BuildFileDrop(Outputs.SelectedItems.Cast<ExportResult>(), out count, out string error);
            if (error != null) status.Text = error;
            return data;
        }

        internal static DataObject BuildFileDrop(IEnumerable<ExportResult> results, out int count, out string error)
        {
            count = 0;
            error = null;
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var result in results)
            {
                if (!File.Exists(result.Path))
                {
                    error = UiText.Format("Output no longer exists: {0}", Path.GetFileName(result.Path));
                    return null;
                }
                try
                {
                    // Results enter this list only after publication. Refuse an actively
                    // written or changed-length replacement without reading any frames.
                    using (var file = new FileStream(result.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (result.Bytes <= 0 || file.Length != result.Bytes)
                        {
                            error = UiText.Format("Output has changed since export: {0}", Path.GetFileName(result.Path));
                            return null;
                        }
                    }
                }
                catch (FileNotFoundException)
                {
                    error = UiText.Format("Output no longer exists: {0}", Path.GetFileName(result.Path));
                    return null;
                }
                catch (DirectoryNotFoundException)
                {
                    error = UiText.Format("Output no longer exists: {0}", Path.GetFileName(result.Path));
                    return null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    error = UiText.Format("Output is busy or unavailable: {0}", Path.GetFileName(result.Path));
                    return null;
                }
                if (seen.Add(result.Path)) paths.Add(result.Path);
            }
            if (paths.Count == 0) return null;
            count = paths.Count;
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, paths.ToArray());
            // CFSTR_PREFERREDDROPEFFECT: a four-byte DROPEFFECT_COPY value, read by Explorer.
            data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }, false));
            return data;
        }

        private static Button AddButton(Panel panel, string caption)
        {
            var button = new Button { Content = caption, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 6) };
            panel.Children.Add(button);
            return button;
        }
    }
}
