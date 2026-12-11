namespace Artskart3.Core.Application.Import.Writing;

/// <summary>
/// Konfigurasjonen for importkjøringen, bundet fra <c>Import</c>-seksjonen.
/// </summary>
public class ImportOptions
{
    public const string SectionName = "Import";

    /// <summary>
    /// Katalogen med det frosne annotasjonssnapshotet, eller <c>null</c> for å kjøre uten
    /// annotasjoner. Fase 10, plan 4.11.
    ///
    /// SNAPSHOT OG IKKE TJENESTEN, i det minste så lenge gullsettene måles.
    /// Annotasjonstjenesten er levende, og de to sidene av en medium-kjøring ligger åtte
    /// timer fra hverandre — en annotasjon lagt til i mellomtiden gir et avvik som ikke
    /// har noe med porten å gjøre. Snapshotet hentes separat: <c>globale.json</c> og én
    /// <c>node-&lt;nodeId&gt;.json</c> per node, med samme JSON som tjenesten svarer.
    ///
    /// <c>null</c> ER EN GYLDIG KJØRING, ikke en feilkonfigurasjon: importen kjører da
    /// uten annotasjoner, slik den har gjort fram til nå. En katalog som er oppgitt men
    /// ikke finnes, er derimot en feil — og den skal stoppe kjøringen, ikke gi en stille
    /// import uten annotasjoner.
    /// </summary>
    public string? AnnotationFixtureDirectory { get; set; }

    /// <summary>
    /// Hvor mange poster som samles opp før en runde skrives. Hver observasjon gir flere
    /// rader i ObservationEntityIndex, så 50 000 ventes å holde seg over de 102 400 som
    /// columnstore trenger for å komprimere radgruppene direkte (ikke målt). Mindre
    /// runder holder bulk-kopien og transaksjonen korte:
    /// runder på 250 000 (2,7 millioner rader i staging) mistet forbindelsen to ganger
    /// på node 40, 7.12.2026.
    /// </summary>
    public int BatchSize { get; set; } = 50_000;

    /// <summary>
    /// Fil som ber importen stoppe. Finnes den, stanser kjøringen etter den runden som
    /// er i gang — ikke midt i en. <c>null</c> slår mekanismen av.
    ///
    /// EN FIL OG IKKE ET SIGNAL, fordi den som stopper og den som kjører er to
    /// prosesser: driveren er PowerShell, importen er en egen prosess, og en fil er det
    /// ene de begge ser uten noe oppsett. Den leses én gang per runde, så kostnaden er
    /// én <c>File.Exists</c> per 250 000 poster.
    ///
    /// DEN SLETTES IKKE HER. Den som skrev fila eier den; sletter importen den, ville to
    /// samtidige noder stoppet forskjellig avhengig av hvem som kom først.
    /// </summary>
    public string? StopFilePath { get; set; }

    /// <summary>
    /// Nodene som skal kjøres. Tom liste betyr alle som ikke er merket slettet i
    /// <c>DataSource</c>.
    /// </summary>
    public int[] Nodes { get; set; } = [];

    /// <summary>
    /// Om importen får opprette datasett og prosjekter den ikke finner.
    ///
    /// SETT DEN FALSE UNDER PARALLELLVERIFISERING (plan 4.8). Da avviser importen
    /// posten med <see cref="RecordValidationCode.OrganizationNotCreated"/> i stedet
    /// for å opprette raden, og registrene kan ikke divergere fra Artskart 2s.
    /// </summary>
    public bool CreateMissingOrganizations { get; set; } = true;

    /// <summary>
    /// Om ukjente funntyper og atferder føres opp som varianter på
    /// «unrecognised»-raden. Rent bokholderi — utfallet for posten er det samme.
    /// </summary>
    public bool RecordUnrecognisedVariants { get; set; } = true;

    /// <summary>
    /// Hopper over slettemerkede poster i cachen (<c>IsDeleted = 1</c>).
    ///
    /// STANDARD ER FALSE, OG DET MÅ DEN VÆRE. En inkrementell import må se
    /// slettingene for å kunne speile dem — ellers blir poster som er fjernet i
    /// kilden liggende i indeksen for alltid.
    ///
    /// Den er bare trygg når målbasen ikke har rader for noden, og da er den en
    /// ren besparelse: en slettemerket post kan hverken skape eller slette noe
    /// der. Paritetsriggen garanterer nettopp det gjennom nodevakten i
    /// <c>11-KjorNodeForNode.ps1</c> — hver node importeres én gang inn i en base
    /// som aldri har holdt den.
    ///
    /// HVOR MYE DET BETYR, målt over 91 produksjonsnoder 6. november 2026:
    /// 1 490 279 levende poster mot 18 793 718 slettemerkede — <b>92,7 % av alt
    /// som leses fra Azure er slettemerket</b>. Node 231 alene har 41 201 levende
    /// av 2 093 724 rader.
    ///
    /// Tilsvarer Artskart 2s <c>reprocessnohash</c>, som gir
    /// <c>EntityStatus.NotDeleted</c>. Målt på node 151: begge modusene importerte
    /// 1 849 poster, avviste de samme 48 på NoTaxonomicMatch, og leste 1 897 mot
    /// 3 734 rader.
    /// </summary>
    public bool SkipDeletedRecords { get; set; }

    /// <summary>
    /// Kobler lokaliteter BARE til gjeldende områder (<c>IsCurrent = 1</c>).
    ///
    /// STANDARD ER FALSE, altså samme oppførsel som Artskart 2: oppslaget filtrerer
    /// ikke, og en lokalitet kobles til hvert område som dekker koordinaten —
    /// gjeldende eller utgått.
    ///
    /// HVORFOR FILTERET FANTES. Det ble lagt inn for å gjøre paritetsmålingen enklere,
    /// og det virket på node 43: uten det skrev importen 444 ekstra rader for nodens
    /// 133 lokaliteter, og <c>Area.ObservationCount</c> ble 48 629 mot Artskart 2s
    /// 20 160.
    ///
    /// MEN PREMISSET HOLDT IKKE. Begrunnelsen var at Artskart 2s data «likevel bare
    /// inneholder gjeldende områder i LocationAreas». Det er ikke en egenskap, bare en
    /// observasjon på node 43: riggen teller 13 466 084 historiske koblinger bare i
    /// Artskart 2, og Pasvik-lokalitetene har BARE historiske. Artskart 2s koblinger ble
    /// skrevet da andre generasjoner av områderegisteret var gjeldende.
    ///
    /// SETT DEN TRUE for en kjøring der <c>Area.ObservationCount</c> skal sammenlignes
    /// mot Artskart 2 — men vit at den da avviser poster som bare dekkes av et utgått
    /// område, og at filteret på historiske områder mister de nye lokalitetene, siden det
    /// leser koblingene i LocationAreas. Se ForskjellerAK2OgAK3.md kap. 7n.
    /// </summary>
    public bool CurrentAreasOnly { get; set; }

    /// <summary>
    /// Den levende annotasjonstjenesten. Brukes bare når
    /// <see cref="AnnotationFixtureDirectory"/> ikke er satt — snapshotet vinner, slik at
    /// paritetsriggen ikke plutselig måler mot en levende kilde.
    /// </summary>
    public AnnotationServiceOptions AnnotationService { get; set; } = new();
}

/// <summary>
/// Annotasjonstjenesten importen henter fra. Fase 10, plan 4.11.
///
/// TO RUTER, BARE DEN ENE KREVER TOKEN. Funndetaljene i API-et leser
/// <c>api/public-annotations/forObservation</c>, som er åpen. Importen trenger
/// <c>api/annotations/forDataSet</c>, og den svarer 401 uten bearer-token — målt mot
/// både <c>artskart</c> og <c>artskart2</c>.
///
/// HEMMELIGHETEN KOMMER FRA KEY VAULT, ikke fra denne filen. Workeren laster vaulten inn
/// i <c>IConfiguration</c> ved oppstart (<c>Program.cs</c>, utenfor Development), så en
/// hemmelighet der blir en vanlig konfigurasjonsnøkkel. Key Vault oversetter <c>--</c> til
/// <c>:</c>, så <see cref="ClientSecret"/> fylles av hemmeligheten
/// <c>Import--AnnotationService--ClientSecret</c>. I utvikling settes den med
/// <c>dotnet user-secrets</c> eller en miljøvariabel.
/// </summary>
public class AnnotationServiceOptions
{
    /// <summary>Verten for annotasjonstjenesten.</summary>
    public string BaseUrl { get; set; } = "https://artskart.artsdatabanken.no";

    /// <summary>Stien til API-et under <see cref="BaseUrl"/>.</summary>
    public string ApiPath { get; set; } = "/annotationapi/api";

    /// <summary>
    /// Utstederen av tokenet. Token-endepunktet slås opp i
    /// <c>/.well-known/openid-configuration</c> og hardkodes ikke, slik Artskart 2 gjør
    /// det med IdentityModel.
    /// </summary>
    public string Authority { get; set; } = "https://id.artsdatabanken.no";

    public string ClientId { get; set; } = "ArtskartAdmin";

    /// <summary>
    /// Tom betyr at den levende kilden ikke er konfigurert, og importen kjører uten
    /// annotasjoner. Verdien skal aldri stå i en sporet fil.
    /// </summary>
    public string ClientSecret { get; set; } = string.Empty;

    public string Scope { get; set; } = "annotations_api";

    /// <summary>
    /// Globalsettet er 17 MB, og skriptet som henter det samme settet bruker 120
    /// sekunder. API-ets egen klient står på 10, men den henter ett funn.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Om den levende kilden har nok konfigurasjon til å brukes.</summary>
    public bool ErKonfigurert =>
        !string.IsNullOrWhiteSpace(ClientSecret)
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(Authority)
        && !string.IsNullOrWhiteSpace(BaseUrl);
}
