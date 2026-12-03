using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Services;

/// <summary>
/// Alt eksporten trenger for å fylle en rad, ved siden av observasjonen selv.
///
/// Delt i to fordi de har ulik levetid: <see cref="Lookups"/> lastes én gang per
/// jobb, <see cref="Batch"/> byttes ut for hver batch observasjoner.
/// </summary>
public sealed class ExportRowContext
{
    public required ExportLookups Lookups { get; init; }

    /// <summary>Settes på nytt av eksporten for hver batch.</summary>
    public ExportBatch Batch { get; set; } = ExportBatch.Empty;
}

/// <summary>
/// Oppslagstabellene, lastet én gang per eksportjobb.
///
/// HVORFOR I MINNET OG IKKE SOM JOIN
/// Alternativet er en join per batch — rundt 12 200 batcher for en full eksport.
/// Tabellene er små nok til at én innlasting er billigere: Taxon 180 087 rader,
/// Organization 25 943, TaxonPopularName 44 476, og resten under hundre hver.
/// Mønsteret er det samme som Organization alt hadde i eksporten før.
///
/// Bare det kolonnene faktisk ber om lastes; se
/// <see cref="ExportColumnRegistry.GetRequirements"/>. En eksport uten
/// taksonkolonner laster ikke Taxon.
/// </summary>
public sealed record ExportLookups
{
    /// <summary>OrganizationId til navn, kode og vår egen eksterne ID.</summary>
    public IReadOnlyDictionary<int, ExportOrganization> Organizations { get; init; } =
        new Dictionary<int, ExportOrganization>();

    public IReadOnlyDictionary<int, ExportTaxon> Taxa { get; init; } =
        new Dictionary<int, ExportTaxon>();

    public IReadOnlyDictionary<int, string> TaxonGroupNames { get; init; } =
        new Dictionary<int, string>();

    /// <summary>
    /// CategoryId til kode («VU», «SE»). Koden og ikke navnet: det er den som
    /// brukes til å sortere og sammenligne listekategorier.
    /// </summary>
    public IReadOnlyDictionary<int, string> CategoryCodes { get; init; } =
        new Dictionary<int, string>();

    /// <summary>CategoryId til norsk navn («Sårbar», «Svært høy risiko»).</summary>
    public IReadOnlyDictionary<int, string> CategoryNames { get; init; } =
        new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> BasisOfRecordNames { get; init; } =
        new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> BehaviorNames { get; init; } =
        new Dictionary<int, string>();

    /// <summary>
    /// TaxonId til populærnavn på bokmål. Se
    /// <see cref="ExportColumnRegistry.PopularNameLanguage"/> for hvorfor denne
    /// kommer fra TaxonPopularName og ikke fra Taxon.PreferredPopularName.
    /// </summary>
    public IReadOnlyDictionary<int, string> PopularNames { get; init; } =
        new Dictionary<int, string>();

    /// <summary>Rekke, orden og familie, slått opp i taksonhierarkiet.</summary>
    public TaxonAncestorNames? Ancestors { get; init; }

    /// <summary>
    /// Basis-URL til Artskart uten etterfølgende skråstrek, f.eks.
    /// «https://artskart3.artsdatabanken.no».
    /// </summary>
    public string WebAppBaseUrl { get; init; } = "";
}

/// <summary>Data som hentes per batch, fordi de henger på lokaliteten.</summary>
public sealed class ExportBatch
{
    public static ExportBatch Empty { get; } = new();

    public IReadOnlyDictionary<int, ExportLocationData> Locations { get; init; } =
        new Dictionary<int, ExportLocationData>();
}

/// <summary>
/// Områdenavn og geometri for én lokalitet.
///
/// Områdene er kommaseparert fordi en lokalitet kan ligge i flere: et polygon kan
/// krysse en kommunegrense, og et funn kan ligge i flere verneområder samtidig —
/// målt 4 176 distinkte verneområdekombinasjoner. Gamle Artskart tok TOP(1) og
/// skjulte dermed resten.
///
/// WKT-en beregnes én gang per lokalitet, ikke per rad: mange funn deler samme
/// store polygon, og forenklingen for Excel er dyr. <see cref="GeometryWkt"/> er
/// den fulle verdien CSV-en får; <see cref="ExcelGeometryWkt"/> og
/// <see cref="ExcelGeometryNote"/> gjelder bare xlsx-utgaven.
/// </summary>
public sealed record ExportLocationData(
    string? Municipalities,
    string? Counties,
    string? RestrictedAreas,
    string? GeometryWkt = null,
    string? ExcelGeometryWkt = null,
    string? ExcelGeometryNote = null)
{
    public static ExportLocationData Create(
        string? municipalities, string? counties, string? restrictedAreas, Geometry? geometry)
    {
        if (geometry is null)
        {
            return new ExportLocationData(municipalities, counties, restrictedAreas);
        }

        var fullWkt = geometry.AsText();
        var (excelWkt, excelNote) = ExcelCellFitter.FitGeometry(geometry, fullWkt);
        return new ExportLocationData(municipalities, counties, restrictedAreas, fullWkt, excelWkt, excelNote);
    }
}

public sealed record ExportOrganization(string Name, string? Code, string? ExternalId);

public sealed record ExportTaxon(
    int ExternalTaxonId,
    int ValidScientificNameId,
    string? ValidScientificName,
    string? Authorship,
    int TaxonRankId,
    int ParentTaxonId = 0)
{
    /// <summary>
    /// Som i observasjonsdetaljene: importerte taksonnøkler er Artsdatabankens
    /// offentlige ID-er så lenge ExternalTaxonId ikke er fylt (0), og navnet er
    /// lagret med &lt;i&gt;-tagger for visning.
    /// </summary>
    public static ExportTaxon Create(
        int taxonId,
        int externalTaxonId,
        int validScientificNameId,
        string? validScientificName,
        string? authorship,
        int taxonRankId,
        int parentTaxonId = 0) =>
        new(
            externalTaxonId > 0 ? externalTaxonId : taxonId,
            validScientificNameId,
            validScientificName?.Replace("<i>", "").Replace("</i>", ""),
            authorship,
            taxonRankId,
            parentTaxonId);
}

/// <summary>
/// Slår opp rekke, orden og familie for et takson, og husker svaret.
///
/// Går oppover i eksportens eget taksonoppslag og ikke i ITaxonHierarchyService,
/// som utelater slettede taksa. Et funn på et slettet takson, eller med en slettet
/// forfar i kjeden, ville da fått vitenskapelig navn men tomme rangkolonner.
///
/// Uten hukommelsen går hvert oppslag oppover foreldrekjeden på nytt — én
/// kjedevandring per rad, i en eksport som kan være 500 000 rader. Antall
/// DISTINKTE taksa er derimot begrenset av tabellen: 180 087.
/// </summary>
public sealed class TaxonAncestorNames
{
    /// <summary>TaxonRankId for rekke. «Rekke» er phylum, ikke klasse.</summary>
    public const int PhylumRankId = 3;

    public const int OrderRankId = 11;
    public const int FamilyRankId = 15;

    private readonly IReadOnlyDictionary<int, ExportTaxon> _taxa;
    private readonly Dictionary<int, Names> _cache = [];

    public TaxonAncestorNames(IReadOnlyDictionary<int, ExportTaxon> taxa) => _taxa = taxa;

    /// <summary>
    /// Taksonet selv teller med: er funnet bestemt til familie, er familien
    /// taksonets eget navn.
    /// </summary>
    public Names Get(int taxonId)
    {
        if (_cache.TryGetValue(taxonId, out var names)) return names;

        string? phylum = null, order = null, family = null;
        var visited = new HashSet<int>();
        var currentId = taxonId;

        // visited beskytter mot sykluser i foreldrekjeden
        while (currentId != 0 && visited.Add(currentId) && _taxa.TryGetValue(currentId, out var taxon))
        {
            switch (taxon.TaxonRankId)
            {
                case PhylumRankId: phylum ??= taxon.ValidScientificName; break;
                case OrderRankId: order ??= taxon.ValidScientificName; break;
                case FamilyRankId: family ??= taxon.ValidScientificName; break;
            }

            currentId = taxon.ParentTaxonId;
        }

        names = new Names(phylum, order, family);
        _cache[taxonId] = names;
        return names;
    }

    public readonly record struct Names(string? Phylum, string? Order, string? Family);
}

/// <summary>
/// Hva de valgte kolonnene krever at eksporten henter. Lar en eksport uten
/// geometrikolonne slippe å dra polygonene gjennom nettverket — målt 6,27 MB for
/// 4 495 geometrier, og verste enkeltgeometri er 693 600 tegn.
/// </summary>
public sealed record ExportDataRequirements(
    bool Detail,
    bool Taxon,
    bool TaxonGroup,
    bool Category,
    bool BasisOfRecord,
    bool Behavior,
    bool Organization,
    bool PopularName,
    bool Ancestors,
    bool LocationAreas,
    bool Geometry);
