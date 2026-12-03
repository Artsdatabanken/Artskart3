namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Filteret fasett-aggregeringene kjører med, med alle lokasjonsoppslag gjort på forhånd.
///
/// Oppslagene kan bruke forespørselens DbContext, som ikke tåler parallelle kall. De må
/// derfor være ferdige før aggregeringene starter, og svaret deles av alle.
/// </summary>
/// <param name="Filter">Filteret, med det egendefinerte området delt opp når det lar seg gjøre.</param>
/// <param name="ListedLocationIds">Matrikkelenhetene, eller kanten til et oppdelt område. OR-es med områdene.</param>
/// <param name="HistoricalAreaIds">Historiske områder. OR-es med områdene.</param>
/// <param name="CustomAreaLocationIds">Et egendefinert område som ikke er delt opp. AND-es med resten.</param>
public sealed record ResolvedFacetFilter(
    IObservationFilter Filter,
    int[]? ListedLocationIds = null,
    int[]? HistoricalAreaIds = null,
    int[]? CustomAreaLocationIds = null);
