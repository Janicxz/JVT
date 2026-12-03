using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class PortableUpdateWindow : Window
    {
        private readonly Func<bool> canStage;
        private readonly TextBlock versions;
        private readonly TextBlock status;
        private readonly TextBox notes;
        private readonly Button stage;
        private readonly Button recheck;
        private readonly Button cancel;
        private UpdateResult current;
        private CancellationTokenSource operation;
        private bool closing;
        private readonly bool hasFixture;

        internal PortableUpdateWindow(Func<bool> canStage, UpdateResult fixture = null)
        {
            this.canStage = canStage;
            hasFixture = fixture != null;
            Title = UiText.Get("Application updates");
            Width = 680;
            Height = Math.Min(630, SystemParameters.WorkArea.Height);
            MinWidth = 475;
            MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");

            var panel = new DockPanel { Margin = new Thickness(20) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            versions = Text("");
            header.Children.Add(versions);
            header.Children.Add(Text("Release notes"));
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var footer = new StackPanel();
            status = Text("");
            footer.Children.Add(status);
            footer.Children.Add(Text("JVT only stages the portable ZIP. It does not install, run, or replace files. SHA-256 checks use GitHub's published metadata and release checksum, not an independent code-signing signature."));
            footer.Children.Add(Text("To install, close JVT, extract into a new folder, and copy any portable settings and FFmpeg runtimes you want to keep. Leave saved sessions and outputs where they are. Keep the old folder to roll back."));
            var startup = new CheckBox { Content = UiText.Get("Check for updates at startup"), Margin = new Thickness(0, 9, 0, 8),
                IsChecked = !hasFixture && PortableUpdates.StartupEnabled(), IsEnabled = !hasFixture };
            startup.Click += (sender, args) =>
            {
                try { PortableUpdates.SetStartupEnabled(startup.IsChecked == true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    startup.IsChecked = PortableUpdates.StartupEnabled();
                    status.Text = UiText.Get("Could not save the update preference.");
                }
            };
            footer.Children.Add(startup);

            var buttons = new WrapPanel();
            recheck = MakeButton("Check GitHub", async () => await CheckAsync());
            buttons.Children.Add(recheck);
            buttons.Children.Add(MakeButton("Open release notes", () => Open(PortableUpdates.ReleaseUrl(current?.Latest))));
            stage = MakeButton("Download and stage ZIP…", async () => await StageAsync());
            stage.SetResourceReference(StyleProperty, "UiPrimaryButton");
            buttons.Children.Add(stage);
            cancel = MakeButton("Cancel", () => operation?.Cancel());
            cancel.IsEnabled = false;
            buttons.Children.Add(cancel);
            footer.Children.Add(buttons);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            notes = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(notes, UiText.Get("Release notes"));
            panel.Children.Add(notes);
            Content = panel;
            Closed += (s, e) => { closing = true; operation?.Cancel(); };
            SetResult(fixture);
            if (!hasFixture) Loaded += async (s, e) => await CheckAsync();
        }

        private static TextBlock Text(string text)
        {
            var block = new TextBlock { Text = UiText.Get(text), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 3) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            return block;
        }

        private static Button MakeButton(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(0, 0, 7, 4) };
            button.Click += (s, e) => handler();
            return button;
        }

        private void Open(string address)
        {
            try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception || ex is IOException || ex is InvalidOperationException)
            { status.Text = UiText.Get("Could not open the release page."); }
        }

        private void SetResult(UpdateResult result)
        {
            current = result;
            versions.Text = UiText.Format("Installed: {0} · Latest stable: {1}",
                result?.Installed?.Tag ?? UiText.Get("Unknown build"), result?.Latest?.Tag ?? UiText.Get("Not checked"));
            string body = result?.Latest?.Notes ?? "";
            notes.Text = body.Length > 16000 ? body.Substring(0, 16000) + "…" : body;
            notes.ScrollToHome();
            var asset = PortableUpdates.OfficialAsset(result?.Latest, PortableUpdates.ZipName, PortableUpdates.ZipLimit);
            var checksum = PortableUpdates.OfficialAsset(result?.Latest, PortableUpdates.ChecksumName, 64 * 1024);
            bool compatible = asset != null && checksum != null && PortableUpdates.IsCommit(result?.Latest?.Commit);
            stage.IsEnabled = !hasFixture && operation == null && result?.Latest != null && compatible &&
                (result.Installed == null || result.Newer);
            if (result?.Latest == null)
                status.Text = UiText.Get(result == null ? "Checks contact the official JVT GitHub repository." : "No stable release is available.");
            else if (result.Installed != null && !result.Newer)
                status.Text = UiText.Get("You already have the latest stable version.");
            else if (!compatible)
                status.Text = UiText.Get("No compatible, verifiable portable package is available.");
            else
                status.Text = (result.Installed == null
                    ? UiText.Get("The installed build has no matching published release. Compare versions before staging.") + " "
                    : UiText.Get("A new stable release is available.") + " ")
                    + UiText.Format("Portable download: {0:0.0} MiB.", asset.Size / (1024d * 1024));
        }

        private CancellationTokenSource Begin(string text)
        {
            if (operation != null || closing || hasFixture) return null;
            var token = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            operation = token;
            recheck.IsEnabled = stage.IsEnabled = false;
            cancel.IsEnabled = true;
            status.Text = UiText.Get(text);
            return token;
        }

        private void End(CancellationTokenSource token, string message)
        {
            operation = null;
            token.Dispose();
            if (closing) return;
            recheck.IsEnabled = true;
            cancel.IsEnabled = false;
            SetResult(current);
            if (message != null) status.Text = message;
        }

        private async Task CheckAsync()
        {
            var token = Begin("Checking the official JVT releases…");
            if (token == null) return;
            string message = null;
            try { current = await PortableUpdates.CheckAsync(token.Token); }
            catch (OperationCanceledException) { message = UiText.Get("The update check was cancelled or timed out."); }
            catch (HttpRequestException ex) { message = UiText.Get("Could not reach GitHub.") + " " + ex.Message; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is SerializationException)
            { message = UiText.Get("Could not read the GitHub release information."); }
            finally { End(token, message); }
        }

        private async Task StageAsync()
        {
            if (current?.Latest == null || operation != null) return;
            if (!canStage())
            {
                status.Text = UiText.Get("Save your session and finish any exports before staging an update.");
                return;
            }
            if (MessageBox.Show(this, UiText.Get("Download and verify the portable ZIP now? JVT will not install or open the archive."),
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var token = Begin("Downloading and verifying the portable ZIP…");
            if (token == null) return;
            string message = null;
            try
            {
                var path = await PortableUpdates.StageAsync(current.Latest, PortableUpdates.StagingRoot, token.Token);
                message = UiText.Format("Staged without installing: {0}", path);
            }
            catch (OperationCanceledException) { message = UiText.Get("The download was cancelled or timed out."); }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            { message = UiText.Get("No update was staged.") + " " + ex.Message; }
            finally { End(token, message); }
        }
    }

    public partial class MainWindow
    {
        private bool updateChangesUnsaved;
        private CancellationTokenSource startupUpdateCheck;

        private void InitializeUpdateChecks()
        {
            checkUpdatesMenu.Click += (s, e) =>
                new PortableUpdateWindow(() => !ExportQueue.Shared.HasWork && CommitQueueEdit() && !updateChangesUnsaved) { Owner = this }.ShowDialog();
            editHistory.Changed += () => updateChangesUnsaved = true;
            Loaded += async (s, e) =>
            {
                if (!PortableUpdates.StartupEnabled() || startupUpdateCheck != null) return;
                var token = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                startupUpdateCheck = token;
                try
                {
                    var updates = await PortableUpdates.CheckAsync(token.Token);
                    if (updates.Newer && !token.IsCancellationRequested)
                    {
                        recordingStatus.Text = UiText.Format("JVT {0} is available. See Help for updates.", updates.Latest.Tag);
                        recordingStatus.ToolTip = recordingStatus.Text;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is InvalidDataException ||
                    ex is SerializationException || ex is OperationCanceledException) { }
                finally
                {
                    startupUpdateCheck = null;
                    token.Dispose();
                }
            };
            Closed += (s, e) => startupUpdateCheck?.Cancel();
        }
    }
}
