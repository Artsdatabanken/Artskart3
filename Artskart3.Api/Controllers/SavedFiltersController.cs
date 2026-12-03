using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Artskart3.Api.Controllers;

/// <summary>
/// Lagrede filtre for alle som har lenken (?savedFilter=&lt;id&gt;), også uten innlogging.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public class SavedFiltersController(ISavedFilterService savedFilterService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(SharedSavedFilterDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SharedSavedFilterDto>> GetSharedFilter(Guid id, CancellationToken cancellationToken)
    {
        var savedFilter = await savedFilterService.GetSharedAsync(id, cancellationToken);
        return savedFilter == null ? NotFound() : Ok(savedFilter);
    }
}
