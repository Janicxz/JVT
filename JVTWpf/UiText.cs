using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Markup;

namespace JVTWpf
{
    internal static partial class UiText
    {
        internal const string English = "en";
        internal const string Finnish = "fi";
        internal static string Language { get; private set; } = English;

        private static string PreferencePath { get { return Path.Combine(AppPaths.Settings, "language.txt"); } }
        private static readonly Lazy<Dictionary<string, string>> FinnishText =
            new Lazy<Dictionary<string, string>>(BuildFinnish, true);

        private static Dictionary<string, string> BuildFinnish()
        {
            var target = new Dictionary<string, string>(StringComparer.Ordinal);
            AddDialogTranslations(target);
            AddCoreTranslations(target);
            AddHistoryTranslations(target);
            AddLibraryTranslations(target);
            AddShortcutTranslations(target);
            AddWatchTranslations(target);
            AddUpdateTranslations(target);
            return target;
        }

        static partial void AddDialogTranslations(Dictionary<string, string> target);
        static partial void AddHistoryTranslations(Dictionary<string, string> target);
        static partial void AddLibraryTranslations(Dictionary<string, string> target);
        static partial void AddWatchTranslations(Dictionary<string, string> target);

        internal static string Get(string english) => GetForLanguage(Language, english);

        internal static string GetForLanguage(string language, string english)
        {
            if (english == null) return null;
            string localized;
            if (UiTextCatalogs.TryGet(language, english, out localized)) return localized;
            return string.Equals(language, Finnish, StringComparison.OrdinalIgnoreCase)
                && FinnishText.Value.TryGetValue(english, out localized) ? localized : english;
        }

        internal static string Format(string english, params object[] arguments)
        {
            var culture = CultureInfo.GetCultureInfo(Language);
            var localized = Get(english);
            try { return string.Format(culture, localized, arguments); }
            catch (FormatException) when (localized != english)
            {
                return string.Format(culture, english, arguments);
            }
        }

        internal static string ReadPreference(string path = null)
        {
            try { return UiTextCatalogs.Find(File.ReadAllText(path ?? PreferencePath).Trim())?.Code ?? English; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return English; }
        }

        // Load once before any window is initialized. Do not change the thread culture:
        // preset values and time/number editors keep their existing invariant formats.
        internal static void LoadPreference(string path = null)
        {
            Language = ReadPreference(path);
        }

        internal static void SavePreference(string language, string path = null)
        {
            language = UiTextCatalogs.Find(language)?.Code ?? throw new ArgumentOutOfRangeException(nameof(language));
            string destination = Path.GetFullPath(path ?? PreferencePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, language);
                if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        internal static IReadOnlyList<UiLanguage> AvailableLanguages => UiTextCatalogs.AvailableLanguages;
    }

    [MarkupExtensionReturnType(typeof(string))]
    public sealed class UiTextExtension : MarkupExtension
    {
        public UiTextExtension(string english)
        {
            English = english;
        }

        [ConstructorArgument("english")]
        public string English { get; private set; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return UiText.Get(English);
        }
    }

    // Translate presentation values while keeping on-disk preset names, enum-like
    // values, and automation/test selectors stable.
    public sealed class UiTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var english = value as string;
            return english == null ? value : UiText.Get(english);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }
}
