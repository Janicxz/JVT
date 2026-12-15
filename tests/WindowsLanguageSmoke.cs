using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using JVTWpf;

internal static partial class WindowsFFmpegSmoke
{
    private static bool ContainsJapanese(string value) =>
        value != null && value.Any(c => (c >= '\u3040' && c <= '\u30ff') || (c >= '\u4e00' && c <= '\u9faf'));

    private static void TestJapaneseLanguageCatalog(string sample)
    {
        string folder = Path.Combine(Path.GetTempPath(), "jvt-language-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string preference = Path.Combine(folder, "language.txt");
        string layout = Path.Combine(folder, "workspace.txt");
        var oldCulture = CultureInfo.CurrentCulture;
        var oldUiCulture = CultureInfo.CurrentUICulture;
        MainWindow window = null;
        try
        {
            if (!App.ShouldOfferSetupLanguage(folder))
                throw new Exception("Clean setup did not require a language selection.");
            var languages = UiText.AvailableLanguages.ToDictionary(choice => choice.Code, choice => choice.NativeName);
            if (!languages.TryGetValue("ja", out var japanese) || !ContainsJapanese(japanese) ||
                !languages.ContainsKey("en") || !languages.ContainsKey("fi"))
                throw new Exception("The published assembly did not discover Japanese alongside both existing languages.");
            File.WriteAllText(preference, "invalid-locale");
            if (!App.ShouldOfferSetupLanguage(folder) || UiText.ReadPreference(preference) != UiText.English)
                throw new Exception("An invalid locale did not fall back without blocking fresh setup.");
            UiText.SavePreference("ja", preference);
            UiText.LoadPreference(preference);
            if (UiText.Language != "ja" || App.ShouldOfferSetupLanguage(folder) ||
                !ContainsJapanese(UiText.Get("Setup wizard")) ||
                !ContainsJapanese(UiText.Get("Source preview")) ||
                UiText.Get("__missing_translation_fixture__") != "__missing_translation_fixture__" ||
                !UiText.Format("Found {0} candidate folders. Check only the ones you want.", 12).Contains("12") ||
                !Equals(oldCulture, CultureInfo.CurrentCulture) || !Equals(oldUiCulture, CultureInfo.CurrentUICulture))
                throw new Exception("Japanese did not persist, localize, format, or fall back without changing thread culture.");

            window = (MainWindow)LayoutWindow(layout);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainWindow).GetProperty("LanguagePreferenceFile", members).SetValue(window, preference, null);
            typeof(MainWindow).GetProperty("InitialRecording", members).SetValue(window, sample, null);
            ShowFixtureSource(window, "Japanese workspace");
            var menu = (MenuItem)window.FindName("viewLanguageMenu");
            var ja = menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "uiLanguage-ja");
            var source = (RadioButton)window.FindName("sourceTab");
            if (!ja.IsChecked || !ContainsJapanese(ja.Header as string) || !ContainsJapanese(source.Content as string))
                throw new Exception("The Japanese catalog did not reach the actual menu and WPF editor.");
            CapturePresetWindow(window, "jvt-japanese-workspace.png");
            var en = (MenuItem)window.FindName("englishLanguageMenu");
            en.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (!en.IsChecked || UiText.ReadPreference(preference) != UiText.English ||
                !ContainsJapanese(source.Content as string))
                throw new Exception("Changing Japanese to English did not save for restart without disturbing the live editor.");
            CloseFixtureSource(window);
            window = null;

            File.Delete(preference);
            if (!File.Exists(layout)) File.WriteAllText(layout, "existing workspace fixture");
            if (App.ShouldOfferSetupLanguage(folder))
                throw new Exception("An existing installation was sent back to language onboarding.");
        }
        finally
        {
            if (window != null) CloseFixtureSource(window);
            Directory.Delete(folder, true);
            UiText.LoadPreference(preference);
        }
        Console.WriteLine("Japanese catalog, saved language, existing-user bypass, culture-safe fallback, and actual WPF workspace passed.");
    }
}
