namespace Artskart3.Core.Constants;

public static class SearchConstants
{
    // Taxon search constants
    public const int DefaultMaxTaxonCount = 20;
    public const int MaxTaxonCount = 1000;
    public const int MinTaxonResults = 1;
    public const int DefaultMaxOrganizationCount = 10;
    public const int MaxOrganizationCount = 50;
    public const int DefaultMaxAreaSearchCount = 20;
    public const int MaxAreaSearchCount = 50;

    // Location search constants
    public const int DefaultMaxLocations = 100000;
    public const int MaxLocationResults = 200000;
    public const int MinLocationResults = 1;
    // Lavere enn MaxLocationResults fordi tellingen kjøres ved hver filterendring.
    public const int MaxLocationCount = 100000;

    // Polygon search constants (geometry is expensive to transfer and render)
    public const int DefaultMaxPolygons = 2000;
    public const int MaxPolygonResults = 5000;

    // Observation search constants
    public const int DefaultMaxObservations = 20;
    public const int MaxObservationResults = 10000;
    public const int MinObservationResults = 1;
    // Norge har ~356 kommuner og ~2800 verneområder — 500 dekker alle realistiske filtre med margin,
    // og begrenser størrelsen på SQL IN-klausuler for å hindre misbruk mot dette anonyme endepunktet.
    public const int MaxFilterArraySize = 500;

    // Navnet på rate limit-policyen søkeendepunktene bruker. Konstant fordi både
    // Program.cs (som definerer den) og kontrolleren (som slår den på) må bruke
    // nøyaktig samme streng — en skrivefeil i attributtet gir en 500 ved oppstart av
    // forespørselen, ikke en kompileringsfeil.
    public const string SearchRateLimitPolicy = "search";
    public const string CadastralLookupRateLimitPolicy = "cadastral-lookup";
    public const string FacetCountRateLimitPolicy = "facet-counts";
    public const string FilterUsageRateLimitPolicy = "filter-usage";

    // Hvor langt ut i treffmengden paginering kan nå: (PageNumber - 1) * ResultsPerPage.
    //
    // Grensen er ikke kosmetisk. Det forgrenede søket henter TOP(skip + take) per gren
    // og fletter i minnet (se SearchRepository), så offsettet er ikke en SQL-OFFSET
    // lenger — det er rader som faktisk leses inn i prosessen. Uten grensen kan ett
    // anonymt kall be om side 100 000 à 10 000 og dra hele fylket (~8 M rader) inn i
    // minnet per gren. 100 000 er langt forbi der noen blar manuelt, og bulkuttak
    // hører til eksportendepunktet.
    public const int MaxObservationSkip = 100000;

    // Høyeste antall funn listevisningen kan sorteres på andre kolonner enn dato for.
    // Samme tall som MAX_SORTABLE_OBSERVATIONS i frontend.
    public const int MaxSortableObservations = 100000;

    // Artstabellen i statistikkfanen.
    public const int DefaultStatisticsSpeciesPageSize = 50;
    public const int MaxStatisticsSpeciesPageSize = 500;

    // Oppsummeringsboksen
    public const int MaxLocationIdsObservationSummary = 500;
    public const int MaxObservationSummaryPageSize = 100;

    // ObservationIds har sin egen, høyere grense. Verdiene kommer fra
    // katalognummer-oppslaget, ikke fra en avkrysningsliste: ett katalognummer kan
    // peke på opptil 675 observasjoner (målt), og maxCount i oppslaget er 50. Med
    // 500 ville et helt legitimt valg blitt avvist. Grensen finnes fortsatt for å
    // begrense IN-klausulen på dette anonyme endepunktet.
    public const int MaxObservationIdFilterSize = 5000;

    // Matrikkelenheter slås opp én og én mot Kartverket.
    public const int MaxCadastralUnitFilterSize = 20;

    // Hvert historisk område er lokasjonene sine i LocationAreas. Alle 443 i ett filter
    // gir en delspørring på 13,6 millioner rader, kompilert på nytt hver gang.
    public const int MaxHistoricalAreaFilterSize = 20;

    // Et håndtegnet polygon har sjelden mer enn noen titalls hjørner. Grensen hindrer
    // misbruk av det anonyme endepunktet, og begrenser ikke hvor stort området kan være.
    public const int MaxCustomAreaVertices = 1000;

    // Gjelder lokasjonene søkene må lese som liste: hele polygonet, eller bare kanten når
    // områder ligger helt innenfor, se ICustomAreaService.GetSplitAsync. Vanlige tegninger
    // rundt Oslo kom ikke over 373 000; mer krever striper eller kryss gjennom de tetteste
    // områdene. Målt lokalt med 500 000-660 000: oppslaget 1,3-3,2 s, første karttelling
    // 1,5-1,8 s, og liste, galleri, områdeantall og punkter under 1,3 s.
    public const int MaxCustomAreaLocations = 600_000;

    // Minstelengde for katalognummer-oppslaget, håndhevet på serveren.
    // 1 tegn ville krevd DISTINCT over millioner av indeksrader for hvert
    // tastetrykk; 2 er nok til at prefikssøket blir et smalt range seek.
    public const int MinCatalogNumberSearchLength = 2;

    // Coordinate constants
    public const int DefaultEpsgCode = 25833;

    // Error messages
    public const string CoordinatePrecisionInvalidMessage = "CoordinatePrecisionFrom must be less than or equal to CoordinatePrecisionTo.";
    public const string ServiceUnavailableMessage = "An error occurred while processing your request. Please try again later.";
    public const string UnexpectedErrorMessage = "An unexpected error occurred while processing your request. Please try again later.";
}
