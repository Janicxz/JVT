using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace JVTWpf
{
    // This first setup page runs before dependency checks or the editor create localized controls.
    internal sealed class SetupLanguageWindow : Window
    {
        private readonly string preferencePath;
        private readonly ListBox languages = new ListBox
        {
            DisplayMemberPath = "NativeName",
            SelectedValuePath = "Code",
            SelectionMode = SelectionMode.Single
        };
        private readonly TextBlock heading = new TextBlock
        {
            FontSize = 23,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 13)
        };
        private readonly TextBlock error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = Visibility.Collapsed
        };
        private readonly Button proceed = new Button { IsDefault = true, MinWidth = 100, Padding = new Thickness(12, 4, 12, 4) };
        private readonly Button cancel = new Button
        {
            IsCancel = true,
            MinWidth = 100,
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };

        internal SetupLanguageWindow(string preferencePath = null, CultureInfo preferredCulture = null)
        {
            this.preferencePath = preferencePath;
            Title = "JVT";
            Width = Math.Min(460, SystemParameters.WorkArea.Width);
            Height = Math.Min(370, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            AutomationProperties.SetAutomationId(this, "setupLanguageWindow");
            AutomationProperties.SetAutomationId(languages, "setupLanguageList");
            AutomationProperties.SetAutomationId(proceed, "continueSetupLanguage");
            AutomationProperties.SetAutomationId(cancel, "cancelSetupLanguage");
            AutomationProperties.SetAutomationId(error, "setupLanguageError");
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);

            var choices = new Style(typeof(ListBoxItem));
            choices.Setters.Add(new Setter(PaddingProperty, new Thickness(10, 5, 10, 5)));
            choices.Setters.Add(new Setter(AutomationProperties.AutomationIdProperty,
                new Binding("Code") { StringFormat = "setupLanguage-{0}" }));
            choices.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding("NativeName")));
            languages.ItemContainerStyle = choices;
            languages.ItemsSource = UiText.AvailableLanguages;
            ScrollViewer.SetVerticalScrollBarVisibility(languages, ScrollBarVisibility.Auto);

            var layout = new DockPanel { Margin = new Thickness(18) };
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            actions.Children.Add(cancel);
            actions.Children.Add(proceed);
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            DockPanel.SetDock(error, Dock.Bottom);
            layout.Children.Add(error);
            layout.Children.Add(languages);
            Content = layout;

            languages.SelectionChanged += (sender, args) => UpdateLabels();
            proceed.Click += (sender, args) => ContinueSetup();
            languages.SelectedValue = SuggestedLanguage(preferredCulture ?? CultureInfo.CurrentUICulture);
            UpdateLabels();
            Loaded += (sender, args) =>
            {
                if (languages.SelectedItem != null &&
                    languages.ItemContainerGenerator.ContainerFromItem(languages.SelectedItem) is ListBoxItem item)
                    item.Focus();
                else languages.Focus();
            };
        }

        private static string SuggestedLanguage(CultureInfo culture)
        {
            while (culture.Name.Length != 0)
            {
                var match = UiText.AvailableLanguages.FirstOrDefault(choice =>
                    string.Equals(choice.Code, culture.Name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match.Code;
                culture = culture.Parent;
            }
            return UiText.English;
        }

        private string SelectedLanguage => languages.SelectedValue as string ?? UiText.English;

        private void UpdateLabels()
        {
            var language = SelectedLanguage;
            heading.Text = UiText.GetForLanguage(language, "Choose a language");
            AutomationProperties.SetName(languages, UiText.GetForLanguage(language, "Language"));
            proceed.Content = UiText.GetForLanguage(language, "Continue");
            cancel.Content = UiText.GetForLanguage(language, "Cancel");
            error.Visibility = Visibility.Collapsed;
            proceed.IsEnabled = languages.SelectedValue is string;
        }

        private void ContinueSetup()
        {
            string choice = languages.SelectedValue as string;
            if (choice == null) return;
            try
            {
                UiText.SavePreference(choice, preferencePath);
                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error.Text = UiText.GetForLanguage(choice, "Could not save the selected language.");
                error.Visibility = Visibility.Visible;
            }
        }
    }
}
