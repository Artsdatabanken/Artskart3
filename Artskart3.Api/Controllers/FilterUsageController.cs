using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Artskart3.Api.Controllers;

/// <summary>
/// Teller hvilke kombinasjoner av filtertyper som tas i bruk, og hvilke brukeren blir stående på.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
[EnableRateLimiting(SearchConstants.FilterUsageRateLimitPolicy)]
public class FilterUsageController(IFilterUsageService filterUsageService, ILogger<FilterUsageController> logger) : ControllerBase
{
    /// <summary>Rommer et gyldig filter med god margin: et tegnet område er høyst rundt 64 kB WKT.</summary>
    public const int MaxRequestBytes = 256 * 1024;

    /// <summary>
    /// Frontend melder hvert filtersteg, og en gang til med <paramref name="used"/> når filteret
    /// har stått uendret en stund. Svarer 204 også når tellingen feiler.
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RecordFilterUsage(
        [FromQuery] bool used = false,
        [FromBody] ObservationSearchFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await filterUsageService.RecordAsync(filter, used, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not record filter usage");
        }

        return NoContent();
    }
}
