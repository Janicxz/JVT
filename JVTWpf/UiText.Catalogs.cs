using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JVTWpf
{
    internal sealed class UiLanguage
    {
        public string Code { get; }
        public string NativeName { get; }

        internal UiLanguage(string code, string nativeName)
        {
            Code = code;
            NativeName = nativeName;
        }
    }

    internal static class UiTextCatalogs
    {
        private const string Prefix = "JVTWpf.Translations.";
        private const string Suffix = ".json";
        private static readonly Regex LocaleCode = new Regex(@"\A[a-z]{2,3}(?:-[a-z0-9]{2,8})*\z", RegexOptions.CultureInvariant);
        // Consume an even number of literal opening braces before a real format item.
        // This allows translations to reorder indexes but not drop or invent them.
        private static readonly Regex Placeholder = new Regex(@"(?<!\{)(?:\{\{)*\{(?<index>[0-9]+)(?=\s*[,}:])",
            RegexOptions.CultureInvariant);
        private static readonly Lazy<CatalogSet> Catalogs = new Lazy<CatalogSet>(ReadEmbedded, true);

        private sealed class Catalog
        {
            internal Catalog(UiLanguage language, Dictionary<string, string> messages)
            {
                Language = language;
                Messages = messages;
            }

            internal UiLanguage Language { get; }
            internal Dictionary<string, string> Messages { get; }
        }

        private sealed class CatalogSet
        {
            internal CatalogSet(Dictionary<string, Catalog> entries)
            {
                Entries = entries;
                // English and Finnish retain their first two positions; new languages
                // appear in a deterministic order without additional setup or menu edits.
                Order = Array.AsReadOnly(entries.Values.Select(item => item.Language)
                    .OrderBy(item => item.Code == UiText.English ? 0 : item.Code == UiText.Finnish ? 1 : 2)
                    .ThenBy(item => item.Code, StringComparer.Ordinal).ToArray());
            }

            internal Dictionary<string, Catalog> Entries { get; }
            internal IReadOnlyList<UiLanguage> Order { get; }
        }

        internal static IReadOnlyList<UiLanguage> AvailableLanguages => Catalogs.Value.Order;

        internal static UiLanguage Find(string code)
        {
            Catalog result;
            return code != null && Catalogs.Value.Entries.TryGetValue(code, out result) ? result.Language : null;
        }

        internal static bool TryGet(string code, string key, out string text)
        {
            text = null;
            Catalog catalog;
            return code != null && Catalogs.Value.Entries.TryGetValue(code, out catalog)
                && catalog.Messages.TryGetValue(key, out text);
        }

        private static CatalogSet ReadEmbedded()
        {
            var entries = new Dictionary<string, Catalog>(StringComparer.OrdinalIgnoreCase)
            {
                [UiText.English] = BuiltIn(UiText.English, "English"),
                [UiText.Finnish] = BuiltIn(UiText.Finnish, "Suomi")
            };
            Assembly assembly = typeof(UiTextCatalogs).Assembly;
            foreach (string resource in assembly.GetManifestResourceNames().OrderBy(name => name, StringComparer.Ordinal))
            {
                if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(Suffix, StringComparison.Ordinal)) continue;
                string code = resource.Substring(Prefix.Length, resource.Length - Prefix.Length - Suffix.Length);
                if (!LocaleCode.IsMatch(code) || code == UiText.English) continue;

                try
                {
                    CultureInfo.GetCultureInfo(code);
                    using (var stream = assembly.GetManifestResourceStream(resource))
                    {
                        var catalog = stream == null ? null : ReadCatalog(stream, code);
                        if (catalog != null) entries[code] = catalog;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is JsonException || ex is CultureNotFoundException
                    || ex is DecoderFallbackException || ex is InvalidOperationException)
                {
                    // A broken language pack is omitted; it must not block startup.
                }
            }
            return new CatalogSet(entries);
        }

        private static Catalog BuiltIn(string code, string nativeName) =>
            new Catalog(new UiLanguage(code, nativeName), new Dictionary<string, string>(StringComparer.Ordinal));

        private static Catalog ReadCatalog(Stream stream, string code)
        {
            // StreamReader accepts UTF-8 both with and without a BOM.
            using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false))
            using (var json = JsonDocument.Parse(reader.ReadToEnd().TrimStart('\ufeff')))
            {
                var root = json.RootElement;
                JsonElement name, messages;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("nativeName", out name)
                    || name.ValueKind != JsonValueKind.String || !root.TryGetProperty("messages", out messages)
                    || messages.ValueKind != JsonValueKind.Object) return null;
                string nativeName = name.GetString().Trim();
                if (nativeName.Length == 0 || nativeName.Length > 80 || nativeName.Any(char.IsControl)) return null;

                var translations = new Dictionary<string, string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var message in messages.EnumerateObject())
                {
                    string key = message.Name;
                    // A duplicate is ambiguous; use the fallback for that key.
                    if (!seen.Add(key))
                    {
                        translations.Remove(key);
                        continue;
                    }
                    string value = message.Value.ValueKind == JsonValueKind.String ? message.Value.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)
                        && HasCompatiblePlaceholders(key, value))
                        translations.Add(key, value);
                }
                return translations.Count == 0 ? null : new Catalog(new UiLanguage(code, nativeName), translations);
            }
        }

        private static bool HasCompatiblePlaceholders(string source, string localized)
        {
            var indexes = new HashSet<string>(Placeholder.Matches(source).Select(match => match.Groups["index"].Value));
            if (!indexes.SetEquals(Placeholder.Matches(localized).Select(match => match.Groups["index"].Value))) return false;
            if (indexes.Count == 0) return true;
            try
            {
                CompositeFormat.Parse(localized);
                return true;
            }
            catch (FormatException) { return false; }
        }
    }
}
