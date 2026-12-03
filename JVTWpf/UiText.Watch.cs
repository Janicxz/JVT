using System.Collections.Generic;

namespace JVTWpf
{
    internal static partial class UiText
    {
        static partial void AddWatchTranslations(Dictionary<string, string> target)
        {
            target["_Automation"] = "_Automaatio";
            target["Watch rules…"] = "Seurantasäännöt…";
            target["Recording folder automation"] = "Tallennekansioiden automaatio";
            target["Only finished recordings in folders you choose can trigger a rule."] = "Vain valitsemiesi kansioiden valmiit tallenteet käynnistävät säännön.";
            target["Start watching"] = "Aloita seuranta";
            target["Pause watching"] = "Keskeytä seuranta";
            target["Stop and cancel automatic exports"] = "Pysäytä ja peruuta automaattiset viennit";
            target["New watch rule"] = "Uusi seurantasääntö";
            target["Remove rule"] = "Poista sääntö";
            target["Input folder"] = "Lähdekansio";
            target["Filename pattern"] = "Tiedostonimikaava";
            target["Action"] = "Toiminto";
            target["Output folder"] = "Vientikansio";
            target["Enable this rule"] = "Ota sääntö käyttöön";
            target["Dry-run preview"] = "Koeajon esikatselu";
            target["Save rule"] = "Tallenna sääntö";
            target["Show watch log"] = "Näytä seurantaloki";
            target["Retry selected recording"] = "Yritä valittua tallennetta uudelleen";
            target["Expected or actual output"] = "Arvioitu tai toteutunut vientitiedosto";
            target["Watching enabled rules."] = "Käytössä olevia sääntöjä seurataan.";
            target["Automation is paused. Existing files are never overwritten."] = "Automaatio on tauolla. Olemassa olevia tiedostoja ei korvata.";
            target["Checking finished recordings without queueing anything…"] = "Tarkistetaan valmiit tallenteet lisäämättä mitään jonoon…";
            target["Dry run: {0} finished matches. No files were queued or written."] = "Koeajo: {0} valmista osumaa. Tiedostoja ei lisätty jonoon eikä kirjoitettu.";
            target["Run a dry-run preview of this configuration before enabling it."] = "Tee näillä asetuksilla koeajo ennen säännön käyttöönottoa.";
            target["Watch rules could not be saved."] = "Seurantasääntöjä ei voitu tallentaa.";
            target["Save and enable at least one rule first."] = "Tallenna ja ota ensin käyttöön ainakin yksi sääntö.";
            target["Browse folder…"] = "Selaa kansioita…";
            target["Queue full recording"] = "Lisää koko tallenne jonoon";
            target["Remux to MP4"] = "Paketoi MP4:ksi ilman uudelleenkoodausta";
            target["Convert with preset"] = "Muunna esiasetuksella";
            target["Enabled"] = "Käytössä";
            target["Disabled"] = "Pois käytöstä";
            target["Scheduled"] = "Ajastettu";
            target["Interrupted"] = "Keskeytyi";
            target["Already logged"] = "Jo käsitelty tai kirjattu";
            target["Dry run"] = "Koeajo";
            target["Queued"] = "Lisätty jonoon";
            target["At most 16 watch rules can be saved."] = "Seurantasääntöjä voi tallentaa enintään 16.";
            target["Choose an input folder on a local drive."] = "Valitse lähdekansio paikalliselta levyltä.";
            target["Enter a filename pattern such as *.mp4 or replay_*.mkv."] = "Syötä tiedostonimikaava, esimerkiksi *.mp4 tai replay_*.mkv.";
            target["Choose a supported watch action."] = "Valitse tuettu seurantatoiminto.";
            target["Choose a valid export preset."] = "Valitse kelvollinen viennin esiasetus.";
            target["Output folders cannot contain any watched input folder."] = "Vientikansio ei saa sisältää seurattua lähdekansiota.";
            target["JVT's export folder cannot be watched."] = "JVT:n vientikansiota ei voi seurata.";
            target["The output folder is unavailable or uses a link."] = "Vientikansio ei ole käytettävissä tai se käyttää linkkiä.";
            target["The output folder has too many conflicting filenames."] = "Vientikansiossa on liian monta samannimistä tiedostoa.";
            target["Watch rules could not start. Check the settings or close the other JVT instance."] = "Seurantaa ei voitu käynnistää. Tarkista asetukset tai sulje toinen JVT-ikkuna.";
            target["Clip queue; no file is written"] = "Leikejono; tiedostoa ei kirjoiteta";
            target["Watch rules paused: the 3,000-entry duplicate protection log is full."] = "Seuranta keskeytettiin: 3 000 merkinnän toistosuojaloki on täynnä.";
            target["Enable the original rule before retrying."] = "Ota alkuperäinen sääntö käyttöön ennen uutta yritystä.";
            target["Watch rules paused because the log could not be saved."] = "Seuranta keskeytettiin, koska lokia ei voitu tallentaa.";
            target["The recording changed before automation could process it."] = "Tallenne muuttui ennen kuin automaatio ehti käsitellä sen.";
        }
    }
}
