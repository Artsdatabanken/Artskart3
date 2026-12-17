using System.Text.Json.Serialization;

namespace Artskart3.Core.Domain.Enums;

/// <summary>Kolonnene artstabellen i statistikkfanen kan sorteres på.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StatisticsSpeciesSortColumn>))]
public enum StatisticsSpeciesSortColumn
{
    Count = 0,
    PopularName,
    ScientificName,
    Author,
    Category,
}
