namespace Artskart3.Core.Application.Maintenance;

/// <summary>
/// Hvilke tellebuffere som var klare før importen ugyldiggjorde dem: <c>Status = 'Ready'</c>
/// og bygget med skjemaversjonen koden forventer.
/// </summary>
public sealed record CountCacheReadiness(bool Area, bool Location, bool Facet)
{
    public static CountCacheReadiness None { get; } = new(false, false, false);
}
