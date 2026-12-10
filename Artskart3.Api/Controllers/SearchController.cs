using Artskart3.Api.Filters;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.Converters;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Artskart3.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
// Anonymt endepunkt med spørringer som leser titalls millioner indeksrader. De
// enkelte takene — sidetall, filterlengder, antall grener — begrenser hva ETT kall
// kan koste; denne begrenser hvor mange slike kall én klient kan ha i gang
// samtidig. Se policyen i Program.cs.
[EnableRateLimiting(SearchConstants.SearchRateLimitPolicy)]
public class SearchController : ControllerBase
{
    private readonly ISearchService _searchService;
    private readonly ISpeciesService _speciesService;
    private readonly IFacetCountService _facetCountService;
    private readonly ILogger<SearchController> _logger;
    private readonly PaginationOptions _paginationOptions;
    private readonly ICustomAreaService _customAreas;

    public SearchController(ISearchService searchService, ISpeciesService speciesService,
        IFacetCountService facetCountService, ILogger<SearchController> logger,
        IOptions<PaginationOptions> paginationOptions, ICustomAreaService customAreas)
    {
        _searchService = searchService ?? throw new ArgumentNullException(nameof(searchService));
        _speciesService = speciesService ?? throw new ArgumentNullException(nameof(speciesService));
        _facetCountService = facetCountService ?? throw new ArgumentNullException(nameof(facetCountService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _paginationOptions = paginationOptions?.Value ?? throw new ArgumentNullException(nameof(paginationOptions));
        _customAreas = customAreas ?? throw new ArgumentNullException(nameof(customAreas));
    }

    /// <summary>
    /// Searches for taxa by scientific or common name with fuzzy matching.
    /// Returns up to maxCount results matching exact, starts-with, or contains patterns.
    /// </summary>
    [HttpGet("SearchTaxons")]
    [Produces("application/json")]
    public async Task<ActionResult<IEnumerable<TaxonDto>>> SearchTaxons(
        [FromQuery] string name,
        [FromQuery] int maxCount = SearchConstants.DefaultMaxTaxonCount,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!ValidateTaxonSearchInput(name, maxCount, out var validationError))
            {
                // validationError skal aldri være null når en validering feiler
                return validationError!;
            }

            var taxons = await _searchService.GetTaxonsAsync(name, maxCount, cancellationToken);
            _logger.LogInformation("Retrieved {Count} taxons for search term: {Name}", taxons.Count(), name);
            return Ok(taxons);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved søk etter takson med navn: {TaxonName}", name);
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Searches for observation locations filtered by taxon group, collection, category, basis of record, and coordinate precision.
    /// Returns aggregated observation counts grouped by location with UTM Zone 33N coordinates.
    /// Defaults to MaxResults = 1000.
    /// </summary>
    [HttpPost("Locations")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task GetObservationLocations([FromBody] LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            filter ??= new LocationSearchFilterDto();

            if (!ValidateLocationSearchFilter(filter, out var validationError))
            {
                await validationError!.ExecuteResultAsync(ControllerContext);
                return;
            }

            if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
            {
                await customAreaError.ExecuteResultAsync(ControllerContext);
                return;
            }

            var locations = await _searchService.GetLocationsAsync(filter, cancellationToken);
            SlowQueryLoggingFilter.MarkQueryDone(HttpContext);
            _logger.LogInformation("Retrieved observation location data for maxResults: {MaxResults}", filter.MaxResults);

            Response.ContentType = "application/json";
            await GeoJsonConverter.WriteLocationsToStreamAsync(Response.Body, locations, filter.Epsg);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av lokasjoner med MaxResults: {MaxResults}", filter?.MaxResults);
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Returns the number of distinct locations matching the filter, capped at
    /// <see cref="SearchConstants.MaxLocationCount"/>. Used by the map to choose between
    /// pre-aggregated area layers and direct location clustering.
    /// </summary>
    [HttpPost("LocationCount")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task<ActionResult<LocationCountDto>> GetLocationCount([FromBody] LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            filter ??= new LocationSearchFilterDto();

            if (!ValidateLocationSearchFilter(filter, out var validationError))
            {
                // validationError skal aldri være null når en validering feiler
                return validationError!;
            }

            if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
            {
                return customAreaError;
            }

            var result = await _searchService.GetLocationCountAsync(filter, cancellationToken);
            return Ok(result);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av lokasjonsantall");
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Searches for observations using optional filters.
    /// When PageNumber and ResultsPerPage are provided, returns a paginated response with metadata.
    /// When pagination parameters are omitted, returns a flat list capped at <see cref="SearchConstants.DefaultMaxObservations"/> (20) results.
    /// PageNumber and ResultsPerPage must both be provided, or both be omitted.
    /// Sorting on other columns than the date requires at most <see cref="SearchConstants.MaxSortableObservations"/>
    /// observations. With more, the newest come first and SortLimitExceeded is set.
    /// </summary>
    [HttpPost("Observation")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task<ActionResult<PagedObservationResponseDto>> GetObservations([FromBody] ObservationListRequestDto? filter = null, CancellationToken cancellationToken = default)
    {
        filter ??= new ObservationListRequestDto();

        if (!ValidateObservationSearchFilter(filter, out var validationError))
        {
            // validationError skal aldri være null når en validering feiler
            return validationError!;
        }

        if (SortError(filter.Sort) is { } sortError)
        {
            return BadRequest(new { error = sortError });
        }

        if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
        {
            return customAreaError;
        }

        try
        {
            var sorted = filter.Sort is { } sort
                ? await _searchService.GetSortedObservationsAsync(filter, sort, cancellationToken)
                : null;

            // Repositoriet har allerede gjort Skip i SQL — her henter vi bare første side fra lookahead-vinduet
            var allItems = sorted ?? await _searchService.GetObservationsAsync(filter, cancellationToken);

            if (filter.IsPaginated)
            {
                var resultsPerPage = filter.ResultsPerPage!.Value;
                var (lookaheadCount, hasMorePages) = Lookahead(allItems.Count, resultsPerPage);
                var pagedResult = new PagedObservationResponseDto
                {
                    Items = allItems.Take(resultsPerPage),
                    PageNumber = filter.PageNumber!.Value,
                    ResultsPerPage = resultsPerPage,
                    LookaheadCount = lookaheadCount,
                    HasMorePages = hasMorePages,
                    SortLimitExceeded = filter.Sort != null && sorted == null
                };

                return Ok(pagedResult);
            }

            return Ok(allItems);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av observasjoner med filter: {Filter}", filter);
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Søker etter bilder fra funn som treffer filteret, ett element per bilde, nyeste funn først.
    /// Bruker samme lookahead-paginering som <see cref="GetObservations"/>. PageNumber og ResultsPerPage er påkrevd.
    /// </summary>
    [HttpPost("ObservationImages")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task<ActionResult<PagedObservationImageResponseDto>> GetObservationImages([FromBody] ObservationSearchFilterDto filter, CancellationToken cancellationToken = default)
    {
        if (!ValidateObservationSearchFilter(filter, out var validationError))
        {
            return validationError!;
        }

        if (!filter.IsPaginated)
        {
            return BadRequest(new { error = "PageNumber and ResultsPerPage are required." });
        }

        if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
        {
            return customAreaError;
        }

        try
        {
            var allItems = await _searchService.GetObservationImagesAsync(filter, cancellationToken);
            var resultsPerPage = filter.ResultsPerPage!.Value;
            var (lookaheadCount, hasMorePages) = Lookahead(allItems.Count, resultsPerPage);
            return Ok(new PagedObservationImageResponseDto
            {
                Items = allItems.Take(resultsPerPage),
                PageNumber = filter.PageNumber!.Value,
                ResultsPerPage = resultsPerPage,
                LookaheadCount = lookaheadCount,
                HasMorePages = hasMorePages
            });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av bilder med filter: {Filter}", filter);
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Antall funn på de valgte lokasjonene, gruppert på lokasjon, takson, taksongruppe, kategori og registreringsstatus.
    /// </summary>
    [HttpPost("ObservationSummary")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<ObservationSummaryRowDto>))]
    public async Task<ActionResult<List<ObservationSummaryRowDto>>> GetObservationSummary([FromBody] ObservationSummaryRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (await ObservationSummaryRequestErrorAsync(request.LocationIds, request.Filter, cancellationToken) is { } error)
        {
            return error;
        }

        try
        {
            return Ok(await _searchService.GetObservationSummaryAsync(request, cancellationToken));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av oppsummering for {LocationCount} lokasjon(er) med filtertypene {FilterTypes}",
                request.LocationIds.Count(), ObservationFilterTypes.Of(request.Filter));
            throw;
        }
    }

    /// <summary>
    /// Én side med funn av ett takson med én registreringsstatus på de valgte lokasjonene, nyeste først.
    /// </summary>
    [HttpPost("ObservationSummary/Observations")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<ObservationSummaryItemDto>))]
    public async Task<ActionResult<List<ObservationSummaryItemDto>>> GetObservationSummaryPage([FromBody] ObservationSummaryPageRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined((RegistrationStatus)request.RegistrationStatusId))
        {
            return BadRequest(new { error = $"{nameof(request.RegistrationStatusId)} must be 1, 2 or 3." });
        }

        if (request.Skip < 0)
        {
            return BadRequest(new { error = $"{nameof(request.Skip)} must be greater than or equal to 0." });
        }

        if (request.Take is < 1 or > SearchConstants.MaxObservationSummaryPageSize)
        {
            return BadRequest(new { error = $"{nameof(request.Take)} must be between 1 and {SearchConstants.MaxObservationSummaryPageSize}." });
        }

        if (request.CategoryIds?.Skip(SearchConstants.MaxFilterArraySize).Any() == true)
        {
            return BadRequest(new { error = $"{nameof(request.CategoryIds)} can contain at most {SearchConstants.MaxFilterArraySize} items" });
        }
        if (request.AlienSpeciesCategoryIds?.Skip(SearchConstants.MaxFilterArraySize).Any() == true)
        {
            return BadRequest(new { error = $"{nameof(request.AlienSpeciesCategoryIds)} can contain at most {SearchConstants.MaxFilterArraySize} items" });
        }

        if (await ObservationSummaryRequestErrorAsync(request.LocationIds, request.Filter, cancellationToken) is { } error)
        {
            return error;
        }

        try
        {
            return Ok(await _searchService.GetObservationSummaryPageAsync(request, cancellationToken));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av funn for takson {TaxonId} på {LocationCount} lokasjon(er) med filtertypene {FilterTypes}",
                request.TaxonId, request.LocationIds.Count(), ObservationFilterTypes.Of(request.Filter));
            throw;
        }
    }

    private async Task<BadRequestObjectResult?> ObservationSummaryRequestErrorAsync(
        IEnumerable<int> locationIds, ObservationSearchFilterDto? filter, CancellationToken cancellationToken)
    {
        filter ??= new ObservationSearchFilterDto();
        if (!ValidateObservationSearchFilter(filter, out var validationError))
        {
            return validationError;
        }

        var maxIds = SearchConstants.MaxLocationIdsObservationSummary;
        if (locationIds.Skip(maxIds).Any())
        {
            return BadRequest(new { error = $"LocationIds can contain at most {maxIds} items" });
        }

        return await CustomAreaSizeErrorAsync(filter, cancellationToken);
    }

    /// <summary>
    /// Retrieves all area markers (counties and municipalities) with aggregated observation counts and WKT polygons.
    /// When filters are provided, observation counts are computed dynamically.
    /// </summary>
    [HttpPost("AreaMarkers")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task<ActionResult<AreaMarkerDto[]>> GetAreaMarkers([FromQuery] int zoomLevel = 1, [FromBody] LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (zoomLevel < 1 || zoomLevel > 2)
            {
                return BadRequest(new { error = "zoomLevel must be 1 (counties) or 2 (municipalities)." });
            }

            if (filter != null && !ValidateLocationSearchFilter(filter, out var validationError))
            {
                return validationError!;
            }

            if (filter != null && await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
            {
                return customAreaError;
            }

            // Det ufiltrerte svaret er identisk hver gang og er det eneste frontend ber om
            // her — to kall per sidelast, ett per zoomnivå. Det serveres derfor ferdig
            // serialisert og ferdig gzippet, så kallet koster overføring og ingenting annet.
            //
            // Content-Encoding settes selv. Komprimeringsmellomvaren hopper over svar som
            // allerede har headeren, så bytene pakkes ikke på nytt. Vary er nødvendig for
            // at mellomliggende cacher ikke skal servere gzip til en klient som ikke tok imot.
            if (filter is null || !filter.HasActiveFilters)
            {
                var payload = await _searchService.GetAreaMarkersPayloadAsync(zoomLevel, cancellationToken);
                Response.Headers.Vary = "Accept-Encoding";

                if (Request.Headers.AcceptEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase))
                {
                    Response.Headers.ContentEncoding = "gzip";
                    return File(payload.Gzip, "application/json");
                }

                return File(payload.Raw, "application/json");
            }

            var areas = await _searchService.GetAreaMarkersAsync(zoomLevel, filter, cancellationToken);
            _logger.LogInformation("Retrieved {Count} area markers for zoom level {ZoomLevel}", areas.Count(), zoomLevel);
            return Ok(areas.ToArray());
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av områder");
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Returns observation counts per area (FID) without geometry data.
    /// Supports ETag-based caching — returns 304 Not Modified when counts haven't changed.
    /// </summary>
    [HttpPost("AreaCounts")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    public async Task<IActionResult> GetAreaCounts(
        [FromQuery] int zoomLevel = 1,
        [FromBody] LocationSearchFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (zoomLevel < 1 || zoomLevel > 2)
            {
                return BadRequest(new { error = "zoomLevel must be 1 (counties) or 2 (municipalities)." });
            }

            if (filter != null && !ValidateLocationSearchFilter(filter, out var validationError))
            {
                return validationError!;
            }

            if (filter != null && await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
            {
                return customAreaError;
            }

            var result = await _searchService.GetAreaCountsAsync(zoomLevel, filter, cancellationToken);

            var ifNoneMatch = Request.Headers.IfNoneMatch.ToString();
            if (!string.IsNullOrEmpty(ifNoneMatch) && ifNoneMatch == result.Etag)
            {
                Response.Headers.ETag = result.Etag;
                return StatusCode(304);
            }

            Response.Headers.ETag = result.Etag;
            _logger.LogInformation("Retrieved {Count} area counts for zoom level {ZoomLevel}", result.Counts.Length, zoomLevel);
            return Ok(result.Counts);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av områdeantall");
            throw;
        }
    }

    /// <summary>
    /// Antall observasjoner ved hvert valg i filterpanelet.
    ///
    /// Tallet ved et alternativ er hva filteret ville gitt om man valgte NETTOPP det —
    /// gjeldende filter minus alternativets egen gruppe. Tallet ved en avkrysset boks
    /// er derfor ikke lik antallet treff i resultatet, og det er riktig: ellers ville
    /// alle ikke-valgte alternativer i gruppen blitt 0 straks man krysset av det første.
    ///
    /// Tallene følger filteret, IKKE kartutsnittet.
    ///
    /// Klienten ber bare om de gruppene som er åpne i panelet, og får alt i ett kall.
    /// Ukjente navn hoppes over framfor å feile — klient og server kan være i utakt
    /// over en deploy.
    /// </summary>
    /// <param name="dimensions">Kommaseparert, f.eks. <c>taxonGroup,category</c>.</param>
    /// <param name="boolFilters">Kommaseparert, f.eks. <c>withImages,sensitive</c>.</param>
    /// <param name="includeAreas">
    /// Tell også fylker, kommuner, havområder og Svalbard. Egen bryter fordi svaret
    /// nøkles på Fid og ikke på en bøtte-id.
    /// </param>
    /// <param name="includeTotal">Tell også antallet som treffer hele filteret.</param>
    /// <param name="filter">Filteret slik det står i panelet.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    [HttpPost("FacetCounts")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [EnableRateLimiting(SearchConstants.FacetCountRateLimitPolicy)]
    [Produces("application/json")]
    public async Task<ActionResult<FacetCountsResponseDto>> GetFacetCounts(
        [FromQuery] string? dimensions = null,
        [FromQuery] string? boolFilters = null,
        [FromQuery] bool includeAreas = false,
        [FromQuery] bool includeTotal = false,
        [FromBody] ObservationSearchFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new ObservationSearchFilterDto();

        if (!ValidateObservationSearchFilter(filter, out var validationError))
        {
            return validationError!;
        }

        var dimensionKeys = SplitKeys(dimensions);
        var boolKeys = SplitKeys(boolFilters);

        if (dimensionKeys.Count == 0 && boolKeys.Count == 0 && !includeAreas && !includeTotal)
        {
            return BadRequest(new { error = "Oppgi minst én verdi i dimensions, boolFilters, includeAreas eller includeTotal." });
        }

        try
        {
            if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
            {
                return customAreaError;
            }

            var result = await _facetCountService.GetFacetCountsAsync(
                filter, dimensionKeys, boolKeys, includeAreas, includeTotal, cancellationToken);

            return Ok(result);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Frontend avbryter forrige kall hver gang filteret endres. Det er ingen å svare.
            return new EmptyResult();
        }
        catch (TimeoutException ex)
        {
            _logger.LogWarning(ex, "Fasett-tellingen brukte for lang tid.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Fasett-tallene tok for lang tid. Prøv igjen." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Feil ved henting av fasett-tall.");
            throw; // håndteres av global filter
        }
    }

    private static List<string> SplitKeys(string? commaSeparated) =>
        string.IsNullOrWhiteSpace(commaSeparated)
            ? []
            : commaSeparated
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

    /// <summary>
    /// Søker etter arter via NorTaxa-API.
    /// Hvis input er et heltall, slås det opp direkte på taxonId.
    /// Ellers utføres et navnesøk med maks 20 resultater.
    /// </summary>
    [HttpGet("Species")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(List<SpeciesDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<List<SpeciesDto>>> SearchSpecies(
        [FromQuery] string search,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return BadRequest(new { error = "Search parameter is required." });
        }

        try
        {
            var results = await _speciesService.SearchSpeciesAsync(search, cancellationToken);
            _logger.LogInformation("Species-søk for '{Search}' returnerte {Count} resultater", search, results.Count);
            return Ok(results);
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            _logger.LogWarning("NorTaxa API timeout ved søk: {Search}", search);
            return StatusCode(504, new { error = "NorTaxa API did not respond within the timeout period." });
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "NorTaxa API utilgjengelig ved søk: {Search}", search);
            return StatusCode(502, new { error = "Unable to contact NorTaxa API." });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved artssøk med søkestreng: {Search}", search);
            throw; // håndteres av global filter
        }
    }

    /// <summary>
    /// Validates taxon search input parameters.
    /// </summary>
    private bool ValidateTaxonSearchInput(string name, int maxCount, out BadRequestObjectResult? validationError)
    {
        validationError = null;

        if (string.IsNullOrWhiteSpace(name))
        {
            validationError = BadRequest(new { error = "Name parameter is required." });
            return false;
        }

        if (!IsValidMaxResultCount(maxCount, SearchConstants.MinTaxonResults, SearchConstants.MaxTaxonCount))
        {
            validationError = BadRequest(CreateRangeErrorMessage(SearchConstants.MinTaxonResults, SearchConstants.MaxTaxonCount));
            return false;
        }

        return true;
    }

    private (int LookaheadCount, bool HasMorePages) Lookahead(int fetchedCount, int resultsPerPage) =>
        (Math.Max(0, (fetchedCount + resultsPerPage - 1) / resultsPerPage - 1),
         fetchedCount >= resultsPerPage * _paginationOptions.LookaheadMultiplier);

    private static string? SortError(ObservationSortDto? sort)
    {
        if (sort == null) return null;

        if (!Enum.IsDefined(sort.Column)) return "Sort.Column is not a sortable column.";

        if (sort.Column.NeedsValueOrder() && sort.ValueOrder == null)
            return $"Sort.ValueOrder is required when sorting by {sort.Column}.";

        return sort.ValueOrder?.Length > SearchConstants.MaxFilterArraySize
            ? $"Sort.ValueOrder can contain at most {SearchConstants.MaxFilterArraySize} items."
            : null;
    }

    /// <summary>
    /// Validates observation search filter parameters.
    /// </summary>
    private bool ValidateObservationSearchFilter(ObservationSearchFilterDto filter, out BadRequestObjectResult? validationError)
    {
        validationError = null;

        if (filter.PageNumber.HasValue != filter.ResultsPerPage.HasValue)
        {
            validationError = BadRequest(new { error = "PageNumber and ResultsPerPage must both be provided, or both be omitted." });
            return false;
        }

        if (filter.PageNumber != null && filter.PageNumber.Value < 1)
        {
            validationError = BadRequest(new { error = "PageNumber must be greater than or equal to 1." });
            return false;
        }

        if (filter.ResultsPerPage != null && !IsValidMaxResultCount(filter.ResultsPerPage.Value, SearchConstants.MinObservationResults, SearchConstants.MaxObservationResults))
        {
            validationError = BadRequest(CreateRangeErrorMessage(SearchConstants.MinObservationResults, SearchConstants.MaxObservationResults));
            return false;
        }

        // Offsettet må begrenses, ikke bare sidetallet. Det forgrenede søket leser
        // TOP(skip + take) rader per gren inn i minnet, så et dypt offset er minnebruk
        // i prosessen og ikke en SQL-OFFSET. Regnes i long: PageNumber er int, og
        // (PageNumber - 1) * ResultsPerPage renner over for store sidetall.
        if (filter.PageNumber is { } side && filter.ResultsPerPage is { } perSide
            && (long)(side - 1) * perSide > SearchConstants.MaxObservationSkip)
        {
            validationError = BadRequest(new
            {
                error = $"PageNumber and ResultsPerPage cannot skip past {SearchConstants.MaxObservationSkip} results."
            });
            return false;
        }

        if (!ValidateCommonFilter(filter, out validationError))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Egendefinerte områder med for mange lokasjoner avvises, se
    /// <see cref="SearchConstants.MaxCustomAreaLocations"/>. Kalles etter den vanlige valideringen.
    /// </summary>
    private async Task<BadRequestObjectResult?> CustomAreaSizeErrorAsync(IObservationFilter filter, CancellationToken cancellationToken) =>
        await ObservationFilterValidator.GetCustomAreaSizeErrorAsync(filter, _customAreas, cancellationToken) is { } error
            ? BadRequest(new { error })
            : null;

    private bool ValidateCommonFilter(IObservationFilter filter, out BadRequestObjectResult? validationError)
    {
        var error = ObservationFilterValidator.GetError(filter);
        validationError = error == null ? null : BadRequest(new { error });
        return error == null;
    }

    /// <summary>
    /// Validates location search filter parameters.
    /// </summary>
    private bool ValidateLocationSearchFilter(LocationSearchFilterDto filter, out BadRequestObjectResult? validationError)
    {
        validationError = null;

        if (!IsValidMaxResultCount(filter.MaxResults, SearchConstants.MinLocationResults, SearchConstants.MaxLocationResults))
        {
            validationError = BadRequest(CreateRangeErrorMessage(SearchConstants.MinLocationResults, SearchConstants.MaxLocationResults));
            return false;
        }

        if (filter.Envelope != null && !filter.Envelope.IsValid)
        {
            validationError = BadRequest(new { error = "Envelope bounds are invalid: MinX must be less than MaxX and MinY must be less than MaxY." });
            return false;
        }

        if (!ValidateCommonFilter(filter, out validationError))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Checks if a result count falls within acceptable range.
    /// </summary>
    private bool IsValidMaxResultCount(int maxCount, int minValue, int maxValue)
        => maxCount >= minValue && maxCount <= maxValue;

    /// <summary>
    /// Creates a standardized range validation error message.
    /// </summary>
    private object CreateRangeErrorMessage(int min, int max)
        => new { error = $"Value must be between {min} and {max}." };

    /// <summary>
    /// Retrieves polygon geometries from the Location table for observations matching the filter.
    /// Only Polygon and MultiPolygon geometry types are returned.
    /// Rectangular/square polygons (grid-cell precision squares) are excluded automatically.
    /// </summary>
    [HttpPost("LocationPolygons")]
    [ServiceFilter(typeof(SlowQueryLoggingFilter))]
    [Produces("application/json")]
    [ProducesResponseType(typeof(IEnumerable<LocationPolygonDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IEnumerable<LocationPolygonDto>>> GetLocationPolygons(
        [FromBody] LocationSearchFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new LocationSearchFilterDto();

        if (!ValidateLocationSearchFilter(filter, out var validationError))
        {
            return validationError!;
        }

        if (await CustomAreaSizeErrorAsync(filter, cancellationToken) is { } customAreaError)
        {
            return customAreaError;
        }

        try
        {
            var polygons = await _searchService.GetLocationPolygonsAsync(filter, cancellationToken);
            _logger.LogInformation("Retrieved {Count} location polygons", polygons.Count());
            return Ok(polygons);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Feil ved henting av lokasjonspolygoner");
            throw;
        }
    }
}
