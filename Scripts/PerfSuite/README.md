# Ytelsessuite

> ## ⛔ Ikke kjør `Run.ps1` uten at det er avtalt
>
> **Til agenter og automatikk:** `Run.ps1` skal ikke startes uten at brukeren
> eksplisitt har bedt om det. En kjøring tar fra titalls minutter til flere timer,
> sender tusenvis av spørringer og legger merkbar last på databasen.
>
> Skal du bare undersøke hva suiten dekker, bruk `Run.ps1 -ListOnly` — den gjør
> ingen målinger. `Compare.ps1` leser bare CSV-filer, og `Test-Matrix.ps1` er en
> selvtest av matrisen — begge er også trygge.
>
> `-ListOnly` krever at `fixtures.json` allerede finnes, siden testdataene må
> hentes fra API-et én gang. Før den første kjøringen er `Test-Matrix.ps1` det
> som viser matrisens form og størrelse.
>
> For raske, avgrensede målinger finnes `Scripts/PerfTestListView.ps1` og
> `Scripts/PerfTestAreaCounts.ps1`.

## Hva den er til

To ting:

1. **Finne trege filterkombinasjoner** — ikke bare de enkeltfiltrene vi allerede
   mistenker. Vi har 17 filterdimensjoner i `IObservationFilter`, som gir 136 par
   og over 600 tripler. De eldre skriptene dekket rundt åtte kombinasjoner,
   håndplukket, så de kunne bare bekrefte det vi allerede trodde.
2. **Oppdage regresjoner.** Resultatene lagres per kjøring, og `Compare.ps1`
   stiller to kjøringer mot hverandre.

## Filer

| Fil | Rolle |
|---|---|
| `Run.ps1` | Selve suiten. **Kjøres kun manuelt, på eksplisitt beskjed.** |
| `Compare.ps1` | Sammenligner to resultatfiler. Rører ikke API-et. |
| `Test-Matrix.ps1` | Selvtest av matrisegenereringen. Rører verken API eller database. |
| `PerfLib.psm1` | Delt bibliotek: API-kall, måling, sammenligning, analyse. |
| `Fixtures.ps1` | Oppdagelse og lagring av testdata. |
| `Cases.ps1` | Genererer testmatrisen. |
| `Kartverket.ps1` | Stubbe for Kartverkets Eiendom API, brukt av matrikkelcasene. |
| `Record-Kartverket.ps1` | Tar opp Kartverkets svar til stubben. Rører verken API eller database. |
| `Kartverket/` | Opptakene stubben svarer med, ett per matrikkelnummer. |

Generert data ligger **utenfor arbeidstreet**, i `PerfTestResults/` ved siden av
sjekkutene:

| Fil | Rolle |
|---|---|
| `PerfTestResults/fixtures.json` | Frosne testdata. Ankeret for all sammenligning. |
| `PerfTestResults/results/*.csv` | Måleresultater, én fil per kjøring. |

## Hvorfor måledata ligger utenfor repoet

Lagt under `Scripts/PerfSuite/` får hvert arbeidstre sitt eget sett, og to ting
går i stykker:

- **Historikken splittes.** `Compare.ps1` tar uten argumenter de to nyeste filene
  i `results/`, og ser da bare det treet man står i.
- **Testdataene slutter å være frosne** — og det er den alvorlige. Et nytt
  arbeidstre uten `fixtures.json` oppdager testdata på nytt mot dagens data.
  Case-nøkkelen er den samme, men filteret bak den er et annet, og
  sammenligningen måler noe annet enn den tror. Det skjedde 07.10.2026:
  `fylke:mange` gikk fra sju til åtte fylker uten at noe varslet.

Mappen utledes slik, i rekkefølge:

1. `-DataDir <sti>` på `Run.ps1` / `Compare.ps1`
2. `$env:ARTSKART3_PERF_DATA`
3. Utledet fra git: `git rev-parse --git-common-dir` peker på **hovedsjekkutens**
   `.git` fra ethvert arbeidstre, så søsken-mappen `PerfTestResults` blir den
   samme uansett hvilket tre man står i — uten hardkodet sti.

### Kjøringer må merkes med database

`Run.ps1 -Target <databasenavn>` skrives til CSV-en sammen med `BaseUrl`. Suiten
snakker bare med API-et og kan ikke vite hvilken database som ligger bak, så den
må fortelles. Når resultatene fra alle arbeidstrer havner i samme mappe, er det
dette som hindrer at en kjøring mot én database stille sammenlignes med en mot en
annen. Standardverdien er `Artskart3IndexProdLikeTestMigrations`.

## Kom i gang

API-et må kjøre mot en database med produksjonslignende datamengder — en tom
database gir misvisende tall. Vi bruker `Artskart3IndexProdLikeTestMigrations`:

```json
"ConnectionStrings:DefaultConnection": "data source=localhost;initial catalog=Artskart3IndexProdLikeTestMigrations;Integrated Security=true;MultipleActiveResultSets=True;TrustServerCertificate=True"
```

API-et må også startes mot Kartverket-stubben, ellers stopper kjøringen før den
måler noe. Se [Matrikkelenheter og Kartverket-stubben](#matrikkelenheter-og-kartverket-stubben).

Databasen må dessuten ha `HistoricalAreaLocation` bygget med
`Scripts/BuildHistoricalAreaLocations.sql`. Se [Historiske områder](#historiske-områder).

```powershell
# Se hva matrisen dekker uten å måle noe
./Scripts/PerfSuite/Run.ps1 -ListOnly

# Første ekte kjøring. Bygger PerfTestResults/fixtures.json underveis.
./Scripts/PerfSuite/Run.ps1 -Level Standard

# Senere: sammenlign mot forrige
./Scripts/PerfSuite/Run.ps1 -Level Standard -Compare <PerfTestResults>/results/<forrige>.csv

# Eller sammenlign to eksisterende filer uten å kjøre noe
./Scripts/PerfSuite/Compare.ps1
```

## Nivåer

Nivåene er en trapp, tenkt brukt slik: **`Quick`** for en kjapp bekreftelse på at
en ytelsesendring virker, **`Standard`** hvis det ser bra ut, **`Full`** når noe
skal dokumenteres eller en baselinje settes.

| `-Level` | Innhold | Målinger | Tid |
|---|---|---|---|
| `Quick` | Enkeltfiltre + oppslag. 6 lokasjonsutsnitt, ett fra hvert tetthetsnivå, med 6 faste filtre | 383 | **1 min** |
| `Standard` | + alle dimensjonspar på tunge nivåer, 60 tripler, 30 kvadrupler, brukerreiser. Alle 16 lokasjonsutsnitt; `oslo` får hele `enkelt`-laget, resten de 10 faste | 1 802 | **5 min** |
| `Full` | + par også på lette nivåer, 300 tripler, 120 kvadrupler. `oslo` får hele matrisen | 9 087 | **31 min** |

`Quick` er målt 22.10.2026 og `Full` 28.10.2026, mot
`Artskart3IndexProdLikeTestMigrations` med begge tellebufferne nybygget og
`LocationCount` i matrisen. `Full` brukte 16 316 kall.

Antallet målinger over ett sekund er ikke ett fast tall, og skal ikke leses som
ett. Tre `Full`-kjøringer ga 234, 225 og 216 — de to siste av identisk kode —
mens p99 lå på 1 568, 1 514 og 1 552 ms og summen av varm tid på 961, 937 og
957 sekunder. Spennet er støy, ikke utvikling. Se «Støygulvet» nedenfor.

`Standard`-raden står fortsatt med tallene fra 07.10.2026 — det nivået er ikke
kjørt siden. Matrisen har vokst i mellomtiden, så anslaget er for lavt: `Quick` gikk
fra 359 til 383 målinger og `Full` fra 7 535 til 9 087 da artsbestemmelse og
opprinnelse ble egne dimensjoner. Veksten er i matrisen, ikke i suiten.

Tidligere utgaver av denne tabellen anslo `Full` til ~2,6 timer. Avviket er ikke
forklart her: mellom de to kjøringene kom denormaliserte filterkolonner, LocationId
på indekstabellen, begge bufferne og den indeksbaserte lokasjonsstien — å tilskrive
forbedringen én av dem ville vært gjetning. Tallene over er målt, årsaken er ikke.

### Måletallene avhenger av fixtures.json — ikke bruk Test-Matrix-tallene her

`Test-Matrix.ps1` bygger matrisen med SYNTETISKE fixtures og rapporterer færre
målinger enn en ekte kjøring. For Quick: 218 mot 383 ekte. Forskjellen er
nivåene — ekte fixtures ga 92 nivåer over 17 dimensjoner, de syntetiske gir
færre, og hvert nivå er et case.

Tabellen over skal derfor fylles fra en EKTE kjøring («N maalinger skrevet til
...»), ikke fra `Test-Matrix.ps1`. Den er til for å verifisere at matrisen henger
sammen, ikke for å forutsi størrelsen.

Er du usikker på hvor lang tid det tar hos deg, start med
`-Level Full -TimeBudgetMinutes 30`. Suiten stopper pent når budsjettet er brukt
opp, og resultatene er allerede skrevet til disk.

## Hvordan matrisen bygges

**En dimensjon** er ett filterfelt (kommune, takson, periode …).
**Et nivå** er én konkret verdi for den dimensjonen, med en rolle:

- `tung` — lav selektivitet, mange treff
- `lett` — høy selektivitet, få treff
- `annen` — varianter vi vil dekke, men ikke bruke i parkombinasjonene

Begge ytterpunktene trengs. Områdetellingene er tregest for **tunge** filtre, der
det er mye å aggregere. Listevisningen er tregest for **lette**, fordi `TOP` må
lese langt ned i klyngeindeksen før den er fylt. Måler man bare det ene nivået,
ser man bare halvparten av problemene.

Listene med «Velg alle» i sidebaren — taksongruppe, funntype, atferd og kategori
per kategoritype — har to `annen`-nivåer i tillegg: `<dimensjon>:alle` med hele
lista, og `<dimensjon>:alle-uten-tyngste` med alt unntatt det tyngste elementet.
Kategori får ett par per type, for eksempel `kategori:alle-roedliste`, og
`reise:roedlista-uten-tyngste` kombinerer det vanligste valget — alle, så én
fjernet — med kommune og periode. Nivåene oppdages fra
Lookup som de andre, så de finnes først etter `-RefreshFixtures`.

Casene genereres i lag som kjøres i rekkefølge, slik at en avbrutt kjøring
fortsatt er brukbar:

| Lag | Innhold |
|---|---|
| `enkelt` | Hvert nivå av hver dimensjon alene, pluss referansen uten filter |
| `par` | Alle dimensjonspar |
| `trippel` | Deterministisk utvalg av tre dimensjoner |
| `kvadruppel` | Deterministisk utvalg av fire |
| `reise` | Håndplukkede, realistiske brukerflyter med 3–8 filtre |
| `matrikkel` | Matrikkelenheter, alene og med utvalgte filtre. Se under |
| `historisk` | Historiske fylker og kommuner, alene og med utvalgte filtre. Se under |
| `egendefinert` | Polygoner tegnet i kartet, alene og med utvalgte filtre. Se under |
| `skjult` | Kun skjulte og alle funn, alene og med utvalgte filtre. Se under |
| `sjelden` | To vanlige verdier som nesten aldri forekommer sammen, som fugler + SE. Se under |
| `oppslag` | Typeahead-endepunktene, som ikke tar filterkropp |
| `fasett` | Tallene i filterpanelet (`FacetCounts`). Kjøres sist, og bare mot det endepunktet. Se under |
| `statistikk` | Tabellene i statistikkfanen (`Statistics/Overview` og `Statistics/Species`). Kjøres etter `fasett`, og bare mot de endepunktene. Se under |

Utenom `oppslag`, `fasett` og `statistikk` kjøres hver case mot flere endepunkter (`Observation` og `ObservationImages`
side 1 og side 50, `AreaCounts` z1/z2, `LocationCount`, og `Locations` og `LocationPolygons` med 16
kartutsnitt).
Et endepunkt kan snevre inn hvilke case det gjelder for, med `Layers` eller
`CaseKeys` — se `Test-PerfEndpointRunsCase`. `AreaMarkers` bruker det til å kjøre
bare for referansen uten filter; lokasjonsutsnittene til å slippe å gjenta hele
filtermatrisen 16 ganger.

`LocationCount` kjøres uten kartutsnitt, i motsetning til `Locations`. Det er
ikke en forglemmelse: frontend kaller endepunktet uten envelope, så spørringen er
en `GROUP BY LocationId` over hele landet. `Test-Matrix.ps1` håndhever det.

Lagene deler seg også etter hvilken kodesti de treffer. Målt på `Full`:

| Sti | Case |
|---|---|
| Områdebuffer (1–2 bufrbare filtre) | 220 |
| Database — blokkert filter | 419 |
| Database — tre eller flere filtre | 142 |

«Blokkert» betyr at filteret ikke kan besvares fra områdebufferen uansett hvor få
filtre som er satt. Det gjelder `kommune`, `fylke`, `havomraade`, `katalognr` og
takson under ordensnivå. Den største databasegruppen er altså ikke triplene, men
blokkerte filtre på ett og to nivå.

## Hvorfor testdataene er frosset

Suiten skal svare på «ble noe tregere siden sist». Da må casene være de samme
mellom kjøringer. Slår vi opp «tyngste institusjon» på nytt hver gang, kan den
bytte identitet når data vokser, og sammenligningen måler noe helt annet enn den
tror.

Derfor skrives det oppdagede utvalget til `fixtures.json` og gjenbrukes.
`-RefreshFixtures` bygger dem på nytt — gjør det sjelden, og forkast gjerne gamle
baselinjer samtidig.

Av samme grunn er utvalget av tripler deterministisk (`-Seed`). Endrer du seeden,
endrer du matrisen, og sammenligningen mot gamle kjøringer mister de casene som
falt ut.

## AreaCounts og AreaMarkers

`AreaCounts` er metrikken for tellestien. Den kjører samme
`FilterAndComputeCounts` som `AreaMarkers`, men uten geometri — altså uten
polygonlasting, WKT-konvertering og 21 MB serialisering oppå det vi vil måle.

Endepunktet har fem minutters minnecache per filter i `SearchService`, så bare
**første** kall per filter måler databasen. Derfor kjører suiten det med
`Runs = 1`. Hvert case har sitt eget filter, så første kall er alltid kaldt, og
`Measure-PerfRequest` faller tilbake til den kalde tiden når det ikke finnes varme
kjøringer. Både `ColdMs` og `WarmMs` blir dermed det kalde tallet, og `Compare.ps1`
sammenligner riktig uten særbehandling.

`AreaMarkers` kjøres **bare ufiltrert**. Frontend henter det nøyaktig to ganger per
sidelast, ett kall per zoomnivå (`prefetchAreaGeometries`), og legger geometrien i
en klientside cache som aldri tømmes. Alle senere filterendringer går til
`AreaCounts`. Filtrert `AreaMarkers` forekommer ikke, og 1012 slike målinger ble
fjernet fra suiten.

## Lokasjonsutsnittene

Frontend henter lokasjoner først fra OpenLayers-zoom 11 (`ZoomConfig`,
`ApiZoomLevel.LocationPoints`), der utsnittet er høyst **185 × 103 km**, målt i
kartet.

Unntaket er direkte klustering (`DIRECT_CLUSTER_MAX_LOCATIONS` i
`map.component.ts`). Gir filteret høyst 10 000 lokasjoner etter `LocationCount`,
viser kartet lokasjonene på alle zoomnivåer og henter dem med hele kartutsnittet,
også hele landet. Den kallformen dekkes av gruppen `direkte`, se under.

De gamle utsnittene lå over det taket: `norge` var 1200 × 1510 km og `trondelag`
200 × 200 km. Verre var at områdefixturene ikke lå i nærheten av `oslo`-utsnittet
på 40 km — Farsund, Trøndelag, Nordland og Troms ga alle **null** lokasjoner der.
419 av 777 oslo-case målte altså et tomt svar, og `fylke:tung` brukte 2005 ms på
å returnere ingenting.

18 utsnitt i tre grupper:

Tallene er hvor mange lokasjoner som **finnes** i utsnittet, ikke hvor mange
endepunktet returnerer. `MaxResults` er 100 000, så alt over det kuttes.

| Gruppe | Utsnitt | Lokasjoner | Returnerer |
|---|---|---|---|
| store, zoom 11-takstørrelse (185 × 103 km) | `oslo` | 967 649 | 100 000 |
| | `trondheim` | 274 481 | 100 000 |
| | `trollheimen` (148 × 83 km) | 158 550 | 100 000 |
| store, under `MaxResults` (80 × 80 km) | `kristiansand` | 90 278 | 90 278 |
| stige ~50 000 | `telemark50k`, `innlandet50k`, `ostfold50k` | 45–50 000 | alt |
| stige ~10 000 | `salten10k`, `ostfold10k`, `valdres10k` | ~10 000 | alt |
| stige ~1 000 | `gudbrand1k`, `varanger1k`, `agder1k` | ~1 000 | alt |
| stige ~100 | `mjosa100`, `namdal100`, `telemark100` | ~100 | alt |
| direkte | `direkte-norge` (3 161 × 2 479 km), `direkte-landsdel` (300 × 300 km) | alle | bare selektive filtre |

`kristiansand` er det eneste store utsnittet som ikke kuttes. De tre andre
returnerer 100 000 rader uansett hvor mange lokasjoner de inneholder, så
forskjellen mellom dem er aggregeringsarbeid, ikke svarstørrelse. Uten et stort
utsnitt under taket ville vi aldri målt tilfellet der `TOP`-en må rangere alle
gruppene i stedet for bare å kutte — og en endring i `MaxResults` ville vist seg
først der.

Alle er disjunkte, så ingen måling kan lese data en tidligere måling nettopp
varmet opp. Eneste unntak er `trollheimen`/`trondheim`, som overlapper fordi
begge er hentet rett fra kartet.

Utsnittene er ikke likeverdige. 16 utsnitt × 2 endepunkter × 777 case ville gitt
24 864 målinger — over fire ganger hele kjøringen, for to endepunkter. Derfor har
hvert utsnitt en rolle, og rollen endrer seg med nivået. Tallene er case per
endepunkt; ganger to, siden `Locations` og `LocationPolygons` kjører likt.

| Utsnitt | Lokasjoner | `Quick` | `Standard` | `Full` |
|---|---|---|---|---|
| `oslo` | 967 649 | 6 faste | `enkelt` (93) | alle (777) |
| `trondheim` | 274 481 | — | 10 faste | `enkelt` + `par` (349) |
| `trollheimen` | 158 550 | — | 10 faste | `enkelt` (93) |
| `kristiansand` | 90 278 | 6 faste | 10 faste | `enkelt` (93) |
| `telemark50k` | 49 939 | 6 faste | 10 faste | 10 faste |
| `innlandet50k`, `ostfold50k` | ~46 000 | — | 10 faste | 10 faste |
| `salten10k` | 10 046 | 6 faste | 10 faste | 10 faste |
| `ostfold10k`, `valdres10k` | ~10 000 | — | 10 faste | 10 faste |
| `gudbrand1k` | 1 001 | 6 faste | 10 faste | 10 faste |
| `varanger1k`, `agder1k` | 1 000 | — | 10 faste | 10 faste |
| `mjosa100` | 101 | 6 faste | 10 faste | 10 faste |
| `namdal100`, `telemark100` | 100 | — | 10 faste | 10 faste |
| `direkte-norge` | alle | 2 faste | 14 direkte | 14 direkte |
| `direkte-landsdel` | alle | — | 14 direkte | 14 direkte |

`direkte-norge` er utsnittet kartet sendte på fylkesnivå. De 14 casene er filtrene
kartet viser i direkte klustering (`Get-PerfDirectClusterCaseKeys` i `Cases.ps1`):
de fem sjeldne parene og ni selektive enkeltfiltre, alle med høyst 10 000
lokasjoner målt 09.12.2026. Bredere filtre hentes aldri med så store utsnitt, og
`Test-Matrix.ps1` feiler hvis et stort utsnitt kjører et case utenfor lista. Med et
selektivt filter er det her utsnittsfilteret koster mest i forhold til svaret.

`Quick` tar **ett utsnitt fra hvert tetthetsnivå** — over taket, under taket,
50 000, 10 000, 1 000 og 100. En forbedring som bare slår inn på store svar,
eller bare på små, skal synes med én gang. De seks faste casene er referansen,
det verste områdefilteret (`fylke:tung` gir en OR mellom områdetype 2 og 6 som
columnstore ikke kan pushe ned), to brede listefiltre, taksonhierarkiet, og ett
selektivt som fanger regresjoner i den raske stien.

`Standard` tar alle 16 utsnitt, men bare `oslo` får hele `enkelt`-laget. Stigen
skal svare på hvordan endepunktet skalerer med antall lokasjoner — der er 777
filtervarianter per utsnitt støy, ikke signal.

Før dette kjørte `Quick` ingen lokasjoner i det hele tatt, og `Standard` hoppet
rett til de fire tyngste utsnittene.

`LocationPolygons` kjører på nøyaktig samme utsnitt og samme case som
`Locations`. Ellers kan ikke en regresjon plasseres — ligger den i lokasjons-
søket eller i polygonhentingen?

Kartutsnittene **fryses ikke** i `fixtures.json`, i motsetning til resten.
Frysingen finnes fordi oppdagede data kan bytte identitet når databasen vokser.
Utsnittene er faste konstanter i `Fixtures.ps1`, og leses de fra den lagrede
JSON-en i stedet, blir en endring stille ignorert til noen kjører
`-RefreshFixtures` — som samtidig forkaster alle baselinjer.

## Matrikkelenheter og Kartverket-stubben

Matrikkelfilteret (`cadastralUnitIds`) har et eget lag, `matrikkel`, bygget på sju
håndplukkede eiendommer i `$PerfCadastralUnits` i `Fixtures.ps1`. De er konstanter,
som kartutsnittene, fordi databasen ikke har noe å oppdage dem fra. De holdes
utenfor `fixtures.dimensions`, slik at par, tripler og kvadrupler — og alle
case-nøklene deres — er de samme som før, og gamle baselinjer fortsatt kan
sammenlignes.

| Nivå | Eiendom | Lokasjoner | Observasjoner |
|---|---|---|---|
| `tung` | Østensjøvannet, 0301-147/378 | 801 | 174 919 |
| `stor` | Østmarka i Lørenskog, 3222-91/1, 34 km² | 5 357 | 31 643 |
| `median` | Gård i Ås, 3218-55/1 | 172 | 999 |
| `lett` | Tomt på Ullevål hageby, 0301-41/223 | 4 | 4 |
| `x2` | `tung` + `lett` | | |
| `x5` | Fem eiendommer i tre kommuner | | |
| `ukjent` | 0301-9999/9999, som ikke finnes | 0 | 0 |

Tallene er målt mot `Artskart3TestMigrations` 28.10.2026. `stor` er den eneste med
flere lokasjoner enn de 5 000 ID-ene `katalognr` er begrenset til, og måler hvordan
en lang lokasjonsliste går til databasen. Listen sendes alltid som én JSON-parameter
(`OPENJSON`), uansett lengde, så alle eiendommene gir samme spørringstekst.

Laget har 20 case: hvert nivå alene, og kombinasjoner valgt etter kodestiene
filteret treffer — med områdefilter (eiendommen som egen gren ved siden av
områdene), lette filtre der `TOP` må lese langt, kombinasjoner bufferne ellers ville
svart på, og to institusjoner. `Quick` tar bare `tung` og `lett` alene. `Locations` og
`LocationPolygons` kjører laget bare på `oslo`, der alle eiendommene ligger. Det gir
7 nye målinger på `Quick`, 121 på `Standard` og 161 på `Full`.

### API-et må peke på stubben

Omrisset til eiendommene kommer fra Kartverkets Eiendom API. Suiten svarer selv,
med opptak i `Kartverket/`, så målingene ikke avhenger av nettet, av at tjenesten
svarer eller av at Matrikkelen endrer seg. Bare nettverkskallet byttes ut: parsing,
sammenslåing av teiger, `STIntersects` og bufring kjører som i produksjon.

`Run.ps1` starter stubben på port 5099 (`-KartverketPort`) når matrisen har
matrikkelcase, og stopper den etterpå. API-et må startes slik:

```bash
# macOS/Linux
KartverketEiendom__BaseUrl=http://localhost:5099/ dotnet run -c Release --project Artskart3.Api --launch-profile Artskart3.Api
```

```powershell
# Windows
$env:KartverketEiendom__BaseUrl = 'http://localhost:5099/'
dotnet run -c Release --project Artskart3.Api --launch-profile Artskart3.Api
```

Før noe måles, slår `Run.ps1` opp `9999-1/1`, som bare stubben kjenner. Svarer
API-et 404, spør det den ekte tjenesten, og kjøringen stopper.

Stubben svarer 500 på numre den ikke har opptak av, i stedet for en tom samling
slik Kartverket gjør. Et glemt opptak skal gi feilede målinger, ikke stille måle et
filter uten treff. Legger du til eller bytter en eiendom, kjør
`Record-Kartverket.ps1`. `Test-Matrix.ps1` feiler hvis et opptak mangler.

### STIntersects synes bare i kald tid

`CadastralUnitService` bufrer lokasjonene til en eiendom i en time. Oppslaget med
`STIntersects` skjer derfor bare i det første kallet per eiendom, altså i den kalde
tiden til det første caset som bruker den. Enkeltcasene kjøres først av den grunn.
`Compare.ps1` sammenligner varm tid og ser det ikke. For `stor` tok oppslaget
133 ms i API-et 28.10.2026.

## Historiske områder

Filteret på historiske fylker og kommuner (`historicalAreaIds`) har et eget lag,
`historisk`, bygget på håndplukkede områder i `$PerfHistoricalAreas` i
`Fixtures.ps1`. Som matrikkelenhetene holdes de utenfor `fixtures.dimensions`, så
case-nøklene til de andre lagene og gamle baselinjer står.

| Nivå | Område | Lokasjoner | Observasjoner |
|---|---|---|---|
| `tung` | Viken, fylke 2020–2023 (Area.Id 663) | 1 408 443 | 10 224 923 |
| `kommune` | Bærum før 2020 (241) | 64 765 | 701 724 |
| `lett` | Gjerdrum før 2020 (244) | 4 929 | 14 340 |
| `x2` | Bærum + Asker før 2020 (241, 366) | | |
| `utenfor` | Troms og Finnmark (669), ingen lokasjoner i `oslo` | 366 098 | 3 122 475 |

Tallene er lokasjoner i `HistoricalAreaLocation` og observasjonene på dem, målt mot
`Artskart3TestMigrations` 09.11.2026. Alle unntatt `utenfor` ligger helt innenfor
`oslo`-utsnittet. `utenfor` måler at et historisk område ikke lukes mot
kartutsnittet: spørringen kjøres selv om svaret blir tomt.

Laget har 17 case: hvert nivå alene, og kombinasjoner valgt etter kodestiene
filteret treffer — med et gjeldende område (egen gren og tellinger utenfor
områdene), lette filtre der den datosorterte `TOP`-en må lese langt, tunge og
lette filtre på store og små områder (filteret har alltid `RECOMPILE`), to
institusjoner, og sammen med en matrikkelenhet. `Quick` tar bare `tung` og `lett`
alene. `Locations` og `LocationPolygons` kjører laget bare på `oslo`. Polygonene
går til databasen, siden minnelageret ikke dekker historiske områder.
`oppslag:omraadesoek` måler typeahead-søket med to tegn.

### Tabellen må være bygget

Area.Id er ikke garantert lik på tvers av databaser, og uten rader i
`HistoricalAreaLocation` gir filteret et tomt svar. Før noe måles, slår `Run.ps1`
derfor opp hvert område i API-et og stopper hvis det har feil Fid, er gjeldende,
eller ikke vises i områdesøket. Søket viser bare historiske områder med
lokasjoner, så sjekken trenger ingen databasetilkobling.

## Egendefinerte områder

Polygonfilteret (`customAreaWkt`) har et eget lag, `egendefinert`, bygget på åtte
håndplukkede polygoner i `$PerfCustomAreas` i `Fixtures.ps1`. Som matrikkelenhetene
er de konstanter utenfor `fixtures.dimensions`, så de andre case-nøklene ikke endrer
seg. Polygonene er valgt etter hvilken vei søket tar:

- Under 20 000 lokasjoner sendes listen som JSON (`OPENJSON`). Over det lagres den i
  `LocationListEntries` og joines (`LocationListStore`).
- Ligger et område helt innenfor polygonet, deles søket: områdene leses som et
  vanlig områdefilter, og bare kanten sendes som liste. Grensen på 600 000 lokasjoner
  (`SearchConstants.MaxCustomAreaLocations`) gjelder da kanten.

| Nivå | Polygon | Lokasjoner som liste | Vei |
|---|---|---|---|
| `skog` (`lett`) | 3 × 3 km i Nordmarka | 235 | JSON |
| `liten` | 2 × 2 km i sentrale Oslo | 6 366 | JSON |
| `tung` | 16 × 12 km over Oslo | 123 960 | lagret liste |
| `stor` | 32 × 25 km over Oslo | 276 599 | lagret liste |
| `stripe` | 24 km bred stripe Drammen–Lillestrøm | 384 500 | lagret liste, ingen områder helt innenfor |
| `delt` | 40 × 32 km | 332 739 i kanten | delt, Lørenskog helt innenfor |
| `mange` | 90 × 72 km | 222 139 i kanten | delt, 15 områder helt innenfor |
| `maks` | Kryss med 14 km brede armer | 471 987 i kanten | delt, Ås helt innenfor |

Tallene er målt mot `Artskart3TestMigrations` 13.11.2026. Alle polygonene ligger i
`oslo`-utsnittet, og `Locations` og `LocationPolygons` kjører laget bare der.

Laget har 24 case: hvert polygon alene, og kombinasjoner valgt etter kodestiene:
tunge og sjeldne filtre mot én spørring over hele listen, sjeldne filtre der
områdene i et delt søk må lese langt, kommune, matrikkel og historisk område (da
deles ikke polygonet), kun skjulte funn, og én brukerreise. `Quick` tar bare `tung`
og `delt` alene.

### Oppslaget måles for seg, og bare kaldt

Frontend kaller `POST /api/Lookup/CustomArea` når tegningen er ferdig. Oppslaget
finner lokasjonene, deler polygonet og starter lagringen av listen i bakgrunnen.
Svaret bufres i en time, så bare første kall måler arbeidet. Derfor har hvert
polygon sitt eget oppslag i `oppslag`-laget, `oppslag:egendefinert-<nivå>`, som
kjøres én gang (`LookupRuns`) og før søkene. I tillegg kommer
`oppslag:egendefinert-forstor`, et kryss med 26 km brede armer og 660 761 lokasjoner
i kanten. Det svarer `tooManyLocations` og måler hvor lang tid avvisningen tar.
`Quick` slår opp `tung` og `delt` i tillegg til det for store.

`-Layer egendefinert` tar ikke med oppslagene. Søkene gjør da oppslaget selv, og det
havner i den kalde tiden til det første søket per polygon.

Laget gir 11 målinger på `Quick`, 201 på `Standard` og 249 på `Full`, oppslagene
medregnet.

### Start API-et på nytt før hver kjøring

Bufferen i API-et er grunnen til at oppslagene bare måles kaldt, og den overlever
ikke en omstart. De lagrede listene gjør det: de ligger i databasen til de ikke har
vært brukt på to timer. En ny kjøring samme dag finner listene og trenger bare å
oppdatere `LastUsedAt`, der den første må skrive dem. Forskjellen synes i den kalde
tiden til første søk per polygon (søket venter på lagringen i opptil 2 sekunder),
ikke i den varme tiden `Compare.ps1` sammenligner.

## Skjulte funn

Filteret på skjulte funn (`hiddenObservations`) har dimensjonen `skjulte` i
`New-PerfFixtures`, men den kommer først med i `fixtures.json` ved neste
`-RefreshFixtures`, og det forkaster alle baselinjer. Til da måles de to valgene i et
eget lag, `skjult`, bygget av `New-PerfHiddenDimension` i `Fixtures.ps1`. Nøklene er
`skjult:kun` og `skjult:alle`, så de ikke kolliderer med dimensjonen når den kommer.
Alle andre case måler standardvalget, der skjulte funn utelates.

Kun skjulte funn er 7 267 av 61 millioner. Listevisningen leser dem fra
`IX_Observation_HiddenByAnnotation` og hopper over grenene per område og per verdi,
som ellers måtte lest hele området før siden var fylt: 8 fylker tok 4,1 s som grener,
mot 29–35 ms fra indeksen, målt direkte i SQL 17.11.2026.

Laget har 9 case: hvert valg alene, kun skjulte med ett fylke, de 15 tyngste kommunene
og de 8 tyngste fylkene, med to institusjoner (grening), med et historisk fylke og med
fugler, og alle funn med ett fylke. `Quick` tar kun skjulte alene og med de 8 fylkene.
`Locations` og `LocationPolygons` kjører laget bare på `oslo`. Laget gir 8 målinger på
`Quick`, 72 på `Standard` og 90 på `Full`.

Med `fixtures.json` fra 27.10.2026 og lagene `historisk`, `egendefinert` og `skjult`
blir matrisen 521, 3 535 og 11 656 målinger (`Run.ps1 -ListOnly`, 17.11.2026).

## Sjeldne par

`par`-laget kombinerer bare nivåer med samme rolle, og nivåene er valgt etter hvor
mange treff verdien har alene. Et par der begge verdiene er vanlige, men nesten aldri
forekommer sammen, finnes derfor ikke der. Det er der optimizerens anslag bommer mest:
for fugler + SE regner den med gjennomsnittet per kombinasjon, 395 310 treff, mot 663
faktiske, og leser datoindeksen til `TOP`-en er fylt. Med null treff leses hele
indeksen.

Laget `sjelden` har fem slike par, håndplukket i `$PerfRarePairs` i `Fixtures.ps1`.
Taksongrupper kommer fra taksonomien og kategorier og funntyper fra
`SeedReferenceData`, så id-ene er de samme i alle miljøer, og parene står utenfor
`fixtures.json` som de skjulte funnene. To av parene har null treff.

Laget kjører mot alle endepunkter uten utsnitt, og `Locations` og `LocationPolygons`
kjører det på `oslo` og begge `direkte`-utsnittene. `Quick` tar fugler + SE og
fugler + «Potensielt høy risiko» (null treff).

Lagene `sjelden` og gruppen `direkte` kom 09.12.2026 og legger til 12, 96 og 106
målinger på `Quick`, `Standard` og `Full` (566, 3 674 og 11 805 i alt med
`fixtures.json` fra 27.10.2026, `Run.ps1 -ListOnly`). Ingen eksisterende case endret
nøkkel, så gamle baselinjer kan fortsatt sammenlignes.

## Tallene i filterpanelet

Laget `fasett` måler `POST /api/Search/FacetCounts`. Det ligger sist og har egne
nøkler, `fasett:*`. Ingen av de andre endepunktene kjører disse casene, og
`FacetCounts` kjører ingen andre case. Målingene i de andre lagene er derfor de
samme som før, i samme rekkefølge. Sammendragene på slutten av en kjøring tar
også med `fasett`. Sammenlign dem derfor lag for lag med eldre kjøringer.

Hvert case måles med én åpen gruppe (`en-gruppe`, atferd) og med alle gruppene
åpne (`alle-grupper`, med ja/nei-valgene og områdene).

| Case | Kilde for atferd | Nivå |
|---|---|---|
| `ingen-filter`, `dekket` | Fasett-bufferen | `Quick` |
| `bred` | Telling: to filtre er mer enn bufferen dekker | `Quick` |
| `historisk` | Telling | `Quick` |
| `egendefinert-liste`, `egendefinert-delt` | Telling, med lokasjonsliste eller oppdelt polygon | `Quick` |
| `bred-fylke`, `historisk-taksongruppe`, `egendefinert-delt-taksongruppe`, `egendefinert-maks` | Telling | `Standard` |
| `skjult` | Fasett-bufferen, med maske | `Standard` |

Med `alle-grupper` kan kilden være en annen. En gruppe ser bort fra sitt eget valg, så
artsgruppene i `bred` har bare ett filter igjen og kan svare fra bufferen. Er
fasett-bufferen ikke klar, telles alt, og `dekket` måler noe annet enn navnet sier.
Sjekk `FacetCountCacheState` før du sammenligner.

Laget har 6 case på `Quick` og 11 på `Standard` og `Full`, altså 12 og 22 målinger.
Det kan kjøres alene:

```powershell
./Scripts/PerfSuite/Run.ps1 -Level Standard -Layer fasett
```

API-et stopper hver telling etter 30 sekunder (`FacetCount:QueryTimeoutSeconds`). Det
gir `FEIL` i resultatet, ikke `TIMEOUT`. Egendefinerte områder bufres i en time, så
start API-et på nytt før hver kjøring. Kjøres laget alene, er oppslaget av polygonet med
i den kalde tiden for `en-gruppe`. Den varme tiden er bedre å sammenligne.

Suiten sender ett kall om gangen. `Scripts/PerfTestFacetLoad.ps1` måler flere brukere
samtidig, og om kart og liste blir tregere imens.

## Statistikkfanen

Laget `statistikk` måler `POST /api/Statistics/Overview` (`StatisticsOverview/alle`) og
`POST /api/Statistics/Species` (`StatisticsSpecies/side1` og `side2`). Det ligger etter
`fasett`, med egne nøkler, `statistikk:*`, og ingen andre endepunkter kjører casene.

| Case | Kilde |
|---|---|
| `ingen-filter`, `taksongruppe`, `fylke`, `periode`, `institusjon` | Fasett-bufferen: ingen eller ett filter |
| `bred` | Telling: to filtre er mer enn bufferen dekker |
| `art` | Telling: takson under ordensnivå |

Antall arter per dataleverandør leses bare fra bufferen uten filter eller med
dataleverandør som eneste filter. I de andre casene telles det, også når resten kommer
fra bufferen.

Artslista holdes i minnet i ti minutter per filter, så artssidene kjøres én gang per
case: `side1` teller artene, og `side2` («Last inn flere») skal komme fra minnet. Start
API-et på nytt før en kjøring, ellers kan `side1` også komme fra minnet. Er fasett-bufferen
ikke klar, telles alt; sjekk `FacetCountCacheState` før du sammenligner.

Laget har 7 case på alle nivåer, altså 21 målinger. Det kan kjøres alene:

```powershell
./Scripts/PerfSuite/Run.ps1 -Level Standard -Layer statistikk
```

## Indekssporing

```powershell
./Scripts/PerfSuite/Run.ps1 -Level Full `
    -SqlServer localhost -SqlDatabase Artskart3IndexProdLikeTestMigrations
```

Med begge flaggene satt leser suiten `sys.dm_db_index_usage_stats` før og etter
hver måling og skriver differansen til kolonnen `Indexes` i CSV-en, på formen
`IX_Observation_ListView:c1;PK_ObservationEntityIndex:s40`. Lesningen skjer etter
at stoppeklokken er stoppet, så den havner aldri i måletallet.

Det skiller to funn som ser helt like ut i en ren tidssammenligning:

| Observasjon | Betydning |
|---|---|
| Samme indeks, lengre tid | Mer data, eller en maskin under last |
| **Annen indeks**, lengre tid | Planvipping |

Bare det andre er verdt en alarm. `Compare.ps1` viser det i kolonnen `Indeks`
og oppsummerer de hyppigste planendringene under regresjonstabellen.

Dette ble lagt inn etter kjøringen 11.09.2026, der `IX_Observation_ListView` ga
142 forbedringer og 202 regresjoner. Årsaken — at regresjonene hadde byttet til
den nye indeksen mens forbedringene også brukte den, og at forskjellen var om
filteret var tett eller spredt — krevde to fulle kjøringer og en manuell
plananalyse å finne. Med denne kolonnen ville det stått i rapporten.

Forbehold:

- Tellerne nullstilles ved omstart av SQL Server og ved indeksgjenoppbygging.
  Suiten leser alltid utgangsverdien, men en nullstilling *midt i* en kjøring gir
  negative differanser, som hoppes over.
- Den sier hvilken indeks, ikke hvorfor. Til planen trengs Query Store.
- Databasen må være den samme API-et peker på — ellers måles en annen instans
  enn den som svarer.
- Den koster vegg-tid. Samme `Full`-matrise tok 31 minutter uten sporing og
  71 med, målt 28.10.2026. Lesningene skjer etter at stoppeklokka er stoppet, så
  måletallene er sammenlignbare på tvers — men skal du bare ha tallene, la
  sporingen stå av.

## Støygulvet: les aggregatet, ikke case-lista

`Compare.ps1` lister case for case over terskelen (>25 % **og** >200 ms). Den
lista er **ikke** til å stole på for en enkelt kjøring. Målt 07.10.2026 ved å
sammenligne to `Full`-kjøringer av **samme commit**, to timer fra hverandre:

| Sammenligning | Regresjoner | Forbedringer | Sum varm tid |
|---|---|---|---|
| `a9ffb60` → `a9ffb60` (**identisk kode**) | 31 | 51 | −1,2 % |
| `cf4a48b` → `a9ffb60` (ekte endring) | 30 | 47 | **−8,4 %** |

Den ekte endringen flagget altså FÆRRE case enn en commit sammenlignet med seg
selv. Terskelen ligger under suitens egen varians: hver case måles to ganger —
én kald, én varm — uten gjentakelse, så enkeltmålinger svinger langt mer enn
200 ms.

**Aggregatet skiller derimot fint.** −8,4 % mot et støygulv på −1,2 % er rundt
sju ganger støyen, over 6 758 case. Medianen flyttet seg 19 → 17 ms.

Målt igjen 28.10.2026 på `Full`, og mønsteret var da enda tydeligere:

| Sammenligning | Regresjoner | Forbedringer | Sum varm tid |
|---|---|---|---|
| `7ab7067` → `6f7ac85` (**identisk kode**) | 121 | 81 | +2,1 % |
| `18401a7` → `6f7ac85` (ekte endring) | 111 | 112 | −0,4 % |

Identisk kode flagget altså FLERE regresjoner (121) enn den ekte endringen (111),
og de samme case sto øverst på begge listene med de samme etter-tallene:
`atferd:tung+regstatus:tung` på 4 319 ms og
`havomraade:tung+institusjon:tung+verneomraade:tung` på 2 781 ms. Halen er nesten
utelukkende `Locations oslo` — de fem tregeste i kjøringen var alle det utsnittet.

Aggregatet sa her riktig «ingen endring»: medianen sto stille på alle sju
endepunkter, og p99 gikk 1 514 → 1 552 ms. Endringen var reell nok, men ikke
målbar på denne maskinen, siden case den retter opp aldri var trege her.

Så:

- **Bruk** sum og median per endepunkt for å avgjøre om noe ble bedre eller verre.
- **Bruk** case-lista som en vaktliste — noe å se etter igjen, ikke en konklusjon.
- Vil du ha utsagn per case, må `-Runs` opp. Det er en parameter, ikke en
  kodeendring, og det koster kjøretid tilsvarende.

### Målinger fra før 08.10.2026 kan ikke sammenlignes med nyere

Tre feil i måleveien er rettet, og to av dem flyttet tallene:

- **Medianen var ikke medianen.** `[int](3/2)` er 2 i PowerShell, ikke 1, så med
  tre varme målinger ble *maksimum* rapportert. Å øke `-Runs` — som avsnittet over
  anbefaler — gjorde derfor varmtiden systematisk høyere, og en `-Runs 4`-kjøring
  mot en `-Runs 2`-baseline viste en regresjon over hele linja som bare var
  målemetoden. Nå er det floor-indeksering, og snittet av de to midterste ved
  jevnt antall.
- **Radtellingen lå inne i stoppeklokka.** Den går gjennom hele svarobjektet, og
  for de tre lokasjons-fixturene på 100 000 rader var det en merkbar, fast
  klientkostnad i hver måling. Den er nå flyttet ut.
- `-Runs 0` ga en komplett rapport der hver rad leste `OK, 60000 ms` uten at et
  enkelt kall var sendt. `-Runs` er nå `[ValidateRange(1, 100)]`.

**Ta en ny baseline før du sammenligner.** Gamle CSV-er i `results/` er fortsatt
gyldige som historikk, men tallene er målt med en annen metode.

**Dette står igjen:** `Invoke-RestMethod` parser JSON før den returnerer, så
parsetiden ligger fortsatt inne i målingen. Den er en fast klientkostnad som
ingen serverendring kan flytte, og den er størst på de største svarene. Å flytte
den ut krever at kallet bytter til `Invoke-WebRequest` og parser etterpå — en
endring i selve måleveien som bør gjøres med en kjøring før og etter, ikke
blindt.

## Å lese rapporten

- **Tregeste case** — den vanlige topplista, sortert på varm tid.
- **Per endepunkt / per lag** — hvor kostnaden ligger på grovt nivå.
- **Marginalkostnad per dimensjon** — snitt for case *med* dimensjonen minus
  snitt for case *uten*. Dette er analysen enkeltmålinger ikke kan gi: med et par
  hundre kombinasjoner kan vi peke ut hvilken dimensjon som faktisk koster.
  Merk at det er en korrelasjon, ikke et bevis — dimensjoner som ofte opptrer
  sammen får liknende skår. Bruk den til å velge hva som skal undersøkes
  nærmere.
- **Kald vs. varm tid** — kald er første kjøring (plankompilering, lesing fra
  disk), varm er medianen av resten. Stort sprik betyr at spørringen leser mye
  data.

Kjør `Scripts/IndexUsageDiff.sql` før og etter for å se hvilke indekser som
faktisk ble brukt.

## Etter endringer i suiten

Kjør `./Scripts/PerfSuite/Test-Matrix.ps1`. Den bygger syntetiske fixtures og
kontrollerer at matrisen blir riktig — uten å røre API eller database.

Testen finnes fordi to reelle feil slapp gjennom under utviklingen, og begge
ville gitt målinger som så helt fine ut:

- `-is [PSCustomObject]` er sant for tilnærmet alt i PowerShell. Tallet `5` ble
  til en tom hashtable og strengen `'0301'` til `@{ Length = 4 }`. Kroppen så
  riktig ut i PowerShell, men ble serialisert til `{"categoryIds":{}}` — og
  API-et filtrerte på ingenting. Vi ville målt ufiltrerte spørringer og trodd
  kombinasjonene var raske.
- En funksjon som returnerer `@(11)` pakker ut lista til skalaren `11`.
  `"taxonIds": 11` binder ikke til `int[]` i `System.Text.Json`.

## Forholdet til de eldre skriptene

`Scripts/PerfTestAreaCounts.ps1` og `Scripts/PerfTestListView.ps1` er beholdt som
de er. De er raske og målrettede, og nyttige når man jobber med ett konkret
problem. De har fortsatt sine egne kopier av oppdagelseskoden — en migrering til
`PerfLib.psm1` hører til sin egen endring.
