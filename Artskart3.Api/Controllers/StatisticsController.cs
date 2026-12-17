using Artskart3.Api.Filters;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Artskart3.Api.Controllers;

/// <summary>
/// Tabellene i statistikkfanen. Tallene følger filteret, ikke kartutsnittet.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
// Samme kø som fasett-tallene: begge venter på FacetQueryLimiter.
[EnableRateLimiting(SearchConstants.FacetCountRateLimitPolicy)]
public class StatisticsController(
    IStatisticsService statisticsService,
    ICustomAreaService customAreas,
    ILogger<StatisticsController> logger) : ControllerBase
{
    /// <summary>Registreringer per år, per dataleverandør og per artsgruppe.</summary>
    [HttpPost("Overview")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    [ProducesResponseType(typeof(StatisticsOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<StatisticsOverviewDto>> GetOverview(
        [FromBody] ObservationSearchFilterDto? filter = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(filter, f => statisticsService.GetOverviewAsync(f, cancellationToken), cancellationToken);

    /// <summary>Én side av artene. Arter uten verdi i kolonnen det sorteres på, kommer sist.</summary>
    [HttpPost("Species")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    [ProducesResponseType(typeof(StatisticsSpeciesPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<StatisticsSpeciesPageDto>> GetSpecies(
        [FromQuery] int skip = 0,
        [FromQuery] int take = SearchConstants.DefaultStatisticsSpeciesPageSize,
        [FromBody] ObservationSearchFilterDto? filter = null,
        [FromQuery] StatisticsSpeciesSortColumn sortBy = StatisticsSpeciesSortColumn.Count,
        [FromQuery] bool descending = true,
        [FromQuery] int[]? categoryOrder = null,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0)
            return BadRequest(new { error = "skip must be 0 or greater." });

        if (take < 1 || take > SearchConstants.MaxStatisticsSpeciesPageSize)
            return BadRequest(new { error = $"take must be between 1 and {SearchConstants.MaxStatisticsSpeciesPageSize}." });

        if (!Enum.IsDefined(sortBy))
            return BadRequest(new { error = "sortBy is not a sortable column." });

        if (categoryOrder?.Length > SearchConstants.MaxFilterArraySize)
            return BadRequest(new { error = $"categoryOrder can contain at most {SearchConstants.MaxFilterArraySize} items." });

        var sort = new StatisticsSpeciesSort(sortBy, descending, categoryOrder);
        return await RunAsync(
            filter, f => statisticsService.GetSpeciesAsync(f, skip, take, sort, cancellationToken), cancellationToken);
    }

    private async Task<ActionResult<T>> RunAsync<T>(
        ObservationSearchFilterDto? filter,
        Func<ObservationSearchFilterDto, Task<T>> count,
        CancellationToken cancellationToken)
    {
        filter ??= new ObservationSearchFilterDto();

        if (ObservationFilterValidator.GetError(filter) is { } error)
            return BadRequest(new { error });

        try
        {
            if (await ObservationFilterValidator.GetCustomAreaSizeErrorAsync(filter, customAreas, cancellationToken)
                is { } customAreaError)
                return BadRequest(new { error = customAreaError });

            return Ok(await count(filter));
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Frontend avbryter forrige kall hver gang filteret endres. Det er ingen å svare.
            return new EmptyResult();
        }
        catch (TimeoutException ex)
        {
            logger.LogWarning(ex, "Statistikken brukte for lang tid.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Statistikken tok for lang tid. Prøv igjen." });
        }
    }
}
