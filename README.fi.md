# JVT: Pelivideoeditori Windowsille

[English guide](README.md) · [JVT:n sivusto](https://janicxz.github.io/JVT/fi/)

JVT:n oma lähdekoodi on avointa ja julkaistu **GNU GPL v3 -lisenssillä tai sen uudemmalla versiolla**. [Lisenssi ja julkaisua vastaava lähdekoodi](LICENSING.md) · [Ohjeet osallistumiseen](CONTRIBUTING.md). Kolmansien osapuolten osilla on omat lisenssinsä.

**Klipit jakoon. Takaisin peliin.**

Leikkaa pelitallenteista klippejä ja yhdistä eri tallenteiden parhaat palat yhdeksi koosteeksi. Discordin vientiesiasetukset auttavat pysymään kokorajoissa. Kaikki omalla koneella.

Kaveri käveli rotkoon. Se on klipin paikka, ei elokuvakoulun pääsykoe.

Valitse ensimmäisellä käynnistyksellä **Yksinkertainen** nopeaan leikkaamiseen tai **Edistynyt**, jos haluat enemmän muokkaustyökaluja. Voit vaihtaa tilaa yläpalkista menettämättä muokkauksia tai toistokohtaa. Erillisten ikkunoiden asetus ei muutu tilaa vaihdettaessa. Pudota valmiit tallenteet editoriin: ensimmäinen tuettu tallenne avautuu ja muut lisätään lähteiksi, ei vientijonoon. Edistyneessä tilassa voit vaihtaa tallennetta projektin lähdevalitsimesta.

Jos jono on tyhjä, merkitse tallenteesta lyhyempi alue ja valitse **Vie merkitty alue** (tai Ctrl+Enter). JVT vie alueen valitulla esiasetuksella lisäämättä leikettä jonoon. Kun jonossa on leikkeitä, pikavienti käyttää vientiin tai yhdistämiseen valittuja leikkeitä. Merkitsemätöntä tallennetta ei viedä automaattisesti.

Uusi asennus tarkistaa ensin toiston ja viennin työkalut. Valitse **Asenna FFmpeg** ja vahvista kerran. JVT lataa ja tarkistaa vain puuttuvat tai yhteensopimattomat osat. Jos asennus keskeytyy, voit jatkaa yrittämällä uudelleen. Kun toistokirjastot on asennettu ensimmäisellä käynnistyskerralla, viimeistele käyttöönotto tai ohita valinnaiset vaiheet. JVT käynnistyy uudelleen ja avaa tallenteen, jolla käynnistit sen. Kohdassa **Lisäasetukset ja offline-asennus** voit asentaa toisto- tai vientityökalut erikseen tai tarkistaa itse purkamasi tiedostot. Voit ohittaa valinnaiset vaiheet tai valita tallennussovellukset ja hyväksyä ehdotetut kansiot. Levyn haku käynnistyy vain, jos valitset levyn ja käynnistät haun itse. Valitse erikseen viimeaikaiset tallenteet, mediakirjaston indeksointi, kansioiden seuranta tai uusimman tallenteen lataus käynnistyksessä. Seuranta ei käynnistä automaattista vientiä. Avaa ohjattu käyttöönotto uudelleen **Ohje → Ohjattu käyttöönotto…**.

Avaa **Ohje → Pikaopas…**, jos haluat ohjeet FFmpeg-asennukseen ja ensimmäisen leikkeen tekoon ilman internetyhteyttä. **Ohje → Opastettu kierros…** korostaa editorin painikkeita vaihe kerrallaan. Kierroksen voi keskeyttää tai aloittaa alusta milloin vain. Se ei muokkaa tallenteita eikä käynnistä vientiä.

Edistyneessä tilassa voit vaihtaa tallennetta lähdevalitsimesta tai hakea sitä projektin mediasta. JVT muistaa aiemman tallenteen merkityn alueen ja toistokohdan saman istunnon aikana. Projektiviite ei ole vientijonon leike, eikä viitteen poistaminen poista tiedostoa.

Jos haluat viedä muun alueen muuttamatta jonoa, valitse **Tiedosto → Vie nykyinen merkitty alue**. **Tiedosto → Vie koko tallenne…** käyttää alkuperäistä kestoa ja valittua esiasetusta. JVT pyytää vahvistuksen, jos koko tallenne kestää vähintään kymmenen minuuttia.

## Aloita tästä

1. Lataa [Windows-asennusohjelma](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Setup.exe) tai [siirrettävä ZIP-paketti](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Portable.zip). Asennusohjelma ei vaadi järjestelmänvalvojan oikeuksia. Jos valitsit ZIPin, pura se kansioon, johon voit kirjoittaa tiedostoja.
2. Asenna FFmpeg alla olevan ohjeen mukaan ja käynnistä `JVTWpf.exe`.
3. Ota suomi käyttöön valitsemalla **View → Language → Suomi**. Tallenna mahdolliset keskeneräiset työt ja käynnistä JVT uudelleen. Voit palata englantiin samasta valikosta.
4. Vedä tallenne esikatseluun. Merkitse leikkeen alku näppäimellä **I** ja loppu näppäimellä **O**. Lisää leike jonoon näppäimellä **X**. Toista tarvittaessa.
5. Valitse vientiesiasetus ja vie leikkeet. **Ctrl+Enter** käynnistää pikaviennin nykyisillä asetuksilla. Voit yhdistää useita leikkeitä valitsemalla ne yhdistettäviksi jonossa.

**Päivitys ja asennuksen poisto:** Sulje JVT ennen päivitystä ja suorita uusi asennusohjelma samaan kansioon. Voit poistaa asennetun sovelluksen Windowsin **Asennetut sovellukset** -näkymästä. Asetukset, projektit, videot, viennit sekä ladatut FFmpeg-tiedostot säilyvät. Asennetun sovelluksen oletusvientikansio on **Videot → JVT**. Asennusohjelma ei ole allekirjoitettu, joten SmartScreen voi varoittaa siitä. Tarkista latauksen SHA-256 julkaisun `SHA256SUMS.txt`-tiedostosta.

## Mistä löydän toiminnot?

| Kun haluat… | Avaa |
| --- | --- |
| Avaa tallenne, siirry ajassa tai lisää leike | **Editori**. Yksinkertaisessa tilassa painikkeet ovat valmiiksi näkyvissä. |
| Järjestä, leikkaa, monista, jaa tai poista leike | **Näytä jono** ja leikkeen pikavalikko |
| Säädä rajausta, sommittelua, maskeja, tehosteita, ääntä tai animaatiota | **Edistynyt → Editori**, valitse leike ja avaa tarkastin **Näytä**-valikosta |
| Etsi projektin lähteitä tai selaa indeksoituja tallenteita | **Edistynyt → Media** tai **Kirjasto → Mediakirjasto** |
| Säädä esiasetusta, koodekkia, laatua, tiedostonimiä tai kokorajaa | Vientiesiasetuksen **Asetukset…** tai **Edistynyt → Asetukset** |
| Tarkista vientityöt tai jaa valmiita tiedostoja | **Edistynyt → Viennit**, vientijono tai vientihistoria |
| Tallenna tai palauta istunto tai linkitä puuttuva tallenne | **Tiedosto** |
| Vaihda kieltä, esikatseluasettelua tai pikanäppäimiä | **Näytä** ja **Asetukset** |
| Tarkista FFmpeg tai avaa pikaopas | **Ohje** |

JVT tallentaa keskeneräiset muokkaukset oletuksena paikallisesti. Käynnistyksen jälkeen **Palauta muokkaus** avaa tallenteen, rajausmerkit, pysäytetyn toistokohdan, jonon ja leikkeiden asetukset. **Ei nyt** säilyttää kopion kohdassa **Tiedosto → Palauta** ja keskeyttää automaattitallennuksen. Jos et halua automaattista palautuskopiota, poista **Tallenna palautuskopio automaattisesti** käytöstä muokkaustyökaluissa. Alkuperäinen video ja erikseen tallennettu istunto säilyvät ennallaan.

## Äänen mykistys tai piippaus valitulla alueella

Valitse edistyneessä näkymässä jonossa oleva leike, avaa **Äänimikseri**, valitse lähderaita ja avaa **Ajastetut äänipeitot**. Anna alku ja loppu sekunteina rajatun leikkeen alusta normaalinopeudella. Valitse mykistys tai piippaus ja ota mikserin asetukset käyttöön. Peitto säilyy samassa kohdassa alkuperäistä tallennetta, vaikka rajaat tai jaat leikettä tai muutat sen nopeutta. Tarkista peitto äänen esikatselussa tai renderöidyssä esikatselussa. Tavallinen toisto käyttää alkuperäistä ääntä. Toiminto ei tunnista arkaluontoista sisältöä automaattisesti eikä takaa anonymiteettiä. Kuuntele valmis vientitiedosto ennen jakamista.

## Valmiiden vientitiedostojen jakaminen

Pikaviennin jälkeen voit kopioida tai vetää uusimmat tiedostot toiseen sovellukseen suoraan vientiriviltä. Jos otat käyttöön asetuksen **Kopioi viety video leikepöydälle**, onnistunut pikavienti kopioi kaikki valmistuneet tiedostot automaattisesti. Asetus on oletuksena pois päältä eikä koske tausta- tai erävientejä tai keskeytyneitä vientejä.

Valitse **Viennin tulokset** -ikkunassa yksi tai useita tiedostoja Ctrl- tai Shift-näppäimellä. **Kopioi videotiedosto** tai **Ctrl+C** tulosluettelossa kopioi leikepöydälle Windowsin tiedostoluettelon lataamatta videoita muistiin. Voit myös vetää valitut tiedostot toiseen sovellukseen. Liittäminen ja pudottaminen toimivat vain sovelluksissa, jotka tukevat Windowsin tiedostomuotoista leikepöytää tai pudotusta. **Kopioi tiedostopolku** kopioi polun tekstinä, ja **Avaa kohdekansio** avaa tiedostot Resurssienhallinnassa.

JVT näyttää lyhyen ilmoituksen, kun itse käynnistämäsi vienti valmistuu, eikä avaa erillistä tulosikkunaa. Jos automaattinen kopiointi on käytössä, ilmoitus kertoo, onnistuiko kopiointi leikepöydälle. Ilmoitukset voi poistaa käytöstä kohdasta **Asetukset → Ilmoita, kun vienti valmistuu**. Valmiit tiedostot löytyvät edelleen vientihistoriasta. JVT näyttää ilmoitukset oletuksena Windowsin ilmoitusalueella ilman ääntä ja noudattaa Windowsin ilmoitusasetuksia. Jos haluat nähdä ilmoitukset muokkauksen aikana JVT-ikkunassa, poista **Asetukset → Käytä Windowsin ilmoituksia** käytöstä. Seurantakansion automaattisista vienneistä ei tule ilmoitusta.

## Työtila

Uudessa työtilassa video vie suurimman osan ikkunasta. Toistokohta ja toistopainikkeet ovat videon alla, ja pikavienti on edelleen näkyvissä alareunassa. Avaa leikkeet **Jono**-painikkeella, leikkeen asetukset **Näytä**-valikosta ja kohokohta-, istunto- ja rajaustoiminnot **Muokkaustyökalut**-painikkeella. Näytä-valikosta voit palauttaa oletusasettelun tai vaihtaa erillisiin ikkunoihin. JVT muistaa aiemmin tallennetun työtilan ja paneelikoot.

Valitse **Näytä → Irrota lähde-esikatselu…**, jos haluat siirtää videon toiselle näytölle. Erillinen ikkuna näyttää saman videon. Käytä pääikkunan säätimiä tai erillisen ikkunan pikanäppäimiä. **Palauta lähde-esikatselu**, Esc tai ikkunan sulkeminen palauttaa esikatselun. Koosteen esikatseluun vaihtaminen palauttaa lähde-esikatselun pääikkunaan.

## Toistoväli ja avainruudut

**Toista merkitty väli** toistaa lähde-esikatselussa leikkeen alku- ja loppumerkin välin. Tauolla voit tarkastella myös välin ulkopuolisia ruutuja. **Edellinen avainruutu** ja **Seuraava avainruutu** siirtävät toistokohtaa. Aikajanalla varmennetut avainruudut näkyvät violetteina vinoneliöinä. Jos tallenteessa on useita ääniraitoja, valitse aikajanalla aaltomuotona näytettävä raita. Valinta ei muuta viennin äänimiksausta.

**Kohdista avainruutuihin** on oletuksena pois päältä. Kun se on käytössä, JVT näyttää alku- tai loppumerkille sekä pyydetyn että käytetyn kohdan. Jos avainruutuja ei voitu tarkistaa, tarkat leikkaukset toimivat silti. **Tarkista pikavienti** tarkistaa lähteen ja aloituskohdan. JVT tarkistaa tuloksen ja yhdistettävien leikkeiden yhteensopivuuden vielä viennin aikana.

## Kuvakaappaus tallenteesta

Pysäytä tallenne ja valitse **Ruutu…**. Valitse alkuperäinen tai käsitelty leikeruutu. Käsitelty ruutu käyttää leikkeen rajausta ja tehosteita, ja toistokohdan on oltava merkityn leikkeen sisällä. Kopioi kuva leikepöydälle tai tallenna PNG-tiedostoksi. Alkuperäinen tallenne ja toistokohta eivät muutu.

## Tietosuojamaskit

Avaa **Tehosteet… → Tietosuojamaskit…**. Lisää ja siirrä maski, muuta sen kokoa ja valitse alku- ja loppuaika nopeuden muutoksen jälkeen. Maski kohdistuu rajauksen ja reunusten jälkeen näkyvään kuvaan. Peittävä maski sopii piilotettaville yksityiskohdille; sumennus tai pikselöinti ei takaa anonymiteettiä. Tarkista koko vientitiedosto ennen jakamista.

## Zoomaus ja panorointi

Avaa **Tehosteet… → Zoomaus ja panorointi…**. Yksi avainruutu säilyttää rajauksen, useammalla saat aikaan liikkeen. Avainruutujen ajat lasketaan nopeuden muutoksen jälkeen. JVT ei muuta alkuperäistä tallennetta.

## Renderöity esikatselu

Valitse leike jonosta ja avaa **Renderöity esikatselu…**. Voit tarkistaa lyhyen osan leikkeestä tai leikkauksen seuraavaan leikkeeseen. Esikatselu käyttää viennin tehosteita ja äänimiksausta. Pikakopiointia ja tiedostokokorajaa ei esikatsella, eikä lähdetiedostoja tai leikejonoa muuteta.

## Tehostepino

Valitse leike ja avaa **Tehosteet…**. Lisää kirkkaus, kontrasti, värikylläisyys, harmaasävy, terävöitys, sumennus tai vinjetti kohdasta **Tehostepino**. Valittavana ovat käytössä olevan FFmpeg-version tukemat tehosteet. Vaihda järjestystä painikkeilla **Siirrä ylös** ja **Siirrä alas**, säädä voimakkuutta tai poista valinta **Tehoste käytössä**, jos haluat ohittaa tehosteen poistamatta sitä.

Pino suoritetaan ylhäältä alas leikkauksen, nopeuden, rajauksen ja sommittelun jälkeen. Häivytykset, teksti ja yksityisyyssuojat tehdään pinon jälkeen. **Renderöi ruutu** näyttää tehosteet samalla tavalla kuin viennissä. Tavallinen pysäytyskuva ei näytä pinoa. Käytössä olevat tehosteet vaativat uudelleenkoodausta, mutta pelkkä ohitettu pino ei estä pikakopiointia.

## Esikatselun välitystiedostot

Valitse **Asetukset → Toiston suorituskyky** ja määritä tarkkuus, laatu, välimuistikansio ja enimmäiskoko. Luo nykyisestä tallenteesta välitystiedosto ja valitse **Käytä välitystiedostoa**. Alkuperäiseen tallenteeseen voi palata milloin tahansa. Välimuistin tyhjennys ei poista alkuperäisiä tallenteita.

Välitystiedosto vaikuttaa vain lähteen esikatseluun. JVT tarkistaa aikaleimat, keston ja siirtymisen kahdessa kohdassa. Jos tarkistus epäonnistuu, käytä alkuperäistä tallennetta. Vienti ja tallennetut istunnot käyttävät aina alkuperäistä tallennetta.

## FFmpeg

Windows x64: **Lataa ja asenna koodaustyökalut** hakee puuttuvat erilliset FFmpeg- ja FFprobe-työkalut suoraan Gyan.deviltä vasta vahvistuksen jälkeen. JVT tarkistaa paketin ja testaa työkalut ennen asennusta. Toimiva paketti säilyy ennallaan. **Lataa ja asenna toistokirjastot** hakee tarvittaessa tarkistetut Flyleafin FFmpeg-toistokirjastot (Windows x64, LGPL). JVT testaa kirjastot erillisessä prosessissa ennen asennusta. Käynnistä JVT asennuksen jälkeen uudelleen. Asennus käsin ja ilman verkkoyhteyttä on edelleen mahdollinen.


FFmpeg-tiedostoja ei toimiteta Windows-paketissa. JVT käyttää kahta erillistä osaa:

- `ffmpeg/playback-flyleaf-x64/`: kopioi seitsemän yhteensopivaa **64-bittistä FFmpeg 9 -DLL-tiedostoa** [Flyleaf 3.11.3 -paketin](https://github.com/SuRGeoNix/Flyleaf/releases/tag/v3.11.3) `FFmpeg`-kansiosta. Paketin SHA-256 on `1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18`. Älä kopioi Flyleaf-soitinta, lisäosia tai vanhoja 32-bittisiä kirjastoja.
- `ffmpeg/encoder/`: erilliset `ffmpeg.exe` ja `ffprobe.exe` samasta 64-bittisestä Windows-paketista, joka sisältää `libx264`:n. Voit asentaa varmennetun työkalupaketin myös asennusavustajasta.

JVT vaatii 64-bittisen Windowsin. .NET 10 sisältyy ZIP-pakettiin. Kun esikatselukirjastot ovat paikallaan, käynnistä `JVTWpf.exe` normaalisti. Päivittäessäsi pura uusi paketti omaan kansioonsa. Voit kopioida `settings`- ja `videos`-kansiot vanhasta asennuksesta, mutta älä kopioi vanhoja esikatselukirjastoja.

[Muut toiminnot ja tarkemmat ohjeet englanniksi](README.md).


## Leikkeen jakaminen, alueen poistaminen ja monistaminen

Valitse leike jonosta ja avaa **Muokkaa leikettä…** jonon yläpuolelta, aikajanalta tai leikkeen pikavalikosta. **Jaa toistokohdasta** jakaa leikkeen, kun lähteen toistokohta on leikkeen rajojen välissä. **Poista alue ja sulje väli** poistaa lähdeaikoina annetun alueen jonosta: keskeltä poistettaessa molemmat reunat jäävät peräkkäin, ja koko alueen poisto poistaa leikkeen jonosta. **Monista leike** tekee erikseen muokattavan kopion. Uusille leikkeille valitaan vapaat MP4-nimet.

Toiminnot eivät muuta alkuperäistä tallennetta ja ne voi kumota yksi kerrallaan. Rajaus, äänimiksaus ja nopeus säilyvät. Ajoitettu teksti sovitetaan uuteen aikaväliin. Häivytyksistä säilyvät vain jäljelle jäävät osat, jotka alkavat tai päättyvät nollaan uudessa reunassa.

### FFmpegin asennusavustaja

Avaa **Ohje → FFmpegin asennus ja korjaus…** nähdäksesi esikatselukirjastojen, ffmpeg.exe:n ja ffprobe.exe:n tilan. Avustaja voi tarkistaa puretun paikallisen kansion ajamatta sen ohjelmia. Jos asennat käsin, tarkista paketin lähde ja tarkistussummat ja varmuuskopioi vanhat tiedostot ennen kopiointia. Käynnistä JVT uudelleen DLL-muutosten jälkeen.

## Vientihistoria

Avaa **Kirjasto → Vientihistoria**. Etsi aiempia vientejä nimellä tai polulla, rajaa luetteloa tilan tai päivämäärän mukaan ja lajittele napsauttamalla sarakeotsikkoa. Voit avata tiedoston Windowsin oletussovelluksessa, kopioida tiedoston tai polun tai avata kansion. Puuttuvat tiedostot merkitään luetteloon. Myös keskeytyneen viennin valmiit tiedostot näkyvät.

JVT pitää paikallisissa asetuksissa enintään 500 uusinta merkintää. Lähdetiedostoista tallennetaan vain lukumäärä, ei nimiä tai polkuja. Historiasta poistaminen ei poista mediatiedostoja.

## Mediakirjasto

Avaa **Kirjasto → Mediakirjasto**. Vientitiedostot näkyvät automaattisesti ja muut tallennekansiot vain, jos lisäät ne itse. Hae nimistä ja tunnisteista, merkitse suosikkeja ja rajaa luetteloa päivämäärän tai keston mukaan. **Lue kestot** hakee keston myös muille kuin parhaillaan näkyville tallenteille.

Samankokoiset tiedostot ovat vain kopioehdokkaita. **Tarkista kaksoiskappaleet** vertaa koko tiedoston SHA-256-tarkisteita ja merkitsee täsmäävän sisällön erikseen. Tallenna tiedoston tarkiste ennen siirtoa, jotta voit linkittää puuttuvan merkinnän uudelleen ja säilyttää sen tunnisteet ja suosikkitilan. Piilottaminen tai lähdekansion poistaminen luettelosta ei poista mediatiedostoja.

## Leikkeiden ominaisuuksien kopiointi

Valitse yksi leike ja valitse pikavalikosta **Kopioi ominaisuudet**. Valitse kohdeleikkeet Ctrl- tai Shift-näppäimellä ja avaa **Ominaisuudet…**. Voit valita, mitkä ominaisuudet kopioidaan, tai tallentaa nimettyjä tehoste-esiasetuksia. Yksi kumoaminen palauttaa kaikkien kohdeleikkeiden asetukset.

## Leikkeiden äänekkyyden tasaus

Avaa **Analysoi äänekkyys…** leikkeen tiedoista tai äänimikseristä. **Analysoi jonon äänekkyys…** mittaa kaikki vietäviksi tai yhdistettäviksi merkityt leikkeet. Kun teet koostetta, merkitse siihen tulevat leikkeet yhdistettäviksi ja valitse vientiasetusten vierestä **Tasaa koosteen äänenvoimakkuus…**. Tarkista arvioidut äänekkyydet ennen säädön hyväksymistä. Oletusarvot ovat −16 LUFS ja −1 dBTP. Äänettömät ja hyvin lyhyet leikkeet jäävät ennalleen. Jos leikkeessä on erillisiä vientiraitoja, yhdistä ne ensin äänimikserissä. Valitse tavoite (−30…−10 LUFS) ja huippuraja (−9…−1 dBTP). Tarkista mittaukset ja ehdotettu vahvistus ennen hyväksymistä. Analyysin voi peruuttaa ja vahvistuksen kumota tai poistaa.

JVT mittaa vietävän miksauksen leikkausväliltä häivytysten ja nopeuden muutoksen jälkeen. Se jättää AAC-koodaukselle 1,5 dB varaa ja tarkistaa koodatun leikkeen ennen julkaisua. Hiljaisesta tai alle 0,4 sekunnin leikkeestä ei välttämättä saada tulosta. Vahvistus ei muuta lähdetiedostoa, mutta edellyttää uudelleenkoodausta. Analysoi uudelleen, jos tallenne, leikkausväli tai ääniasetukset muuttuvat.


## Leikejonon kuvasarja

Valitse leikejonon yläpuolelta **Kuvasarja**, niin leikkeet näkyvät pikkukuvakortteina. Kortissa näkyvät järjestys, muokattu kesto sekä vienti- ja yhdistämismerkinnät. Voit vaihtaa järjestystä vetämällä tai näppäimillä **Alt+← / →**. Avaa leikkeen muokkaus Enterillä, kaksoisnapsauttamalla tai pikavalikosta.

Kestopalkki huomioi nopeusmuutokset. Napsauta palkkia siirtyäksesi vastaavaan kohtaan lähdetallenteessa tai koosteen esikatselussa. **Leikeluettelo** palauttaa taulukon. Näkymä tallentuu ja toimii sekä yhdessä työtilassa että erillisissä ikkunoissa.

### Pikanäppäimet

Valitse **Asetukset → Pikanäppäimet…**. Näet valitun profiilin pikanäppäimet
ennen tallentamista ja voit muokata niitä. **JVT** on oletusprofiili, joka
säilyttää aiemmat näppäinvalinnat. **Premiere-tyylinen** profiili säilyttää
välilyönnin, I/O:n ja vasemman/oikean nuolinäppäimen toistoa, merkintää ja
ruuduttaista siirtymistä varten. Shift+I/O siirtää merkittyyn alkuun tai loppuun,
ja Ctrl+Shift+Z tekee perutun toiminnon uudelleen. Sekunnin siirtymät, leikkeiden
jonotus ja vienti toimivat kuten JVT:ssä, eivät kuten Premieressä. Profiilien
muutokset tallennetaan erikseen. Palauta valitun profiilin alkuperäiset
näppäimet painikkeella **Palauta profiilin oletukset**. Tekstikenttien ja
valikoiden tavalliset näppäimet säilyvät ennallaan.

## Laatuperusteinen koodaus

Vientiasetuksissa voit valita **Laatuperusteinen koodaus** kiinteän bittinopeuden sijaan. Pienempi arvo tuottaa yleensä tarkemman ja suuremman tiedoston. Asteikko riippuu valitusta koodaimesta: CRF (libx264/libx265), CQ (NVENC), QP (AMF) tai ICQ (Quick Sync). Jos käytössä on kokoraja, se ohittaa laatutavoitteen ja JVT tarkistaa valmiin tiedoston koon. Nopea virtakopiointi säilyttää lähteen laadun.

## HEVC- ja AV1-vienti

H.264 säilyy oletusvalintana jakamista varten. HEVC- ja AV1-viennissä voi käyttää testattua NVIDIA-, AMD- tai Intel-laitteistokoodainta tai ohjelmistokoodausta. Jos laitteistokoodaus epäonnistuu, sallittu varakoodaus käyttää samaa koodekkia. Tulostiedosto on MP4, ja kokoraja tarkistetaan viennin jälkeen. Vanhemmat soittimet ja nykyinen JVT:n esikatselu eivät välttämättä toista kaikkia HEVC- tai AV1-tallenteita.

## Erävienti

Valitse vientiesiasetuksen vierestä **WebM (.webm)**, jos haluat viedä yksittäisen leikkeen, koko tallenteen tai koosteen WebM-tiedostoksi. WebM on valittavissa myös eräviennissä. Vienti käyttää ohjelmistokoodausta (VP9 ja Opus) ja vaatii FFmpeg-versiolta WebM-paketoinnin sekä `libvpx-vp9`- ja `libopus`-koodaimet. WebM-viennissä ei voi käyttää kokorajaa tai pikakopiointia. Valitse MP4, jos tarvitset Discordin kokorajan.

Valitse tallenteet viimeisimpien tallenteiden luettelosta ja avaa **Erävienti…**. Leikejonosta voit viedä valitun leikkeen useassa muodossa valitsemalla **Useita tiedostomuotoja…**. MP4 käyttää valittua vientiesiasetusta, ja GIF- ja WebP-animaatioilla on omat asetuksensa. Tiedostot nimetään yksilöllisesti, eikä aiempia vientejä korvata.

## Tallennekansioiden seuranta

Avaa **Automaatio → Seurantasäännöt…**. Valitse paikallinen lähdekansio, tiedostonimikaava ja toiminto: lisää koko tallenne leikejonoon, paketoi MP4:ksi ilman uudelleenkoodausta tai muunna esiasetuksella. Tee koeajo ennen säännön käyttöönottoa. Aloita seuranta erikseen. JVT käsittelee vain valmiita tallenteita, ohittaa vientikansiot eikä korvaa olemassa olevia tiedostoja.

Voit keskeyttää uusien tallenteiden seurannan tai peruuttaa myös automaattiset viennit. Manuaalisia vientejä ei peruuteta. Seurantaloki estää toistot käynnistysten välillä, ja keskeytyneen viennin voi yrittää uudelleen erikseen.

### Päivitysten tarkistus

Valitse **Ohje → Tarkista päivitykset…**. Käynnistyksen automaattinen tarkistus on oletuksena pois päältä. JVT voi ladata ja tarkistaa siirrettävän ZIP-paketin erilliseen kansioon, mutta se ei pura, suorita tai asenna sitä. Sulje JVT ja pura paketti uuteen kansioon. Säilytä vanha kansio palautusta varten.

<sub>JVT on itsenäinen projekti. Se ei ole sidoksissa Discord Inc. -yhtiöön, eikä yhtiö ole hyväksynyt tai suositellut sitä. Discord ja Discord Nitro mainitaan vain kuvaamaan käyttöä ja yhteensopivuutta.</sub>
