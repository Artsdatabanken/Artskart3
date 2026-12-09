namespace Artskart3.Workers.Areas;

/// <summary>
/// Oppsett for hentingen av verneområder. Tallene er målt, ikke gjettet — se
/// plan 4.12.10.
/// </summary>
public sealed class ProtectedAreaOptions
{
    /// <summary>
    /// Spørreendepunktet hos Miljødirektoratet. Samme som Artskart 2 bruker i
    /// <c>GeographyService.LoadAreas</c> med <c>path == "auto"</c>.
    /// </summary>
    public string QueryUrl { get; init; } =
        "https://kart.miljodirektoratet.no/arcgis/rest/services/vern/MapServer/0/query";

    /// <summary>
    /// Features per kall. **100 er målt som det trygge valget.**
    ///
    /// Tjenesten oppgir <c>maxRecordCount = 2000</c>, men med geometri svarer den
    /// `Application Error` på 2 000, og 500 tok 13,7 sekunder. Datamengden per område
    /// varierer fra 17 KB til 160 KB — de store nasjonalparkene og de marine områdene
    /// har detaljerte kystlinjer — så en side på 200 kan bli 18 MB.
    ///
    /// Med 100 er full henting 37 sider, 124 MB på 83 sekunder.
    /// </summary>
    public int PageSize { get; init; } = 100;

    /// <summary>
    /// Tidsavbrudd per kall. Romslig fordi en enkelt side kan være titalls megabyte.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Vern med disse verneformene hoppes over. Lista er Artskart 2s, og grunnen er at
    /// de ikke er verneområder i det hele tatt, men grenselinjer og -punkter.
    ///
    /// MÅLT TOM I DAG: ingen features i kilden har disse verdiene lenger
    /// (<c>count: 0</c>). Filteret er beholdt for å gjøre det samme som Artskart 2 om
    /// de skulle komme tilbake.
    /// </summary>
    public IReadOnlySet<string> ExcludedProtectionForms { get; init; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Naturverngrense",
            "Teiggrensepunkt"
        };

    /// <summary>
    /// Områdetypen verneområder skrives med. 3 = <c>Restricted Area</c>.
    /// </summary>
    public int AreaTypeId { get; init; } = 3;

    /// <summary>
    /// Hvor gammel forrige kjøring får være før oppstarten henter på nytt med en gang.
    /// Ett døgn, det samme som den nattlige frekvensen.
    /// </summary>
    public TimeSpan CatchUpInterval { get; init; } = TimeSpan.FromDays(1);

    /// <summary>
    /// Zoomnivået verneområder ligger på. 0, sammen med de marine storområdene — de er
    /// ikke del av den synlige inndelingen. Se plan 4.12.9.
    /// </summary>
    public int ZoomLevel { get; init; }
}
