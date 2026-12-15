using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Felles filteregenskaper delt mellom Location- og Observation-søk.
/// Brukes av ApplyCommonFilters i SearchRepository for å unngå duplisert filterlogikk.
/// </summary>
public interface IObservationFilter
{
    int[]? TaxonGroupIds { get; }
    int[]? TaxonIds { get; }

    /// <summary>
    /// Om TaxonIds også treffer underliggende taksa. Av: bare observasjoner bestemt
    /// til nøyaktig det valgte taksonet.
    /// </summary>
    bool IncludeDescendantTaxa { get; }

    int[]? CategoryIds { get; }
    int[]? OrganizationIds { get; }
    string[]? MunicipalityIds { get; }
    string[]? CountyIds { get; }
    string[]? RestrictedAreaIds { get; }
    string[]? OceanAreaIds { get; }

    /// <summary>
    /// Matrikkelnummer (f.eks. 1101-1/2). OR-es med de andre områdefiltrene.
    /// Slås opp mot Kartverket og blir til lokasjoner via ICadastralUnitService.
    /// </summary>
    string[]? CadastralUnitIds { get; }

    /// <summary>
    /// Historiske fylker, kommuner og havområder (Area.Id for områder med
    /// IsCurrent = 0). OR-es med de andre områdefiltrene. Slås opp via lokasjonene i
    /// HistoricalAreaLocation, ikke via ObservationEntityIndex.
    /// </summary>
    int[]? HistoricalAreaIds { get; }

    /// <summary>
    /// Egendefinert område tegnet i kartet, som WKT-polygon i EPSG:25833. AND-es med
    /// resten av filteret, også de andre områdefiltrene: bare funn på lokasjoner som
    /// snitter flaten. Blir til lokasjoner via ICustomAreaService.
    /// </summary>
    string? CustomAreaWkt { get; }

    int[]? BehaviorIds { get; }
    int[]? BasisOfRecordIds { get; }
    int? RegistrationStatusId { get; }
    CoordinatePrecisionDto? CoordinatePrecision { get; }
    PeriodDto? Period { get; }
    /// <summary>
    /// Datasett — Organization med OrganizationTypeId = 2. Velges i typeahead.
    /// </summary>
    int[]? DatasetOrgIds { get; }

    /// <summary>
    /// Snur DatasetOrgIds til «alle unntatt disse». Funn uten datasett er da med.
    /// </summary>
    bool ExcludeDatasets { get; }

    /// <summary>
    /// Prosjekt — Organization med OrganizationTypeId = 3. Velges i typeahead.
    /// </summary>
    int[]? ProjectOrgIds { get; }

    /// <summary>
    /// Observasjoner valgt direkte, i praksis fra katalognummer-typeaheaden.
    ///
    /// Katalognummer er tilnærmet unikt (54,7M distinkte verdier over 61M
    /// observasjoner), så oppslaget skjer i endepunktet og filteret får IDer.
    /// Filterspørringen slipper dermed strengsammenligning helt — det var
    /// `LIKE '%x%'` mot 61M rader som gjorde dette filteret 18-21 sekunder.
    /// Verste fanout på én verdi er 675 observasjoner, så listen er alltid kort.
    /// </summary>
    int[]? ObservationIds { get; }

    bool? WithImages { get; }

    /// <summary>
    /// Taggen AnnotatedChanges, ikke HasAnnotations-kolonnen. Kolonnen tar også med
    /// observasjoner som har en annotering uten at noe ble endret.
    /// </summary>
    bool? ChangedByAnnotation { get; }

    /// <summary>
    /// Funn skjult av annotering. Exclude er standardutvalget og regnes ikke som et
    /// aktivt filter.
    /// </summary>
    HiddenObservationFilter HiddenObservations { get; }

    /// <summary>
    /// Taggen Sensitive. Søket skal aldri røre SensitiveObservationData.
    /// </summary>
    bool? Sensitive { get; }

    /// <summary>
    /// Taggen UnsureIdentification. true = usikker artsbestemmelse; false = sikker,
    /// altså fravær av taggen. Ikke det samme som taggen Validated.
    /// </summary>
    bool? UncertainIdentification { get; }

    /// <summary>
    /// Taggen Unspontaneus. true = innført forekomst; false = naturlig, altså fravær
    /// av taggen. Navnet følger domenet fordi taggnavnet er feilstavet.
    /// </summary>
    bool? Introduced { get; }
}
