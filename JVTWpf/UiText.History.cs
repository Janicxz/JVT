using System.Collections.Generic;

namespace JVTWpf
{
    internal static partial class UiText
    {
        static partial void AddHistoryTranslations(Dictionary<string, string> target)
        {
            target["_Library"] = "_Kirjasto";
            target["Export history"] = "Vientihistoria";
            target["Find completed exports and previous export jobs."] = "Etsi valmiita vientitiedostoja ja aiempia vientitöitä.";
            target["Search exports"] = "Hae vientejä";
            target["All statuses"] = "Kaikki tilat";
            target["Partial"] = "Osittainen";
            target["Missing"] = "Puuttuu";
            target["Any date"] = "Kaikki päivät";
            target["Last 7 days"] = "Viimeiset 7 päivää";
            target["Last 30 days"] = "Viimeiset 30 päivää";
            target["Last 90 days"] = "Viimeiset 90 päivää";
            target["Date range"] = "Ajanjakso";
            target["Selected output path"] = "Valitun vientitiedoston polku";
            target["Open file"] = "Avaa tiedosto";
            target["Copy file"] = "Kopioi tiedosto";
            target["Forget selected"] = "Poista valitut historiasta";
            target["Forget entries older than 30 days"] = "Poista yli 30 päivää vanhat merkinnät";
            target["Refresh history"] = "Päivitä historia";
            target["Forgetting history does not delete media files."] = "Historiasta poistaminen ei poista mediatiedostoja.";
            target["Output"] = "Vientitiedosto";
            target["Date"] = "Päivä";
            target["Size"] = "Koko";
            target["Format"] = "Muoto";
            target["Source summary"] = "Lähteet";
            target["Job status"] = "Viennin tila";
            target["File status"] = "Tiedoston tila";
            target["No exports have been recorded yet."] = "Historiaan ei ole vielä tallennettu vientejä.";
            target["No exports match these filters."] = "Hakuehdoilla ei löytynyt vientejä.";
            target["Selected files copied."] = "Valitut tiedostot kopioitu.";
            target["Clipboard is busy. Try again."] = "Leikepöytä on varattu. Yritä uudelleen.";
            target["Output has changed since export: {0}"] = "Tiedosto on muuttunut viennin jälkeen: {0}";
            target["Output no longer exists: {0}"] = "Vientitiedostoa ei enää ole: {0}";
            target["Output is busy or unavailable: {0}"] = "Vientitiedosto on käytössä tai ei ole saatavilla: {0}";
            target["The output folder is missing."] = "Vientikansiota ei löydy.";
            target["Windows could not open this location or file."] = "Windows ei voinut avata sijaintia tai tiedostoa.";
            target["Forget the selected history entries? Media files will not be deleted."] = "Poistetaanko valitut historiasta? Mediatiedostoja ei poisteta.";
            target["Forget all history entries older than 30 days? Media files will not be deleted."] = "Poistetaanko yli 30 päivää vanhat historiatiedot? Mediatiedostoja ei poisteta.";
            target["No published output"] = "Ei tallennettua tiedostoa";
            target["{0:N2} MiB ({1:N0} bytes)"] = "{0:N2} MiB ({1:N0} tavua)";
            target["{0} recording"] = "{0} tallenne";
            target["{0} recordings"] = "{0} tallennetta";
            target[" · retry"] = " · uusi yritys";
            target["{0} · partial"] = "{0} · osittainen";
            target["Available"] = "Saatavilla";
            target["Export history could not be read. The saved file was left unchanged."] = "Vientihistoriaa ei voitu lukea. Tallennettua tiedostoa ei muutettu.";
            target["Export history could not be saved. No media files were changed."] = "Vientihistoriaa ei voitu tallentaa. Mediatiedostoja ei muutettu.";
        }
    }
}
