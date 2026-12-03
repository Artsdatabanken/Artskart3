using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.Services;

/// <summary>
/// Register over alle kolonner som kan eksporteres, med visningsnavn og standardvalg.
///
/// STANDARDVALGET ER HELE EKSPORTEN I DAG
/// Klienten sender tom kolonneliste (se ExportService i webappen), og eksporten
/// faller da tilbake på <see cref="GetDefaultColumnNames"/>. Rekkefølgen her er
/// altså rekkefølgen i filen, og de 68 første kolonnene er rapportsettet slik det
/// er bestilt. Kolonnene etter dem kan velges, men kommer ikke med av seg selv —
/// de er beholdt slik at ingenting som fantes før er borte.
///
/// NAVNENE ER LAGRET DATA
/// CsvExportJob.SelectedColumns er JSON med kolonnenavnene fra denne listen. Et
/// navn som forsvinner filtreres bort av ExportService, og en jobb som mister alle
/// kolonnene sine faller tilbake på standardsettet — altså ingen feil, men en
/// gammel jobb kan gi et annet resultat enn da den ble lagret.
/// </summary>
public class ExportColumnRegistry
{
    /// <summary>
    /// Excel tar maksimalt 32 767 tegn i en celle. Geometrier og noen få
    /// AssociatedReferences går over; se ExportService i workeren for hva som
    /// skjer med dem.
    /// </summary>
    public const int ExcelMaxCellLength = 32767;

    public const string GeometryColumn = "Geometry";
    public const string GeometryNoteColumn = "GeometryNote";

    /// <summary>
    /// Språkkoden i TaxonPopularName er «nb-NO», ikke «nb». 44 476 rader har den,
    /// 39 800 av dem er merket Preferred.
    ///
    /// HVORFOR TaxonPopularName OG IKKE Taxon.PreferredPopularName
    /// De er nesten samme data: 180 087 taksa, og de to er uenige om 181 av dem
    /// (162 har navn bare på Taxon, 19 har ulik verdi). Valget er tatt bevisst på
    /// TaxonPopularName fordi den har språk, og eksporten ber om bokmål.
    ///
    /// 153 taksa har MER ENN ETT Preferred-navn på bokmål, så oppslaget må ha en
    /// bestemt vinner — ellers varierer eksporten mellom kjøringer. Vinneren er
    /// den som sist ble lagt inn i databasen, altså høyeste Id.
    /// </summary>
    public const string PopularNameLanguage = "nb-NO";

    private static readonly List<ExportColumnDefinition> Columns =
    [
        // ---- Rapportsettet, i bestilt rekkefølge -------------------------------
        Col("Status", "Status", true),
        Col("PopularName", "Populærnavn", true),
        Col("ScientificName", "Vitenskapelig navn", true),
        Col("ScientificNameId", "VitenskapeligNavneId", true),
        Col("Author", "Autor", true),
        Col("ExternalTaxonId", "TaxonID", true),
        Col("Family", "Familie", true),
        Col("Order", "Orden", true),
        Col("Phylum", "Rekke", true),
        Col("ScientificNameRank", "ArtRang", true),
        Col("TaxonGroup", "Artsgruppe", true),
        Col("DateTimeCollected", "Funndato", true),
        Col("DatetimeIdentified", "Identifikasjonsdato", true),
        Col("DateLastModified", "Endringsdato", true),
        Col("Detail.EventTime", "Tidspunkt", true),
        Col("Category", "Kategori", true),
        Col("BasisOfRecord", "Funntype", true),
        Col("Detail.IndividualCount", "Antall", true),
        Col("Detail.Notes", "Notater", true),
        Col("Detail.Habitat", "Habitat", true),
        Col("Detail.Sex", "Kjønn", true),
        Col("Detail.CollectingMethod", "Innsamlingsmetode", true),
        Col("Behavior", "Aktivitet", true),
        Col("Detail.Collector", "Rapportør/observatør", true),
        Col("Detail.IdentifiedBy", "Artsbestemt av", true),
        Col("Validated", "Validert", true),
        Col("Detail.Locality", "Lokalitet", true),
        Col("Longitude", "Øst", true),
        Col("Latitude", "Nord", true),
        Col("East", "UTM 33 Øst", true),
        Col("North", "UTM 33 Nord", true),
        Col(GeometryColumn, "Geometri", true),
        Col(GeometryNoteColumn, "Geometri forenklet", true),
        Col("CoordinatePrecisionInMeters", "Koordinatpresisjon", true),
        Col("Detail.MaximumElevationInMeters", "Maks høyde over havet", true),
        Col("Detail.MinimumElevationInMeters", "Min høyde over havet", true),
        Col("Detail.VerbatimDepth", "Dybde", true),
        Col("Detail.GeoreferenceRemarks", "Georeferanse kommentar", true),
        Col("Municipality", "Kommune", true),
        Col("County", "Fylke", true),
        Col("RestrictedArea", "Verneområde", true),
        Col("PublisherName", "Dataleverandør", true),
        Col("PublisherId", "DataleverandørID", true),
        Col("DatasetName", "Datasett", true),
        Col("DatasetId", "DatasettID", true),
        Col("CollectionCode", "Samlingskode", true),
        Col("CatalogNumber", "Katalognummer", true),
        Col("Detail.OtherCatalogNumbers", "Andre katalognummer", true),
        Col("OccurrenceId", "OccurrenceId", true),
        Col("InstitutionCode", "InstitutionCode", true),
        Col("NodeId", "NordID", true),
        Col("Detail.FieldNumber", "FeltID", true),
        Col("Detail.RecordNumber", "Intern dataid", true),
        Col("Introduced", "Uspontan", true),
        Col("QualityIssue", "Kvalitetsproblemer", true),
        Col("UncertainIdentification", "Usikker artsbestemmelse", true),
        Col("HasErrors", "Har kvalitetsproblemer", true),
        Col("HasMediaFiles", "Bildedokumentasjon", true),
        Col("Annotation", "Annotering", true),
        Col("Sensitive", "Sensitive data", true),
        Col("Detail.MeasurementMethod", "Målemetode", true),
        Col("Detail.Preparations", "Prepareringsmetode", true),
        Col("Detail.RelatedResourceId", "Relaterte ressurser", true),
        Col("Detail.RelationshipOfResource", "Type kobling til ressurs", true),
        Col("Detail.DynamicProperties", "Dynamiske egenskaper", true),
        Col("DetailsUrl", "Link til funndetaljer", true),
        Col("GbifUrl", "Link til funndetaljer GBIF", true),
        Col("SourceUrl", "Link til funndetaljer hos kilde", true),

        // ---- Kan velges, men er ikke med i standardsettet ---------------------
        //
        // ProjectName og ProjectId er det ObservationDetails kaller DatasetName og
        // DatasetId. Navnet der er fra før 1. september 2026, da organisasjonstype 3
        // het «Dataset»; i dag heter den Project. Verdiene er prosjektnavn («clo -
        // ebird», «NOF OA»), ikke GBIF-datasett, og 47,3 av 61 millioner rader er
        // NULL. Kolonnene het «Datasett» i den forrige utgaven av dette registeret
        // — de står her under riktig navn så dataene ikke forsvinner.
        Col("Id", "Intern Id"),
        Col("ProxyId", "ProxyId"),
        Col("ProjectName", "Prosjekt"),
        Col("ProjectId", "Prosjekt-ID"),
        Col("MatchedScientificNameId", "Matchet vitenskapelig navn-ID"),
        Col("TaxonId", "Takson-ID (intern)"),
        Col("TaxonGroupId", "Taksongruppe-ID"),
        Col("CategoryId", "Kategori-ID"),
        Col("BasisOfRecordId", "Funntype-ID"),
        Col("CategoryName", "Kategorinavn"),
        Col("DateTimeRecordImported", "Importert"),
        Col("Detail.DateTimeCollectedStr", "Funndato som oppgitt"),
        Col("Detail.TypeStatus", "Typestatus"),
        Col("YearCollected", "Innsamlingsår"),
        Col("MonthCollected", "Innsamlingsmåned"),
        Col("HasAnnotations", "Har annoteringer"),
        Col("ChangedByAnnotation", "Endret av annotering"),
        Col("Blocked", "Skjult av annotering"),
        Col("GbifId", "GbifId"),
        Col("ObservationQualityTypeId", "Kvalitetstype-ID"),
    ];

    public IReadOnlyList<ExportColumnDefinition> GetAllColumns() => Columns;

    public List<string> GetDefaultColumnNames() =>
        Columns.Where(c => c.IsDefaultSelected).Select(c => c.Name).ToList();

    private static readonly Dictionary<string, string> CanonicalNames =
        Columns.ToDictionary(c => c.Name, c => c.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gir kolonnenavnene slik de står i <see cref="Columns"/>, uansett store og små
    /// bokstaver i forespørselen, og dropper ukjente navn. Verdioppslaget og
    /// overskriftene sammenligner eksakt, så «family» måtte ellers gitt en tom kolonne.
    /// </summary>
    public List<string> NormalizeColumnNames(IEnumerable<string> columns) =>
        columns
            .Select(c => CanonicalNames.GetValueOrDefault(c))
            .OfType<string>()
            .ToList();

    /// <summary>
    /// Hva de valgte kolonnene krever at eksporten henter. Et oppslag som ingen
    /// kolonne spør om skal ikke lastes — geometrien særlig, som er den dyre.
    /// </summary>
    public static ExportDataRequirements GetRequirements(IEnumerable<string> columns)
    {
        var selected = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool Any(params string[] names) => names.Any(selected.Contains);

        var ancestors = Any("Family", "Order", "Phylum");

        // Rekke, orden og familie slås opp i det samme taksonoppslaget.
        var taxon = ancestors || Any("PopularName", "ScientificName", "ScientificNameId", "Author",
            "ExternalTaxonId", "ScientificNameRank");

        // SourceUrl, ProjectName og ProjectId leser fra ObservationDetail uten å hete
        // «Detail.» — de har navn etter hva de BETYR, ikke etter hvor de ligger. Uten
        // dem her ville en eksport med bare «Link til funndetaljer hos kilde» fått
        // tomme celler, siden ObservationDetail da ikke blir med i spørringen.
        var detail = selected.Any(c => c.StartsWith("Detail.", StringComparison.OrdinalIgnoreCase))
                     || Any("SourceUrl", "ProjectName", "ProjectId");

        return new ExportDataRequirements(
            Detail: detail,
            Taxon: taxon,
            TaxonGroup: Any("TaxonGroup"),
            Category: Any("Category", "CategoryName"),
            BasisOfRecord: Any("BasisOfRecord"),
            Behavior: Any("Behavior"),
            Organization: Any("PublisherName", "PublisherId", "DatasetName", "DatasetId",
                "InstitutionCode", "CollectionCode"),
            PopularName: Any("PopularName"),
            Ancestors: ancestors,
            LocationAreas: Any("Municipality", "County", "RestrictedArea"),
            // Merknaden beskriver forenklingen av Geometri-cellen og har ingen
            // verdi alene, så den alene skal ikke dra geometrien med.
            Geometry: Any(GeometryColumn));
    }

    /// <summary>
    /// Henter verdien for en gitt kolonne fra en observasjon.
    /// </summary>
    /// <param name="observation">Observasjonen verdien hentes fra.</param>
    /// <param name="columnName">Kolonnenavnet, slik det står i <see cref="Columns"/>.</param>
    /// <param name="context">
    /// Oppslag og batchdata. Mangler et oppslag — fordi kolonnen ikke var valgt da
    /// kravene ble regnet ut, eller fordi raden peker på noe som ikke finnes — blir
    /// cellen tom i stedet for at eksporten feiler.
    /// </param>
    public static object? GetValue(Observation observation, string columnName, ExportRowContext context)
    {
        var lookups = context.Lookups;

        return columnName switch
        {
            // Takson
            "Status" => StatusText(observation.RegistrationStatusId),
            "PopularName" => lookups.PopularNames.GetValueOrDefault(observation.TaxonId),
            "ScientificName" => Taxon(lookups, observation)?.ValidScientificName,
            "ScientificNameId" => Taxon(lookups, observation)?.ValidScientificNameId,
            "Author" => Taxon(lookups, observation)?.Authorship,
            "ExternalTaxonId" => Taxon(lookups, observation)?.ExternalTaxonId,
            "Family" => lookups.Ancestors?.Get(observation.TaxonId).Family,
            "Order" => lookups.Ancestors?.Get(observation.TaxonId).Order,
            "Phylum" => lookups.Ancestors?.Get(observation.TaxonId).Phylum,
            "ScientificNameRank" => RankName(Taxon(lookups, observation)?.TaxonRankId),
            "TaxonGroup" => lookups.TaxonGroupNames.GetValueOrDefault(observation.TaxonGroupId),

            // Tid
            "DateTimeCollected" => observation.DateTimeCollected,
            "DatetimeIdentified" => observation.DatetimeIdentified,
            "DateLastModified" => observation.DateLastModified,
            "DateTimeRecordImported" => observation.DateTimeRecordImported,
            "YearCollected" => observation.YearCollected,
            "MonthCollected" => observation.MonthCollected,

            // Klassifisering
            "Category" => observation.CategoryId is { } categoryId
                ? lookups.CategoryCodes.GetValueOrDefault(categoryId)
                : null,
            "BasisOfRecord" => lookups.BasisOfRecordNames.GetValueOrDefault(observation.BasisOfRecordId),
            "Behavior" => observation.BehaviorId is { } behaviorId
                ? lookups.BehaviorNames.GetValueOrDefault(behaviorId)
                : null,

            // Sted
            "Longitude" => observation.Longitude,
            "Latitude" => observation.Latitude,
            "East" => observation.East,
            "North" => observation.North,
            GeometryColumn => Location(context, observation)?.GeometryWkt,

            // Fylles av eksporten, ikke herfra: merknaden gjelder bare Excel-utgaven
            // av raden, og CSV-en får full geometri. Se ExportService i workeren.
            GeometryNoteColumn => null,

            "CoordinatePrecisionInMeters" => observation.CoordinatePrecisionInMeters,
            "Municipality" => Location(context, observation)?.Municipalities,
            "County" => Location(context, observation)?.Counties,
            "RestrictedArea" => Location(context, observation)?.RestrictedAreas,

            // Opphav
            "PublisherName" => Organization(lookups, observation.InstitutionOrgId)?.Name,
            "PublisherId" => Organization(lookups, observation.InstitutionOrgId)?.ExternalId,
            "DatasetName" => Organization(lookups, observation.DatasetOrgId)?.Name,
            "DatasetId" => Organization(lookups, observation.DatasetOrgId)?.ExternalId,
            "InstitutionCode" => Organization(lookups, observation.InstitutionOrgId)?.Code,
            "CollectionCode" => Organization(lookups, observation.DatasetOrgId)?.Code,
            "CatalogNumber" => observation.CatalogNumber,
            "OccurrenceId" => observation.OccurrenceId,
            "NodeId" => observation.NodeId,

            // Flagg
            "Validated" => YesNo(observation.Validated),
            "Introduced" => YesNo(observation.Introduced),
            "QualityIssue" => YesNo(observation.QualityIssue),
            "UncertainIdentification" => YesNo(observation.UncertainIdentification),
            "HasErrors" => YesNo(observation.HasErrors),
            "HasMediaFiles" => YesNo(observation.HasMediaFiles),
            "Sensitive" => YesNo(observation.Sensitive),
            "Annotation" => AnnotationText(observation),
            "HasAnnotations" => YesNo(observation.HasAnnotations),
            "ChangedByAnnotation" => YesNo(observation.ChangedByAnnotation),
            "Blocked" => YesNo(observation.HiddenByAnnotation),

            // Lenker
            "DetailsUrl" => DetailsUrl(lookups.WebAppBaseUrl, observation.Id),
            "GbifUrl" => observation.GbifId is { } gbifId
                ? $"https://www.gbif.org/occurrence/{gbifId}"
                : null,
            "SourceUrl" => observation.ObservationDetail?.AssociatedReferences,

            // Interne ID-er
            "Id" => observation.Id,
            "ProxyId" => observation.ProxyId,
            "TaxonId" => observation.TaxonId,
            "TaxonGroupId" => observation.TaxonGroupId,
            "CategoryId" => observation.CategoryId,
            "CategoryName" => observation.CategoryId is { } categoryNameId
                ? lookups.CategoryNames.GetValueOrDefault(categoryNameId)
                : null,
            "BasisOfRecordId" => observation.BasisOfRecordId,
            "MatchedScientificNameId" => observation.MatchedScientificNameId,
            "GbifId" => observation.GbifId,
            "ObservationQualityTypeId" => observation.ObservationQualityTypeId,

            // ObservationDetail
            "Detail.Collector" => observation.ObservationDetail?.Collector,
            "Detail.IndividualCount" => observation.ObservationDetail?.IndividualCount,
            "Detail.Notes" => observation.ObservationDetail?.Notes,
            "Detail.IdentifiedBy" => observation.ObservationDetail?.IdentifiedBy,
            "Detail.Locality" => observation.ObservationDetail?.Locality,
            "Detail.Habitat" => observation.ObservationDetail?.Habitat,
            "Detail.Sex" => observation.ObservationDetail?.Sex,
            "Detail.CollectingMethod" => observation.ObservationDetail?.CollectingMethod,
            "Detail.RecordNumber" => observation.ObservationDetail?.RecordNumber,
            "Detail.FieldNumber" => observation.ObservationDetail?.FieldNumber,
            "Detail.MeasurementMethod" => observation.ObservationDetail?.MeasurementMethod,
            "Detail.GeoreferenceRemarks" => observation.ObservationDetail?.GeoreferenceRemarks,
            "Detail.Preparations" => observation.ObservationDetail?.Preparations,
            "Detail.OtherCatalogNumbers" => observation.ObservationDetail?.OtherCatalogNumbers,
            "Detail.RelatedResourceId" => observation.ObservationDetail?.RelatedResourceId,
            "Detail.RelationshipOfResource" => observation.ObservationDetail?.RelationshipOfResource,
            "Detail.TypeStatus" => observation.ObservationDetail?.TypeStatus,
            "Detail.EventTime" => observation.ObservationDetail?.EventTime,
            "Detail.MaximumElevationInMeters" => observation.ObservationDetail?.MaximumElevationInMeters,
            "Detail.MinimumElevationInMeters" => observation.ObservationDetail?.MinimumElevationInMeters,
            "Detail.VerbatimDepth" => observation.ObservationDetail?.VerbatimDepth,
            "Detail.DynamicProperties" => observation.ObservationDetail?.DynamicProperties,
            "Detail.DateTimeCollectedStr" => observation.ObservationDetail?.DateTimeCollectedStr,
            "ProjectName" => observation.ObservationDetail?.DatasetName,
            "ProjectId" => observation.ObservationDetail?.DatasetId,

            _ => null
        };
    }

    public static string DetailsUrl(string baseUrl, int observationId) =>
        $"{baseUrl.TrimEnd('/')}/?observationId={observationId}";

    private static ExportTaxon? Taxon(ExportLookups lookups, Observation observation) =>
        lookups.Taxa.GetValueOrDefault(observation.TaxonId);

    private static ExportOrganization? Organization(ExportLookups lookups, int? organizationId) =>
        organizationId is { } id ? lookups.Organizations.GetValueOrDefault(id) : null;

    private static ExportLocationData? Location(ExportRowContext context, Observation observation) =>
        observation.LocationId is { } id ? context.Batch.Locations.GetValueOrDefault(id) : null;

    private static string YesNo(bool value) => value ? "Ja" : "Nei";

    private static string StatusText(byte registrationStatusId) =>
        (RegistrationStatus)registrationStatusId switch
        {
            RegistrationStatus.Found => "Funn",
            RegistrationStatus.Absent => "Ikke funnet",
            RegistrationStatus.NotRecovered => "Ikke gjenfunnet",
            _ => ""
        };

    /// <summary>
    /// «Skjult» er HiddenByAnnotation (taggen Blocked), «endret» er AnnotatedChanges.
    /// Begrepene er hentet fra gamle Artskart, der etikettene er «Funnet skjult av
    /// annotering» og «Skjult av annoteringer» (resource.js / config.js).
    ///
    /// HasAnnotations brukes IKKE her. Den er sann også for annoteringer som ikke
    /// endret eller skjulte noe — 135 462 rader mot 133 357 for AnnotatedChanges —
    /// og en kolonne som sier «endret» om de 2 105 ville vært feil. Den finnes som
    /// egen valgbar kolonne for den som vil ha den.
    /// </summary>
    private static string AnnotationText(Observation observation) =>
        (observation.HiddenByAnnotation, observation.ChangedByAnnotation) switch
        {
            (true, true) => "Skjult og endret",
            (true, false) => "Skjult",
            (false, true) => "Endret",
            _ => ""
        };

    /// <summary>
    /// TaxonRank.Name i databasen er latinsk («species», «family»). Eksporten skal
    /// ha norsk, og navnene er de samme som grensesnittet bruker — hold listen i
    /// synk med «search.rank» i no.json.
    ///
    /// Rang 26 (notSet) gir tom celle: «Ikke satt» ville sett ut som en verdi.
    /// </summary>
    private static string? RankName(int? taxonRankId) => taxonRankId switch
    {
        1 => "Rike",
        2 => "Underrike",
        3 => "Rekke",
        4 => "Underrekke",
        5 => "Overklasse",
        6 => "Klasse",
        7 => "Underklasse",
        8 => "Infraklasse",
        9 => "Kohort",
        10 => "Overorden",
        11 => "Orden",
        12 => "Underorden",
        13 => "Infraorden",
        14 => "Overfamilie",
        15 => "Familie",
        16 => "Underfamilie",
        17 => "Tribus",
        18 => "Undertribus",
        19 => "Slekt",
        20 => "Underslekt",
        21 => "Seksjon",
        22 => "Art",
        23 => "Underart",
        24 => "Varietet",
        25 => "Form",
        _ => null
    };

    private static ExportColumnDefinition Col(string name, string displayName, bool isDefault = false) =>
        new() { Name = name, DisplayName = displayName, IsDefaultSelected = isDefault };
}
