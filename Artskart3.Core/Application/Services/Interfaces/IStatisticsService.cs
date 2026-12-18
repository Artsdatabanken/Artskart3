using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Services.Interfaces;

/// <summary>Tabellene i statistikkfanen. Tallene følger filteret, ikke kartutsnittet.</summary>
public interface IStatisticsService
{
    /// <summary>År, dataleverandører og artsgrupper.</summary>
    Task<StatisticsOverviewDto> GetOverviewAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Én side av artene. Uten sortering kommer de med flest registreringer først.</summary>
    Task<StatisticsSpeciesPageDto> GetSpeciesAsync(
        IObservationFilter filter, int skip, int take, StatisticsSpeciesSort? sort = null,
        CancellationToken cancellationToken = default);
}
