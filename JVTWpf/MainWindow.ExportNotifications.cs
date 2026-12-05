using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private ExportCompletionNotifications exportNotifications;
        private CheckBox exportNotificationsCheck;
        private CheckBox exportCornerCheck;

        private void InitializeExportNotifications(string settingsDirectory)
        {
            var shell = new SilentExportShellNotification(this);
            exportNotifications = new ExportCompletionNotifications(workspace, Dispatcher,
                Path.Combine(settingsDirectory, "export-completion-notifications.txt"),
                () => IsVisible && IsActive && WindowState != WindowState.Minimized, shell.Show);
            exportNotificationsMenu.IsChecked = exportNotifications.Enabled;
            exportNotificationsMenu.Click += (s, e) => SetExportNotifications(exportNotificationsMenu.IsChecked);
            exportCornerMenu.IsChecked = exportNotifications.PreferWindows;
            exportCornerMenu.Click += (s, e) => SetExportCorner(exportCornerMenu.IsChecked);
            Deactivated += (s, e) => exportNotifications.Hide();
            Closed += (s, e) => { exportNotifications.Dispose(); shell.Dispose(); };
        }

        private CheckBox CreateExportNotificationsCheck()
        {
            exportNotificationsCheck = new CheckBox { Content = UiText.Get(ExportCompletionNotifications.PreferenceLabel),
                IsChecked = exportNotifications.Enabled, Margin = new Thickness(0, 3, 0, 5) };
            exportNotificationsCheck.Click += (s, e) => SetExportNotifications(exportNotificationsCheck.IsChecked == true);
            return exportNotificationsCheck;
        }

        private CheckBox CreateExportCornerCheck()
        {
            exportCornerCheck = new CheckBox { Content = UiText.Get(ExportCompletionNotifications.CornerLabel),
                IsChecked = exportNotifications.PreferWindows, Margin = new Thickness(0, 3, 0, 5) };
            exportCornerCheck.Click += (s, e) => SetExportCorner(exportCornerCheck.IsChecked == true);
            return exportCornerCheck;
        }

        private void SetExportCorner(bool enabled)
        {
            try { exportNotifications.SavePreferWindows(enabled); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { workspaceStatus.Text = UiText.Get("Couldn't save the export notification preference."); }
            exportCornerMenu.IsChecked = exportNotifications.PreferWindows;
            if (exportCornerCheck != null) exportCornerCheck.IsChecked = exportNotifications.PreferWindows;
        }

        private void SetExportNotifications(bool enabled)
        {
            try { exportNotifications.SaveEnabled(enabled); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { workspaceStatus.Text = UiText.Get("Couldn't save the export notification preference."); }
            exportNotificationsMenu.IsChecked = exportNotifications.Enabled;
            if (exportNotificationsCheck != null) exportNotificationsCheck.IsChecked = exportNotifications.Enabled;
        }

        internal static void NotifyExportCompleted(IList<ExportResult> results,
            ExportClipboardOutcome clipboard = ExportClipboardOutcome.NotRequested)
        {
            // Call on the UI dispatcher after any opt-in clipboard operation has
            // reported its real result; this is deliberately not a queue event.
            try { (Application.Current?.MainWindow as MainWindow)?.exportNotifications?.Submit(results, clipboard); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Export notification skipped: " + ex.GetType().Name); }
        }

        internal static async Task NotifyWhenExportCompletes(params ExportJob[] jobs)
        {
            if (jobs.Length == 0) return;
            try
            {
                var completed = await Task.WhenAll(jobs.Select(job => job.Completion.Task)).ConfigureAwait(false);
                var app = Application.Current;
                if (app == null || app.Dispatcher.HasShutdownStarted) return;
                await app.Dispatcher.InvokeAsync(() => NotifyExportCompleted(completed.SelectMany(n => n).ToArray())).Task
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failed or cancelled member is not a successful batch.
                // The queue and history already show any partial results.
                System.Diagnostics.Trace.WriteLine("No completion notification: " + ex.GetType().Name);
            }
        }
    }
}
