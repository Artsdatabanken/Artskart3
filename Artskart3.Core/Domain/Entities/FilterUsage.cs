namespace Artskart3.Core.Domain.Entities;

/// <summary>
/// Hvor ofte en kombinasjon av filtertyper ble tatt i bruk en dag, og hvor ofte brukeren ble
/// stående på den. Se <see cref="Application.Services.ObservationFilterTypes"/> for nøkkelen.
/// </summary>
public class FilterUsage
{
    /// <summary>Datoen i UTC, som <see cref="SlowQueryLog.OccurredAt"/>.</summary>
    public DateOnly Day { get; set; }
    public string FilterTypes { get; set; } = null!;
    public int AppliedCount { get; set; }
    public int UsedCount { get; set; }
}
