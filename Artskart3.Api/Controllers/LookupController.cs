using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Artskart3.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public class LookupController : ControllerBase
{
    private readonly ILookupService _lookupService;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly ICadastralUnitService _cadastralUnits;
    private readonly ICustomAreaService _customAreas;
    private readonly ILogger<LookupController> _logger;

    public LookupController(
        ILookupService lookupService,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        ILogger<LookupController> logger)
    {
        _lookupService = lookupService ?? throw new ArgumentNullException(nameof(lookupService));
        _taxonHierarchy = taxonHierarchy ?? throw new ArgumentNullException(nameof(taxonHierarchy));
        _cadastralUnits = cadastralUnits ?? throw new ArgumentNullException(nameof(cadastralUnits));
        _customAreas = customAreas ?? throw new ArgumentNullException(nameof(customAreas));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Returns all categories with their category type, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("Categories")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<CategoryTypeDto>>> GetCategories(CancellationToken cancellationToken = default)
    {
        var categories = await _lookupService.GetCategoriesAsync(cancellationToken);
        return Ok(categories);
    }

    /// <summary>
    /// Returns all area types with their areas, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("Areas")]
    [Produces("application/json")]
    public async Task<ActionResult<AreaResponseDto>> GetAreas(CancellationToken cancellationToken = default)
    {
        var areas = await _lookupService.GetAreasAsync(cancellationToken);
        return Ok(areas);
    }

    /// <summary>
    /// Typeahead for fylker, kommuner og havområder, også historiske. Et gjeldende område
    /// legges i countyIds, municipalityIds eller oceanAreaIds i søkefilteret, et historisk
    /// i historicalAreaIds.
    /// </summary>
    [HttpGet("Areas/Search")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<AreaSearchResultDto>>> SearchAreas(
        [FromQuery] string search,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxAreaSearchCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Ok(Enumerable.Empty<AreaSearchResultDto>());
        }

        if (maxCount < 1 || maxCount > SearchConstants.MaxAreaSearchCount)
        {
            return BadRequest(new { error = $"maxCount must be between 1 and {SearchConstants.MaxAreaSearchCount}." });
        }

        var result = await _lookupService.SearchAreasAsync(search, maxCount, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Henter ett område på id. Brukes til å vise navnet på historiske områder når et
    /// lagret filter aktiveres.
    /// </summary>
    [HttpGet("Areas/{id:int}")]
    [Produces("application/json")]
    public async Task<ActionResult<AreaSearchResultDto>> GetAreaById(int id, CancellationToken cancellationToken = default)
    {
        var area = await _lookupService.GetAreaByIdAsync(id, cancellationToken);
        return area == null ? NotFound() : Ok(area);
    }

    /// <summary>
    /// Omrisset av et verneområde. ID-en er en query-parameter fordi den inneholder
    /// mellomrom, f.eks. «Naturbase VV00001870».
    /// </summary>
    [HttpGet("RestrictedAreaOutline")]
    [Produces("application/json")]
    public async Task<ActionResult<RestrictedAreaOutlineDto>> GetRestrictedAreaOutline([FromQuery] string fid, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fid))
        {
            return BadRequest(new { error = "fid is required." });
        }

        var outline = await _lookupService.GetRestrictedAreaOutlineAsync(fid, cancellationToken);
        return outline == null ? NotFound() : Ok(outline);
    }

    /// <summary>
    /// Returns all institutions, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("Institutions")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<InstitutionDto>>> GetInstitutions(CancellationToken cancellationToken = default)
    {
        var institutions = await _lookupService.GetInstitutionsAsync(cancellationToken);
        return Ok(institutions);
    }

    /// <summary>
    /// Returns organizations by name up to maxCount results matching the search term.
    /// </summary>
    [HttpGet("Organizations")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<OrganizationDto>>> GetSearchOrganizations(
        [FromQuery] string search,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxOrganizationCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Ok(Enumerable.Empty<OrganizationDto>());
        }

        if (maxCount < 1 || maxCount > SearchConstants.MaxOrganizationCount)
        {
            return BadRequest(new { error = $"maxCount must be between 1 and {SearchConstants.MaxOrganizationCount}." });
        }

        var organizations = await _lookupService.SearchOrganizationsAsync(search, maxCount, cancellationToken);
        return Ok(organizations);
    }

    // OrganizationType: 1 = Publisher, 2 = Dataset, 3 = Project (GBIF-navn).
    //
    // Navnene i koden fulgte etter 1. september 2026. FØR den datoen het type 2
    // «Collection» og type 3 «Dataset» — så et gammelt «DatasetOrgId» betyr type 3,
    // mens dagens betyr type 2. De byttet plass, de flyttet seg ikke ett hakk.
    // Det gjelder alt fra før den datoen: spørringer, planer, eksportfiler og
    // API-kall mot /api/Lookup/Datasets.
    private const int DatasetOrganizationTypeId = 2;
    private const int ProjectOrganizationTypeId = 3;

    /// <summary>
    /// Typeahead for datasett — organisasjonstype 2. Returnerer OrganizationId som
    /// legges til i datasetOrgIds i søkefilteret.
    /// </summary>
    [HttpGet("Datasets")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<OrganizationDto>>> GetSearchDatasets(
        [FromQuery] string search,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxOrganizationCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Ok(Enumerable.Empty<OrganizationDto>());
        }

        if (maxCount < 1 || maxCount > SearchConstants.MaxOrganizationCount)
        {
            return BadRequest(new { error = $"maxCount must be between 1 and {SearchConstants.MaxOrganizationCount}." });
        }

        var result = await _lookupService.SearchOrganizationsByTypeAsync(
            search, DatasetOrganizationTypeId, maxCount, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Typeahead for prosjekt — organisasjonstype 3. Returnerer OrganizationId som
    /// legges til i projectOrgIds i søkefilteret.
    /// </summary>
    [HttpGet("Projects")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<OrganizationDto>>> GetSearchProjects(
        [FromQuery] string search,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxOrganizationCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Ok(Enumerable.Empty<OrganizationDto>());
        }

        if (maxCount < 1 || maxCount > SearchConstants.MaxOrganizationCount)
        {
            return BadRequest(new { error = $"maxCount must be between 1 and {SearchConstants.MaxOrganizationCount}." });
        }

        var result = await _lookupService.SearchOrganizationsByTypeAsync(
            search, ProjectOrganizationTypeId, maxCount, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Typeahead for katalognummer. PREFIKSSØK — hvert treff kommer med
    /// ObservationId-ene det peker på, som sendes som observationIds i filteret.
    ///
    /// Grunnen til at treffet bærer IDer og ikke bare strengen: katalognummer er
    /// tilnærmet unikt, og et filter på ID blir et seek på klyngeindeksen i stedet
    /// for et delstrengsøk mot 61M rader.
    /// </summary>
    [HttpGet("CatalogNumbers")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<CatalogNumberMatchDto>>> GetSearchCatalogNumbers(
        [FromQuery] string search,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxOrganizationCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Ok(Enumerable.Empty<CatalogNumberMatchDto>());
        }

        if (maxCount < 1 || maxCount > SearchConstants.MaxOrganizationCount)
        {
            return BadRequest(new { error = $"maxCount must be between 1 and {SearchConstants.MaxOrganizationCount}." });
        }

        var result = await _lookupService.SearchCatalogNumbersAsync(search, maxCount, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Et bokmerke fra Artskart 2 (#bookmark/&lt;guid&gt;), som Artskart 2-filter-JSON. Frontend oversetter
    /// det på samme måte som gamle filterlenker.
    /// </summary>
    [HttpGet("Artskart2Bookmarks/{id:guid}")]
    [Produces("application/json")]
    [EnableRateLimiting(SearchConstants.SearchRateLimitPolicy)]
    public async Task<IActionResult> GetArtskart2Bookmark(Guid id, CancellationToken cancellationToken = default)
    {
        var json = await _lookupService.GetArtskart2BookmarkAsync(id, cancellationToken);
        return json == null ? NotFound() : Content(json, "application/json");
    }

    /// <summary>
    /// Henter én organisasjon (uansett type) på id. Brukes til å vise navnet på
    /// datasett og prosjekt når et lagret filter aktiveres.
    /// </summary>
    [HttpGet("Organizations/{id:int}")]
    [Produces("application/json")]
    public async Task<ActionResult<OrganizationDto>> GetOrganizationById(int id, CancellationToken cancellationToken = default)
    {
        var organization = await _lookupService.GetOrganizationByIdAsync(id, cancellationToken);
        return organization == null ? NotFound() : Ok(organization);
    }

    /// <summary>
    /// Slår opp en matrikkelenhet (gårds- og bruksnummer) hos Kartverket. ID-en er en
    /// query-parameter fordi den inneholder skråstrek, f.eks. 1101-1/2.
    /// </summary>
    [HttpGet("CadastralUnit")]
    [EnableRateLimiting(SearchConstants.CadastralLookupRateLimitPolicy)]
    [Produces("application/json")]
    public async Task<ActionResult<CadastralUnitDto>> GetCadastralUnit([FromQuery] string id, CancellationToken cancellationToken = default)
    {
        if (CadastralUnitId.Normalize(id) is not { } normalizedId)
        {
            return BadRequest(new { error = "id must be a cadastral unit number like 1101-1/2." });
        }

        try
        {
            var cadastralUnit = await _cadastralUnits.GetAsync(normalizedId, cancellationToken);
            return cadastralUnit == null ? NotFound() : Ok(cadastralUnit);
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            _logger.LogWarning("Kartverket timeout ved oppslag av eiendom: {Id}", normalizedId);
            return StatusCode(StatusCodes.Status504GatewayTimeout, new { error = "Kartverket did not respond within the timeout period." });
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Kartverket utilgjengelig ved oppslag av eiendom: {Id}", normalizedId);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Unable to contact Kartverket." });
        }
    }

    /// <summary>
    /// Om et tegnet område kan brukes som filter. Kalles når tegningen er ferdig, så et for
    /// stort område kan avvises før søkene sendes. Slår også opp lokasjonene, så søkene
    /// som følger finner dem i bufferen.
    ///
    /// POST fordi polygonet kan være for langt for en URL.
    /// </summary>
    [HttpPost("CustomArea")]
    [EnableRateLimiting(SearchConstants.SearchRateLimitPolicy)]
    [Produces("application/json")]
    public async Task<ActionResult<CustomAreaLookupDto>> LookupCustomArea([FromBody] CustomAreaLookupRequestDto request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(request.Wkt) || CustomArea.Parse(request.Wkt) == null)
        {
            return BadRequest(new { error = $"wkt must be a WKT polygon with at most {SearchConstants.MaxCustomAreaVertices} points." });
        }

        // Samme kontroll som søkene med det samme filteret, så svaret gjelder også for dem.
        var filter = request.Filter ?? new LocationSearchFilterDto();
        filter.CustomAreaWkt = request.Wkt;
        var error = await ObservationFilterValidator.GetCustomAreaSizeErrorAsync(filter, _customAreas, cancellationToken);
        return Ok(new CustomAreaLookupDto
        {
            TooManyLocations = error != null,
            MaxLocationCount = SearchConstants.MaxCustomAreaLocations,
        });
    }

    /// <summary>
    /// Finner katalognummeret som et sett ObservationId-er kom fra. Brukes til å
    /// vise katalognummeret når et lagret filter aktiveres.
    ///
    /// POST fordi ett katalognummer kan peke på flere hundre observasjoner.
    /// </summary>
    [HttpPost("CatalogNumbers/ByObservationIds")]
    [Produces("application/json")]
    public async Task<ActionResult<CatalogNumberMatchDto>> GetCatalogNumberByObservationIds(
        [FromBody] int[] observationIds,
        CancellationToken cancellationToken = default)
    {
        if (observationIds == null || observationIds.Length == 0)
        {
            return BadRequest(new { error = "observationIds er påkrevd." });
        }

        if (observationIds.Length > SearchConstants.MaxObservationIdFilterSize)
        {
            return BadRequest(new { error = $"Maks {SearchConstants.MaxObservationIdFilterSize} observationIds per forespørsel." });
        }

        var match = await _lookupService.GetCatalogNumberByObservationIdsAsync(observationIds, cancellationToken);
        return match == null ? NotFound() : Ok(match);
    }

    /// <summary>
    /// Returns all taxon groups, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("TaxonGroups")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<TaxonGroupDto>>> GetTaxonGroups(CancellationToken cancellationToken = default)
    {
        var taxonGroups = await _lookupService.GetTaxonGroupsAsync(cancellationToken);
        return Ok(taxonGroups);
    }

    /// <summary>
    /// Returns all behaviors, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("Behaviors")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<BehaviorDto>>> GetBehaviors(CancellationToken cancellationToken = default)
    {
        var behaviors = await _lookupService.GetBehaviorsAsync(cancellationToken);
        return Ok(behaviors);
    }

    /// <summary>
    /// Returns all basis of record types, intended for populating filter dropdowns.
    /// </summary>
    [HttpGet("BasisOfRecords")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<BasisOfRecordDto>>> GetBasisOfRecords(CancellationToken cancellationToken = default)
    {
        var basisOfRecords = await _lookupService.GetBasisOfRecordsAsync(cancellationToken);
        return Ok(basisOfRecords);
    }

    /// <summary>
    /// Returnerer direkte barn i taksonomien for en gitt forelder-taxon.
    /// Uten parentTaxonId returneres rotnodene (kingdom-nivå).
    /// Data hentes fra minne — ingen databasekall per request.
    /// </summary>
    [HttpGet("TaxonTree")]
    [Produces("application/json")]
    public ActionResult<List<TaxonTreeNodeDto>> GetTaxonTree([FromQuery] int? parentTaxonId = null, CancellationToken cancellationToken = default)
    {
        var children = _taxonHierarchy.GetChildren(parentTaxonId);
        return Ok(children);
    }

    /// <summary>
    /// Returnerer foreldrekjeden og navnene for hvert oppgitt taxonId.
    /// Brukes av frontend til å avgjøre indeterminate/checked-tilstand i taxon-treet
    /// og til å navngi valgte taxa, også de som er valgt utenfor treet (f.eks. via artsøk).
    /// Data hentes fra minne — ingen databasekall per request.
    /// </summary>
    [HttpGet("TaxonAncestry")]
    [Produces("application/json")]
    public ActionResult<List<TaxonAncestryDto>> GetTaxonAncestry([FromQuery] int[] taxonIds, CancellationToken cancellationToken = default)
    {
        // Begrens input slik at endepunktet ikke kan misbrukes med svært store spørringer
        var ancestries = _taxonHierarchy.GetAncestries(taxonIds.Distinct().Take(MaxTaxonIdsPerRequest));
        return Ok(ancestries);
    }

    private const int MaxTaxonIdsPerRequest = 100;
}
