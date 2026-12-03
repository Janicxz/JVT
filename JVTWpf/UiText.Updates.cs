using System.Collections.Generic;

namespace JVTWpf
{
    internal static partial class UiText
    {
        private static void AddUpdateTranslations(Dictionary<string, string> target)
        {
            target["_Help"] = "_Ohje";
            target["A new stable release is available."] = "Uusi vakaa julkaisu on saatavilla.";
            target["Application updates"] = "Sovelluspäivitykset";
            target["Check GitHub"] = "Tarkista GitHubista";
            target["Check for updates at startup"] = "Tarkista päivitykset käynnistyksessä";
            target["Check for updates…"] = "Tarkista päivitykset…";
            target["Checking the official JVT releases…"] = "Tarkistetaan JVT:n viralliset julkaisut…";
            target["Checks contact the official JVT GitHub repository."] = "Tarkistus ottaa yhteyden JVT:n viralliseen GitHub-säilöön.";
            target["Could not open the release page."] = "Julkaisusivua ei voitu avata.";
            target["Could not reach GitHub."] = "GitHubiin ei saatu yhteyttä.";
            target["Could not read the GitHub release information."] = "GitHubin julkaisutietoja ei voitu lukea.";
            target["Could not save the update preference."] = "Päivitysasetusta ei voitu tallentaa.";
            target["Download and stage ZIP…"] = "Lataa ja valmistele ZIP…";
            target["Download and verify the portable ZIP now? JVT will not install or open the archive."] = "Ladataanko ja tarkistetaanko siirrettävä ZIP nyt? JVT ei asenna tai avaa pakettia.";
            target["Downloading and verifying the portable ZIP…"] = "Ladataan ja tarkistetaan siirrettävä ZIP…";
            target["GitHub rate limited the request. Try again later."] = "GitHub rajoitti pyyntöjä. Yritä myöhemmin uudelleen.";
            target["GitHub returned an unexpected download location."] = "GitHub palautti odottamattoman latausosoitteen.";
            target["GitHub returned too many download redirects."] = "GitHub ohjasi latauksen liian monta kertaa uudelleen.";
            target["Installed: {0} · Latest stable: {1}"] = "Asennettu: {0} · Uusin vakaa: {1}";
            target["JVT only stages the portable ZIP. It does not install, run, or replace files. SHA-256 checks use GitHub's published metadata and release checksum, not an independent code-signing signature."] = "JVT vain valmistelee siirrettävän ZIP-paketin. Se ei asenna, suorita tai korvaa tiedostoja. SHA-256-tarkistus perustuu GitHubin julkaisutietoihin ja julkaisun tarkistussummaan, ei erilliseen koodin allekirjoitukseen.";
            target["JVT {0} is available. See Help for updates."] = "JVT {0} on saatavilla. Avaa päivitykset Ohje-valikosta.";
            target["No compatible, verifiable portable package is available."] = "Yhteensopivaa, tarkistettavaa siirrettävää pakettia ei ole saatavilla.";
            target["No stable release is available."] = "Vakaita julkaisuja ei ole saatavilla.";
            target["No update was staged."] = "Päivitystä ei valmisteltu.";
            target["Not checked"] = "Ei tarkistettu";
            target["Not enough disk space for the portable update."] = "Levytila ei riitä siirrettävälle päivitykselle.";
            target["Open release notes"] = "Avaa julkaisutiedot";
            target["Portable download: {0:0.0} MiB."] = "Siirrettävän paketin koko: {0:0.0} MiB.";
            target["Release notes"] = "Julkaisutiedot";
            target["Save your session and finish any exports before staging an update."] = "Tallenna istunto ja viimeistele viennit ennen päivityksen valmistelua.";
            target["Staged without installing: {0}"] = "Valmisteltu asentamatta: {0}";
            target["The ZIP is not a compatible JVT portable package."] = "ZIP ei ole yhteensopiva siirrettävä JVT-paketti.";
            target["The download size does not match the release."] = "Latauksen koko ei vastaa julkaisua.";
            target["The download was cancelled or timed out."] = "Lataus peruttiin tai aikakatkaistiin.";
            target["The downloaded file did not match its SHA-256 checksum."] = "Ladattu tiedosto ei vastannut SHA-256-tarkistussummaa.";
            target["The installed build has no matching published release. Compare versions before staging."] = "Asennetulle koosteelle ei löydy vastaavaa julkaisua. Vertaa versioita ennen valmistelua.";
            target["The release checksums do not agree."] = "Julkaisun tarkistussummat eivät täsmää.";
            target["The update check was cancelled or timed out."] = "Päivitystarkistus peruttiin tai aikakatkaistiin.";
            target["The update download exceeded its expected size."] = "Päivityksen lataus ylitti odotetun koon.";
            target["This version is already staged. Existing files are not replaced."] = "Tämä versio on jo valmisteltu. Aiemmat tiedostot jätetään ennalleen.";
            target["To install, close JVT, extract into a new folder, and copy any portable settings and FFmpeg runtimes you want to keep. Leave saved sessions and outputs where they are. Keep the old folder to roll back."] = "Asenna sulkemalla JVT ja purkamalla paketti uuteen kansioon. Kopioi haluamasi siirrettävät asetukset ja FFmpeg-kirjastot. Jätä tallennetut istunnot ja viennit ennalleen. Säilytä vanha kansio palautusta varten.";
            target["Unknown build"] = "Tuntematon kooste";
            target["Update staging cannot use a linked folder."] = "Päivitysten valmistelukansio ei voi olla linkitetty.";
            target["You already have the latest stable version."] = "Käytössä on jo uusin vakaa versio.";
        }
    }
}
