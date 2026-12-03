using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class MainWindow
    {
        internal bool StartupRecoveryEnabled { get; set; }
        private bool recoveryRestoredAtLaunch;
        private bool recoveryHasEdits;
        private bool recoveryNeedsWrite;
        private bool recoveryOnHold;
        private bool updatingRecoveryPreference;
        private bool ownsRecoveryCopy;
        private FileStream recoveryLock;
        private string recoverySource;
        private TimeSpan recoveryPosition;

        private static string RecoveryOffPath { get { return Path.Combine(AppPaths.Settings, "recovery-off"); } }

        private static bool IsRecoveryError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                ex is InvalidOperationException || ex is ArgumentException || ex is NotSupportedException;
        }

        private void InitializeRecovery()
        {
            if (!StartupRecoveryEnabled) return;
            try
            {
                Directory.CreateDirectory(AppPaths.Settings);
                recoveryLock = new FileStream(EditingSession.RecoveryPath + ".lock", FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (IsRecoveryError(ex))
            {
                Console.WriteLine("Recovery could not acquire the writer lock: " + ex.GetType().Name);
                autoSaveSession.IsEnabled = false;
                recoverSessionButton.IsEnabled = false;
                return;
            }

            updatingRecoveryPreference = true;
            try { autoSaveSession.IsChecked = !File.Exists(RecoveryOffPath); }
            finally { updatingRecoveryPreference = false; }
            if (File.Exists(EditingSession.RecoveryPath))
            {
                // An explicit Explorer/CLI request always wins over a prior draft.
                recoveryOnHold = true;
                if (InitialRecording == null) recoveryRestoredAtLaunch = OfferRecovery();
            }
            if (autoSaveSession.IsChecked == true) recoveryTimer.Start();
        }

        private void SetRecoveryPreference(bool enabled)
        {
            if (updatingRecoveryPreference) return;
            if (recoveryLock == null) return;
            try
            {
                if (enabled)
                {
                    File.Delete(RecoveryOffPath);
                    recoveryTimer.Start();
                }
                else
                {
                    File.WriteAllText(RecoveryOffPath, "off");
                    recoveryTimer.Stop();
                }
            }
            catch (Exception ex) when (IsRecoveryError(ex))
            {
                updatingRecoveryPreference = true;
                try { autoSaveSession.IsChecked = !enabled; }
                finally { updatingRecoveryPreference = false; }
                sessionStatus.Text = UiText.Get("Recovery preference could not be saved.");
            }
        }

        private bool OfferRecovery()
        {
            if (!File.Exists(EditingSession.RecoveryPath) || (StartupRecoveryEnabled && recoveryLock == null)) return false;
            try
            {
                var saved = EditingSession.Load(EditingSession.RecoveryPath);
                Console.WriteLine("Offering validated recovery copy.");
                var dialog = new SessionRecoveryWindow(saved) { Owner = this };
                dialog.ShowDialog();
                if (dialog.Choice == RecoveryChoice.Discard)
                {
                    File.Delete(EditingSession.RecoveryPath);
                    ownsRecoveryCopy = false;
                    recoveryOnHold = false;
                    RefreshRecoveryButton();
                }
                if (dialog.Choice != RecoveryChoice.Restore) return false;
                OpenValidatedSession(saved, EditingSession.RecoveryPath);
                ownsRecoveryCopy = true;
                recoveryOnHold = false;
                return true;
            }
            catch (Exception ex) when (IsRecoveryError(ex))
            {
                // Do not block startup. A bad copy is replaceable after the next
                // real edit, but it's never applied to the current session.
                recoveryOnHold = false;
                ownsRecoveryCopy = false;
                sessionStatus.Text = UiText.Get("The recovery copy could not be opened.");
                recordingStatus.Text = sessionStatus.Text;
                Console.WriteLine("Recovery offer failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private void RememberRecoveryPosition(EditingSession saved)
        {
            recoverySource = saved.Selection?.Source;
            recoveryPosition = TimeSpan.FromTicks(saved.PlayheadTicks);
        }

        private void AutosaveRecovery(bool closingWindow)
        {
            if (recoveryLock == null || recoveryOnHold || autoSaveSession.IsChecked != true || !recoveryHasEdits) return;
            // Do not replace the last usable copy while a new decoder open or
            // the recovered seek is still in flight.
            if (currentClip != null && !mediaReadyToPlay && restoredSelection == null) return;
            if (recoveryPlaybackPending) return;
            bool moved = mediaReadyToPlay && sourceScrub == null &&
                (!string.Equals(recoverySource, currentClip?.filePath, StringComparison.OrdinalIgnoreCase) ||
                 ((closingWindow || !sourcePlayback.IsPlaying) &&
                    Math.Abs((sourcePlayback.ActualPosition - recoveryPosition).TotalMilliseconds) >= 100));
            if (recoveryNeedsWrite || moved) WriteRecovery();
        }

        private void WriteRecovery()
        {
            if (videoClips == null || (videoClips.Count == 0 && !mediaReadyToPlay && restoredSelection == null)) return;
            try
            {
                var snapshot = SnapshotSession();
                snapshot.Save(EditingSession.RecoveryPath);
                RememberRecoveryPosition(snapshot);
                ownsRecoveryCopy = true;
                recoveryNeedsWrite = false;
                RefreshRecoveryButton();
            }
            catch (Exception ex) when (IsRecoveryError(ex))
            { sessionStatus.Text = UiText.Get("Recovery copy not saved: ") + ex.Message; }
        }

        private void MarkRecoverySaved()
        {
            recoveryHasEdits = recoveryNeedsWrite = false;
            if (recoveryLock == null || !ownsRecoveryCopy || recoveryOnHold) return;
            try
            {
                File.Delete(EditingSession.RecoveryPath);
                ownsRecoveryCopy = false;
                RefreshRecoveryButton();
            }
            catch (Exception ex) when (IsRecoveryError(ex))
            { System.Diagnostics.Trace.WriteLine(ex.Message); }
        }
    }

    internal enum RecoveryChoice { Later, Restore, Discard }

    internal sealed class SessionRecoveryWindow : Window
    {
        internal RecoveryChoice Choice { get; private set; }

        internal SessionRecoveryWindow(EditingSession saved)
        {
            Title = UiText.Get("JVT recovery");
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            var panel = new StackPanel { Margin = new Thickness(22) };
            Content = panel;
            panel.Children.Add(new TextBlock { Text = UiText.Get("Pick up your unfinished edit?"),
                FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var source = saved.Selection?.Source ?? saved.Clips.FirstOrDefault()?.Source;
            if (source != null) panel.Children.Add(new TextBlock { Text = Path.GetFileName(source), TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = Path.GetFileName(source), Margin = new Thickness(0, 9, 0, 0) });
            var details = new TextBlock { Text = UiText.Format("{0} queued", saved.Clips.Count),
                Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            details.SetResourceReference(ForegroundProperty, "UiMuted");
            panel.Children.Add(details);
            int missing = EditingSession.Missing(saved.AllClips().Select(c => c.Source)
                .Concat(saved.ProjectSources ?? Enumerable.Empty<string>())).Length;
            if (missing > 0) panel.Children.Add(new TextBlock {
                Text = UiText.Format("{0} missing recording(s). You can relink them after restoring.", missing),
                Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = UiText.Get("Not now keeps this copy for File → Recover and pauses autosave."),
                Margin = new Thickness(0, 13, 0, 14), TextWrapping = TextWrapping.Wrap });
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            panel.Children.Add(buttons);
            AddButton(buttons, "Discard recovery", "DiscardRecovery", RecoveryChoice.Discard);
            AddButton(buttons, "Not now", "DeferRecovery", RecoveryChoice.Later).IsCancel = true;
            var restore = AddButton(buttons, "Restore edit", "RestoreRecovery", RecoveryChoice.Restore);
            restore.SetResourceReference(StyleProperty, "UiPrimaryButton");
            restore.IsDefault = true;
        }

        private Button AddButton(Panel panel, string caption, string id, RecoveryChoice choice)
        {
            var button = QuickStartGuide.GuideButton(caption, () => { Choice = choice; Close(); });
            AutomationProperties.SetAutomationId(button, id);
            panel.Children.Add(button);
            return button;
        }
    }
}
