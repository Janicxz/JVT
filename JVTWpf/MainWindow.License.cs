// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private void ShowLicense()
        {
            var dialog = new Window
            {
                Title = UiText.Get("About JVT and license"),
                Owner = this,
                Width = Math.Min(710, SystemParameters.WorkArea.Width),
                Height = Math.Min(650, SystemParameters.WorkArea.Height),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            dialog.SetResourceReference(BackgroundProperty, "UiCanvas");
            dialog.SetResourceReference(ForegroundProperty, "UiText");
            var root = new DockPanel { Margin = new Thickness(18) };
            dialog.Content = root;
            var summary = new TextBlock
            {
                Text = "Copyright © 2019–2026 Jani Luostarinen (Janicxz)\n\n"
                    + UiText.Get("JVT's original code is licensed under GNU GPL version 3 or later. Third-party components keep their own licenses."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            };
            DockPanel.SetDock(summary, Dock.Top);
            root.Children.Add(summary);
            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            string repository = "https://github.com/Janicxz/JVT";
            string revision = "master";
            try
            {
                string marker = Path.Combine(AppContext.BaseDirectory, "JVT-BUILD.txt");
                if (new FileInfo(marker).Exists && new FileInfo(marker).Length <= 64)
                {
                    string value = File.ReadAllText(marker).Trim();
                    if (Regex.IsMatch(value, @"\A[0-9a-f]{40}\z")) revision = value;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            actions.Children.Add(QuickStartGuide.GuideButton("Source code", () => OpenLicenseLink(dialog, repository + "/tree/" + revision)));
            actions.Children.Add(QuickStartGuide.GuideButton("Third-party licenses", () => OpenLicenseLink(dialog, repository + "/blob/" + revision + "/packaging/THIRD-PARTY-NOTICES.md")));
            actions.Children.Add(QuickStartGuide.GuideButton("Close", dialog.Close));
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("JVTWpf.GPL3"))
            using (var reader = new StreamReader(stream))
            {
                var license = new TextBox
                {
                    Text = reader.ReadToEnd(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8)
                };
                System.Windows.Automation.AutomationProperties.SetName(license, "GNU General Public License");
                root.Children.Add(license);
            }
            dialog.ShowDialog();
        }

        private static void OpenLicenseLink(Window owner, string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(owner, url, UiText.Get("About JVT and license"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
