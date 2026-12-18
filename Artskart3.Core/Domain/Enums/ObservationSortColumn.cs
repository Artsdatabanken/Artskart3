using System.Text.Json.Serialization;

namespace Artskart3.Core.Domain.Enums;

/// <summary>Kolonnene listevisningen kan sorteres på.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObservationSortColumn>))]
public enum ObservationSortColumn
{
    Date = 0,
    RegistrationStatus,
    PopularName,
    ScientificName,
    Author,
    TaxonGroup,
    Category,
    BasisOfRecord,
    IndividualCount,
    Behavior,
    Collector,
    Locality,
    CoordinatePrecision,
    Municipality,
    County,
    Institution,
    Dataset,
}

public static class ObservationSortColumnExtensions
{
    /// <summary>
    /// Kolonner der bare klienten kjenner rekkefølgen eller navnene som vises. Klienten må da sende
    /// rekkefølgen, se <see cref="Application.DTOs.ObservationSortDto.ValueOrder"/>.
    /// </summary>
    public static bool NeedsValueOrder(this ObservationSortColumn column) => column is
        ObservationSortColumn.RegistrationStatus
        or ObservationSortColumn.Category
        or ObservationSortColumn.BasisOfRecord
        or ObservationSortColumn.Behavior;
}
