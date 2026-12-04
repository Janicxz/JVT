using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace JVTWpf
{
    internal static class QuickExportClipboardPreference
    {
        internal static bool Load(string path)
        {
            try { return File.ReadAllText(path).Trim() == "enabled"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        internal static void Save(string path, bool enabled)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, enabled ? "enabled" : "disabled");
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal enum QuickExportClipboardOutcome { NotRequested, Copied, Failed }

    internal sealed class QuickExportShareRow : StackPanel
    {
        private IReadOnlyList<ExportResult> latest = Array.Empty<ExportResult>();
        private readonly TextBlock label;
        private readonly TextBlock feedback;
        private readonly Button copy;
        private readonly Button open;
        private Point? dragStart;

        internal QuickExportShareRow()
        {
            Visibility = Visibility.Collapsed;
            Margin = new Thickness(0, 5, 0, 0);
            AutomationProperties.SetAutomationId(this, "latestQuickExport");
            var actions = new WrapPanel();
            label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 390,
                MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(label, UiText.Get("Latest quick export"));
            actions.Children.Add(label);
            copy = NewButton(actions, "Copy video file", "copyQuickExportFiles", () => Copy());
            open = NewButton(actions, "Open output folder", "openQuickExportFolder", OpenFolder);
            Children.Add(actions);
            feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            feedback.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
            Children.Add(feedback);
            label.PreviewMouseLeftButtonDown += (_sender, e) => { Keyboard.Focus(copy); dragStart = e.GetPosition(label); };
            label.PreviewMouseLeftButtonUp += (sender, args) => dragStart = null;
            label.PreviewMouseMove += (_sender, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) { dragStart = null; return; }
                if (!dragStart.HasValue) return;
                Point origin = dragStart.Value, now = e.GetPosition(label);
                if (Math.Abs(origin.X - now.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(origin.Y - now.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragStart = null;
                var data = ExportResultsWindow.BuildFileDrop(latest, out _, out string error);
                if (data == null) { Say(error); return; }
                try { DragDrop.DoDragDrop(label, data, DragDropEffects.Copy); }
                catch (ExternalException) { Say(UiText.Get("Couldn’t drag the video files. Try copying them instead.")); }
                e.Handled = true;
            };
        }

        internal IReadOnlyList<ExportResult> Outputs => latest;

        internal QuickExportClipboardOutcome ShowOutputs(IReadOnlyList<ExportResult> outputs, bool copyAutomatically)
        {
            if (outputs.Count == 0) return QuickExportClipboardOutcome.NotRequested;
            latest = outputs.ToArray();
            dragStart = null;
            string name = Path.GetFileName(latest[0].Path);
            double mib = latest.Sum(item => (double)item.Bytes) / 1048576d;
            label.Text = latest.Count == 1 ? UiText.Format("{0} · {1:N2} MiB", name, mib)
                : UiText.Format("{0} files · {1:N2} MiB", latest.Count, mib);
            label.ToolTip = UiText.Get("Drag the latest exported files to an app that accepts files.") + Environment.NewLine +
                string.Join(Environment.NewLine, latest.Select(item => Path.GetFileName(item.Path)));
            copy.Content = UiText.Get(latest.Count == 1 ? "Copy video file" : "Copy video files");
            open.Content = UiText.Get(latest.Count == 1 ? "Open output folder" : "Open first file’s folder");
            Visibility = Visibility.Visible;
            Say(null);
            return copyAutomatically ? Copy() : QuickExportClipboardOutcome.NotRequested;
        }

        internal QuickExportClipboardOutcome Copy(Action<DataObject> write = null)
        {
            var data = ExportResultsWindow.BuildFileDrop(latest, out int count, out string error);
            if (data == null) { Say(error); return QuickExportClipboardOutcome.Failed; }
            try
            {
                if (write == null) Clipboard.SetDataObject(data, true);
                else write(data);
                Say(count == 1 ? UiText.Get("Video file copied.") : UiText.Format("{0} video files copied.", count));
                return QuickExportClipboardOutcome.Copied;
            }
            catch (ExternalException)
            {
                Say(UiText.Get("Clipboard is busy. Try copying the video files again."));
                return QuickExportClipboardOutcome.Failed;
            }
        }

        private void OpenFolder()
        {
            if (latest.Count == 0) return;
            string folder = Path.GetDirectoryName(latest[0].Path);
            if (!Directory.Exists(folder)) { Say(UiText.Get("Output folder is unavailable.")); return; }
            try { Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            { Say(UiText.Get("Output folder is unavailable.")); }
        }

        private void Say(string message)
        {
            feedback.Text = message ?? "";
            feedback.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private static Button NewButton(Panel panel, string caption, string automationId, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(0, 0, 6, 2),
                Padding = new Thickness(7, 2, 7, 2) };
            AutomationProperties.SetAutomationId(button, automationId);
            button.Click += (sender, args) => handler();
            panel.Children.Add(button);
            return button;
        }
    }
}
