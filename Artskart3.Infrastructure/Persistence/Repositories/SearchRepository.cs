using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.BusinessModels;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Artskart3.Infrastructure.Data.Interceptors;
using Artskart3.Infrastructure.Persistence.Extensions;
using Artskart3.Infrastructure.Persistence.QueryBuilders;
using Artskart3.Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using AreaType = Artskart3.Core.Domain.Enums.AreaType;

namespace Artskart3.Infrastructure.Persistence.Repositories;

public class SearchRepository : ISearchRepository
{
    private const string SqlWildcard = "%";

    private readonly IArtsKartDbContext _context;
    private readonly ILogger<SearchRepository> _logger;
    private readonly PaginationOptions _paginationOptions;
    private readonly IAreaHierarchyService _areaHierarchy;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly ICadastralUnitService _cadastralUnits;
    private readonly ICustomAreaService _customAreas;

    /// <summary>
    /// Områdebufferen. Valgfri med vilje: null betyr «tell som før», og det er riktig
    /// oppførsel både for enhetstester som ikke bryr seg om bufferen og for et miljø
    /// der den ikke er tatt i bruk. Den kan bare gjøre tellingen raskere, aldri
    /// nødvendig for at noe skal virke.
    /// </summary>
    private readonly IAreaCountCacheService? _areaCountCache;

    /// <summary>
    /// Til SRID-oppslaget for <c>Location.Geometry</c>. Valgfri: er den ikke med, slås
    /// SRID-en opp én gang per repository i stedet, og den er scoped per forespørsel.
    /// </summary>
    private readonly IMemoryCache? _memoryCache;

    /// <summary>
    /// SRID-en <c>Location.Geometry</c> faktisk er lagret med, memoisert.
    ///
    /// DEN LESES OG ANTAS IKKE. <c>SearchConstants.DefaultEpsgCode</c> er 25833, men en
    /// base kan ha geometriene merket 32633 — og
    /// <c>STIntersects</c> mellom to ulike SRID-er svarer ikke «nei», den svarer NULL.
    /// Hardkodet verdi ville derfor gitt null treff for ALLE flatelokaliteter, stille.
    /// </summary>
    private int? _geometriSrid;

    private bool _geometriSridLest;

    /// <summary>
    /// Lokasjonsbufferen. Valgfri av samme grunn som områdebufferen: null betyr
    /// «aggreger som før».
    /// </summary>
    private readonly ILocationCountCacheService? _locationCountCache;

    /// <summary>
    /// Hele polygondatasettet i minnet. Valgfri som bufferne: null betyr
    /// «spør databasen», og det gjør den også før datasettet er ferdig bygget.
    /// </summary>
    private readonly IPolygonLocationStore? _polygonStore;

    private readonly IAlienSpeciesCategoryLookup _alienSpeciesCategories;

    public SearchRepository(
        IArtsKartDbContext context,
        ILogger<SearchRepository> logger,
        IOptions<PaginationOptions> paginationOptions,
        IAreaHierarchyService areaHierarchy,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        IAreaCountCacheService? areaCountCache = null,
        ILocationCountCacheService? locationCountCache = null,
        IPolygonLocationStore? polygonStore = null,
        IMemoryCache? memoryCache = null,
        IAlienSpeciesCategoryLookup? alienSpeciesCategories = null)
    {
        _memoryCache = memoryCache;
        _polygonStore = polygonStore;
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _paginationOptions = paginationOptions.Value;
        _areaHierarchy = areaHierarchy ?? throw new ArgumentNullException(nameof(areaHierarchy));
        _taxonHierarchy = taxonHierarchy ?? throw new ArgumentNullException(nameof(taxonHierarchy));
        _cadastralUnits = cadastralUnits ?? throw new ArgumentNullException(nameof(cadastralUnits));
        _customAreas = customAreas ?? throw new ArgumentNullException(nameof(customAreas));
        _areaCountCache = areaCountCache;
        _locationCountCache = locationCountCache;
        _alienSpeciesCategories = alienSpeciesCategories ?? AlienSpeciesCategoryLookup.FromDatabase(_context);
    }
    /// <summary>
    /// Searches for taxa by name using a three-level matching strategy:
    /// 1. Exact matches on scientific or common names
    /// 2. Starts-with matches
    /// 3. Contains matches
    /// Returns up to maxCount results from active taxa (not deleted and have observation data).
    /// </summary>
    public async Task<IEnumerable<TaxonDto>> GetTaxonsAsync(string name, int maxCount = SearchConstants.DefaultMaxTaxonCount, CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Enumerable.Empty<TaxonDto>();
            }

            if (maxCount < SearchConstants.MinTaxonResults || maxCount > SearchConstants.MaxTaxonCount)
            {
                throw new ArgumentException(
                    $"Max count must be between {SearchConstants.MinTaxonResults} and {SearchConstants.MaxTaxonCount}.",
                    nameof(maxCount));
            }

            var searchTerm = name.Trim().ToLower().EscapeSqlLikePattern();

            var matchingIds = GetExactMatches(searchTerm)
                .Union(GetStartsWithMatches(searchTerm))
                .Union(GetContainsMatches(searchTerm))
                .Distinct()
                .Take(maxCount);

            var result = await _context.Set<Taxon>()
                .Where(t => matchingIds.Contains(t.Id))
                .Select(t => new TaxonDto
                {
                    Id = t.Id,
                    ExternalTaxonId = t.ExternalTaxonId,
                    ValidScientificName = t.ValidScientificName,
                    ValidScientificNameAuthorship = t.ValidScientificNameAuthorship,
                    PreferredPopularName = t.PreferredPopularName,
                    TaxonGroupId = t.TaxonGroupId,
                    TaxonRankId = t.TaxonRankId,
                    CumulativeObservationCount = t.CumulativeObservationCount,
                    ExistsInCountry = t.ExistsInCountry
                })
                .ToListAsync(cancellationToken);

            return result;
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Argument validation failed for taxon search with name: {Name}", name);
            throw;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Database error occurred during taxon search for name: {Name}", name);
            throw new ApplicationException("A database error occurred while searching taxa. Please try again later.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Unexpected error during taxon search for name: {Name}", name);
            throw new ApplicationException("An unexpected error occurred while searching taxa. Please contact support if the problem persists.", ex);
        }
    }
    private IQueryable<Taxon> GetActiveTaxa()
    {
        return _context.Set<Taxon>()
            .Where(t => !t.IsDeleted && (t.CumulativeObservationCount > 0 || t.ExistsInCountry));
    }
    private IQueryable<int> GetExactMatches(string searchTerm)
    {
        return GetActiveTaxa()
            .Where(t =>
                t.TaxonNames.Any(tn => !tn.IsDeleted && EF.Functions.Like(tn.ScientificName, searchTerm)) ||
                t.TaxonPopularNames.Any(tpn => !tpn.IsDeleted && EF.Functions.Like(tpn.Name, searchTerm))
            )
            .Select(t => t.Id);
    }
    private IQueryable<int> GetStartsWithMatches(string searchTerm)
    {
        var startsWithPattern = searchTerm + SqlWildcard;

        return GetActiveTaxa()
            .Where(t =>
                t.TaxonNames.Any(tn => !tn.IsDeleted &&
                    EF.Functions.Like(tn.ScientificName, startsWithPattern))
                ||
                t.TaxonPopularNames.Any(tpn => !tpn.IsDeleted &&
                    EF.Functions.Like(tpn.Name, startsWithPattern))
            )
            .Select(t => t.Id);
    }
    private IQueryable<int> GetContainsMatches(string searchTerm)
    {
        var containsPattern = SqlWildcard + searchTerm + SqlWildcard;

        return GetActiveTaxa()
            .Where(t =>
                t.TaxonNames.Any(tn => !tn.IsDeleted &&
                    EF.Functions.Like(tn.ScientificName, containsPattern))
                ||
                t.TaxonPopularNames.Any(tpn => !tpn.IsDeleted &&
                    EF.Functions.Like(tpn.Name, containsPattern))
            )
            .Select(t => t.Id);
    }


    /// <summary>
    /// Sant når filteret peker på ett eller flere geografiske områder.
    ///
    /// Institusjon er bevisst IKKE med: den ligger som denormalisert kolonne på
    /// Observation og trenger ingen oppslagstabell.
    /// </summary>
    private static bool HasAreaFilter(IObservationFilter filter) =>
        filter.MunicipalityIds?.Length > 0 ||
        filter.CountyIds?.Length > 0 ||
        filter.RestrictedAreaIds?.Length > 0 ||
        filter.OceanAreaIds?.Length > 0;

    /// <summary>
    /// Kolonnene som bare listevisningen viser hentes i en egen spørring, og bare for radene
    /// som returneres til klienten. Lookahead-radene utover første side får dem ikke; kontrolleren
    /// kaster dem uansett.
    ///
    /// Hovedspørringen kompileres på nytt for hvert kall (OPTION (RECOMPILE)), og hvert
    /// oppslag i den gjør kompileringen dyrere. Denne spørringen gjenbruker planen sin.
    /// </summary>
    public async Task<List<ObservationDto>> GetObservationsAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default)
    {
        var observations = await FindObservationsAsync(filter, cancellationToken);
        await AddListColumnsToFirstPageAsync(observations, filter, cancellationToken);
        return observations;
    }

    /// <inheritdoc />
    public async Task<List<ObservationDto>> GetOldestObservationsAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default)
    {
        var search = await ResolveListSearchAsync(filter, cancellationToken);
        var (skip, take) = PageWindow(filter);
        var needed = skip + take;

        // SQL Server sorterer NULL først i stigende rekkefølge, så funn uten dato hentes for seg
        // og bare når de daterte ikke fyller siden.
        var ids = await FindObservationIdsAsync(search, DateOrder.OldestFirst, 0, needed, cancellationToken);
        if (ids.Count < needed)
        {
            ids.AddRange(await FindObservationIdsAsync(search, DateOrder.Undated, 0, needed - ids.Count, cancellationToken));
        }

        return await GetObservationsPageAsync(ids, filter, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int[]?> GetSortedObservationIdsAsync(
        ObservationSearchFilterDto filter, ObservationSortDto sort, CancellationToken cancellationToken = default)
    {
        var search = await ResolveListSearchAsync(filter, cancellationToken);

        // Én over grensen er nok til å vite at den er passert.
        var ids = await ObservationSorting.SortedIds(
                _context,
                await MatchingObservationsAsync(search, cancellationToken),
                sort,
                SearchConstants.MaxSortableObservations + 1)
            .ToListAsync(cancellationToken);
        var unique = ids.DistinctBy(id => id).ToArray();

        return unique.Length > SearchConstants.MaxSortableObservations ? null : unique;
    }

    /// <summary>
    /// Alle funnene i filteret, uten rekkefølge.
    ///
    /// Observation har ingen indeks på aktivitet, så med det filteret måtte hele tabellen leses.
    /// Funnene hentes da fra indekstabellen, og de uten lokasjon eller på lokasjoner uten område,
    /// som ikke har rader der, fra Observation. Målt 16.12.2026 for «død», 40 641 funn: 6-9 s fra
    /// Observation, rundt 2 s slik. For de andre filtrene er Observation oftest raskest.
    /// </summary>
    private async Task<IQueryable<Observation>> MatchingObservationsAsync(ListSearch search, CancellationToken cancellationToken)
    {
        var (filter, locationSelection, customAreaLocationIds) = search;
        var matches = ApplyCommonFilters(ListQuery(), filter, locationSelection, customAreaLocationIds);
        if (filter.BehaviorIds is not { Length: > 0 })
        {
            return matches;
        }

        var areaIds = ResolveAreaFilterIds(filter, envelope: null);
        var rows = _context.Set<ObservationEntityIndex>().AsNoTracking();
        if (areaIds.IsUnset)
        {
            var types = LocationAreaEntityTypes;
            rows = rows.Where(idx => types.Contains(idx.EntityTypeId));
        }

        var indexedIds = ApplyAreaFilterToEntityIndex(
                ApplyListViewFiltersToEntityIndex(rows, filter, customAreaLocationIds), areaIds, locationSelection)
            .Select(idx => idx.ObservationId);
        var withoutAreas = await _customAreas.GetLocationsWithoutAreasAsync(cancellationToken);

        // To ledd, ikke ELLER: med ELLER leses hele Observation, og «død» tar 10 s i stedet for 2.
        var ids = indexedIds.Distinct()
            .Concat(matches.Where(o => o.LocationId != null && withoutAreas.Contains(o.LocationId.Value)).Select(o => o.Id))
            .Concat(matches.Where(o => o.LocationId == null).Select(o => o.Id))
            // Det dobbelte, for et funn kan være med i to av leddene.
            .Take(2 * (SearchConstants.MaxSortableObservations + 1));

        return ListQuery().Where(o => ids.Contains(o.Id));
    }

    /// <inheritdoc />
    public async Task<List<ObservationDto>> GetObservationsPageAsync(
        IReadOnlyList<int> sortedIds, ObservationSearchFilterDto filter, CancellationToken cancellationToken = default)
    {
        var (skip, take) = PageWindow(filter);
        var observations = await ProjectInOrderAsync(sortedIds.Skip(skip).Take(take).ToList(), cancellationToken);
        await AddListColumnsToFirstPageAsync(observations, filter, cancellationToken);
        return observations;
    }

    /// <summary>Radene på siden, og de neste sidene som avgjør hvor mange sider som kan velges.</summary>
    private (int Skip, int Take) PageWindow(ObservationSearchFilterDto filter) => filter.IsPaginated
        ? ((filter.PageNumber!.Value - 1) * filter.ResultsPerPage!.Value,
           filter.ResultsPerPage!.Value * _paginationOptions.LookaheadMultiplier)
        : (0, SearchConstants.DefaultMaxObservations);

    private Task AddListColumnsToFirstPageAsync(
        List<ObservationDto> observations, ObservationSearchFilterDto filter, CancellationToken cancellationToken) =>
        AddListColumnsAsync(
            filter.IsPaginated ? observations.Take(filter.ResultsPerPage!.Value).ToList() : observations, cancellationToken);

    private async Task AddListColumnsAsync(List<ObservationDto> observations, CancellationToken cancellationToken)
    {
        if (observations.Count == 0)
        {
            return;
        }

        var ids = observations.Select(o => o.Id).ToList();
        var columns = await _context.Set<Observation>()
            .AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .Select(o => new
            {
                o.Id,
                o.BasisOfRecordId,
                o.BehaviorId,
                o.RegistrationStatusId,
                Dataset = _context.Set<Organization>()
                    .Where(org => org.Id == o.DatasetOrgId && !org.IsDeleted)
                    .Select(org => org.Name)
                    .FirstOrDefault(),
                CountyId = _context.Set<ObservationEntityIndex>()
                    .Where(idx => idx.ObservationId == o.Id && idx.EntityTypeId == (int)ObservationIndexEntityType.County)
                    .Select(idx => idx.EntityId.ToString())
                    .FirstOrDefault(),
                IndividualCount = o.ObservationDetail != null ? o.ObservationDetail.IndividualCount : null,
                Collector = o.ObservationDetail != null ? o.ObservationDetail.Collector : null,
            })
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        foreach (var observation in observations)
        {
            if (!columns.TryGetValue(observation.Id, out var c))
            {
                continue;
            }

            observation.BasisOfRecordId = c.BasisOfRecordId;
            observation.BehaviorId = c.BehaviorId;
            observation.RegistrationStatusId = c.RegistrationStatusId;
            observation.Dataset = c.Dataset;
            observation.CountyId = c.CountyId;
            observation.IndividualCount = c.IndividualCount;
            observation.Collector = c.Collector;
        }
    }

    /// <summary>Filteret med områdene og lokasjonene slått opp.</summary>
    private sealed record ListSearch(
        ObservationSearchFilterDto Filter, LocationSelection? Locations, int[]? CustomAreaLocationIds);

    private async Task<ListSearch> ResolveListSearchAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        filter = await SplitCustomAreaAsync(filter, cancellationToken);
        var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);
        return new ListSearch(filter, locationSelection, customAreaLocationIds);
    }

    private enum DateOrder
    {
        NewestFirst,
        OldestFirst,
        Undated,
    }

    private sealed class DatedObservation
    {
        public int ObservationId { get; init; }

        public DateTime? Dato { get; init; }
    }

    /// <summary>
    /// Begge retningene kan leses rett ut av indeksene med dato som nøkkel: den ene er den
    /// andre lest baklengs. Derfor snus også ID-en med datoen.
    /// </summary>
    private static IQueryable<DatedObservation> InDateOrder(IQueryable<DatedObservation> rows, DateOrder order) => order switch
    {
        DateOrder.OldestFirst => rows.Where(x => x.Dato != null).OrderBy(x => x.Dato).ThenBy(x => x.ObservationId),
        DateOrder.Undated => rows.Where(x => x.Dato == null).OrderBy(x => x.ObservationId),
        _ => rows.OrderByDescending(x => x.Dato).ThenByDescending(x => x.ObservationId),
    };

    private static IQueryable<DatedObservation> Dated(IQueryable<Observation> query) =>
        query.Select(o => new DatedObservation { ObservationId = o.Id, Dato = o.DateTimeCollected });

    private static IQueryable<DatedObservation> Dated(IQueryable<ObservationEntityIndex> query) =>
        query.Select(idx => new DatedObservation { ObservationId = idx.ObservationId, Dato = idx.DateTimeCollected });

    private async Task<List<ObservationDto>> FindObservationsAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        var search = await ResolveListSearchAsync(filter, cancellationToken);
        var (skip, take) = PageWindow(filter);

        var ids = await FindBranchedObservationIdsAsync(search, DateOrder.NewestFirst, skip, take, cancellationToken);

        // HISTORISKE OMRÅDER: SIDENS ID-ER FØRST
        //
        // Med projeksjonen i samme spørring henter SQL Server kolonnene til alle
        // treffene i området før sorteringen, ved å slå sammen tre hele indekser på
        // Observation. ID-spørringen trenger bare LocationId og DateTimeCollected,
        // som IX_LocationId dekker, og projeksjonen leser bare sidens rader. Målt for
        // historisk:kommune + takson:Order: 5,0 s til 0,75 s.
        //
        // Ikke sammen med matrikkelenheter: med OR mot lokasjonslisten fikk
        // ID-spørringen en dårligere plan, 4,4 s til 7,4 s.
        if (ids == null && search.Locations is { HistoricalAreaIds: not null, CadastralLocationIds: null })
        {
            ids = await FindFilteredObservationIdsAsync(search, DateOrder.NewestFirst, skip, take, cancellationToken);
        }

        if (ids != null)
        {
            return await ProjectInOrderAsync(ids, cancellationToken);
        }

        // Felles filtre (taksongruppe, kategori, område, atferd, presisjon, periode)
        var query = ApplyCommonFilters(ListQuery(), search.Filter, search.Locations, search.CustomAreaLocationIds);

        query = query.OrderByDescending(o => o.DateTimeCollected)
                     .ThenByDescending(o => o.Id);

        if (skip > 0)
        {
            query = query.Skip(skip);
        }
        query = query.Take(take);

        return await ProjectObservationsAsync(query, cancellationToken);
    }

    /// <summary>
    /// Taggen plukkes opp av QueryHintInterceptor, som legger på OPTION (RECOMPILE) og valg av
    /// riktig query plan.
    /// </summary>
    private IQueryable<Observation> ListQuery() =>
        _context.Set<Observation>()
            .AsNoTracking()
            .TagWith(QueryHintInterceptor.RecompileTag);

    private async Task<List<int>> FindObservationIdsAsync(
        ListSearch search, DateOrder order, int skip, int take, CancellationToken cancellationToken) =>
        await FindBranchedObservationIdsAsync(search, order, skip, take, cancellationToken)
        ?? await FindFilteredObservationIdsAsync(search, order, skip, take, cancellationToken);

    private async Task<List<int>> FindFilteredObservationIdsAsync(
        ListSearch search, DateOrder order, int skip, int take, CancellationToken cancellationToken)
    {
        var rows = InDateOrder(
            Dated(ApplyCommonFilters(ListQuery(), search.Filter, search.Locations, search.CustomAreaLocationIds)), order);
        if (skip > 0)
        {
            rows = rows.Skip(skip);
        }

        return await rows.Take(take).Select(x => x.ObservationId).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Sidens ID-er når filteret kan deles i grener som hver er datosortert i en indeks, eller
    /// null når den vanlige spørringen skal brukes.
    /// </summary>
    private async Task<List<int>?> FindBranchedObservationIdsAsync(
        ListSearch search, DateOrder order, int skip, int take, CancellationToken cancellationToken)
    {
        var (filter, locationSelection, customAreaLocationIds) = search;

        // KUN SKJULTE FUNN: la den filtrerte indeksen drive spørringen.
        //
        // Skjulte funn er så få (7 267 av 61 millioner, 17.11.2026) at grenene under må lese
        // hele området eller verdien sin før TOP-en er fylt. IX_Observation_HiddenByAnnotation
        // har bare de skjulte, sortert på dato, så den vanlige stien finner siden der og
        // sjekker resten av filteret per rad. Målt direkte i SQL for 8 fylker: 0,5-0,6 s per
        // fylke som grener, 4,1 s i alt, mot 29-35 ms fra indeksen.
        if (filter.HiddenObservations == HiddenObservationFilter.Only)
        {
            return null;
        }

        if (HasAreaFilter(filter))
        {
            // OMRÅDEFILTER: la ObservationEntityIndex drive spørringen.
            //
            // Skrevet mot Observation blir områdefilteret et EXISTS mot
            // indekstabellen, og sorteringen på DateTimeCollected tvinger
            // optimalisereren til å velge mellom to dårlige planer: sortere alle
            // treff i området (millioner av rader), eller scanne datoindeksen på
            // Observation og probe EXISTS per rad til TOP-en er fylt.
            //
            // Målt: den andre planen ga 161 regresjoner da IX_Observation_ListView
            // gjorde den billig nok til å bli valgt. «havomraade:tung +
            // verneomraade:tung» gikk fra 4446 til 11 788 ms.
            //
            // Indekstabellen har både DateTimeCollected og alle filterkolonnene.
            // Med IX_OEI_AreaListView, nøklet (EntityTypeId, EntityId,
            // DateTimeCollected DESC, ObservationId DESC), kommer radene ut ferdig
            // sortert innenfor hvert område — og da kan TOP-en stoppe tidlig.
            return await GetAreaFilteredObservationIdsAsync(
                filter, locationSelection, customAreaLocationIds, order, skip, take, cancellationToken);
        }

        // EGENDEFINERT OMRÅDE: les fra indekstabellen, se GetCustomAreaObservationIdsAsync.
        if (customAreaLocationIds != null && locationSelection == null)
        {
            var egendefinert = await GetCustomAreaObservationIdsAsync(
                filter, customAreaLocationIds, order, skip, take, cancellationToken);
            if (egendefinert != null)
            {
                return egendefinert;
            }
        }

        // FLERVERDIFILTER PÅ EN SORTERT INDEKS: én gren per verdi, se
        // GetBranchedObservationIdsAsync.
        return await GetBranchedObservationIdsAsync(
            filter, locationSelection, customAreaLocationIds, order, skip, take, cancellationToken);
    }

    /// <summary>
    /// Høyeste antall grener. Over dette brukes IN-formen som før.
    ///
    /// Grening har kjent kost — én spørring per verdi, målt til 16-19 ms hver,
    /// uavhengig av om verdien har 1 eller 29 millioner observasjoner. IN-formen
    /// er et lotteri: 20 ms når settet inneholder en vanlig verdi, 2520 ms når
    /// alle verdiene er selektive. Taket er der den kjente kosten slutter å være
    /// åpenbart bedre enn lotteriets dårlige utfall.
    /// </summary>
    private const int MaxBranches = 8;

    /// <summary>
    /// Høyeste antall OMRÅDEgrener. Eget tak, høyere enn <see cref="MaxBranches"/>,
    /// fordi områdegrenene er billigere og mer forutsigbare: hver er et rent
    /// range seek på (EntityTypeId, EntityId, DateTimeCollected DESC) og måles i 2-4 ms.
    ///
    /// Taket er ikke en ytelsesavveining, men en grense mot misbruk. Norge har 357
    /// kommuner, og det største reelle valget er alle kommunene i et fylke pluss
    /// noen verneområder — godt under 64. Validatoren tillater 500 id-er per liste,
    /// altså 1500 grener til sammen, og hver gren er også en plankompilering.
    /// </summary>
    private const int MaxAreaBranches = 64;

    /// <summary>
    /// Høyeste antall kandidatrader grenformen får holde i minnet samtidig.
    ///
    /// Grenformen henter TOP(skip + take) per gren og fletter i minnet, så
    /// minnebruken er grener × (skip + take) — ikke (skip + take). Antall grener
    /// har sitt tak i <see cref="MaxAreaBranches"/> og offsettet sitt i
    /// <see cref="SearchConstants.MaxObservationSkip"/>, men PRODUKTET hadde ingen:
    /// 64 grener à 100 000 + 40 000 er 8,96 millioner rader, rundt 215 MB i
    /// listen før flettingen, fra ett anonymt kall — og 32 slike samtidig er
    /// tillatt av rate limiteren.
    ///
    /// Over budsjettet brukes ELLER-formen. Den er tregere per spørring, men
    /// sorterer og paginerer i databasen og holder ingenting i minnet. Normale
    /// brukerreiser ligger langt under: side 1 med 10 per side er 40 rader per
    /// gren, altså 2 560 for 64 grener. Det er de dype offsetene som faller over,
    /// og dit kommer frontend aldri — lookahead-pagineringen ber om noen sider om
    /// gangen, ikke side 11 à 10 000.
    ///
    /// 500 000 rader er rundt 8 MB kandidater. Settes det høyere, er det
    /// minnebruk per samtidig forespørsel som øker, ikke responstid som synker.
    /// </summary>
    private const int MaxBranchCandidates = 500_000;

    /// <summary>
    /// Skal ELLER-formen brukes i stedet for grenformen?
    ///
    /// Offentlig og statisk fordi den er verdt å teste for seg, som
    /// <see cref="QueryHintInterceptor.Rewrite"/>: regelen er to tak og ett produkt,
    /// og det var nettopp det manglende produktet som gjorde at 64 lovlige grener
    /// kunne dra 8,96 millioner rader inn i minnet. En stille bom her koster mer enn
    /// et litt bredere API.
    ///
    /// <paramref name="trengs"/> er <c>skip + take</c> — antall rader HVER gren
    /// henter. Produktet regnes i long: grener × trengs går forbi int.MaxValue lenge
    /// før noen av takene hver for seg ser urimelige ut.
    /// </summary>
    public static bool BrukEllerFormen(int grener, int trengs) =>
        grener > MaxAreaBranches || (long)grener * trengs > MaxBranchCandidates;

    /// <summary>
    /// Henter observasjons-IDene i datosortert rekkefølge med én spørring per
    /// verdi i ett flerverdifilter. Returnerer null når grening ikke gjelder.
    ///
    /// HVORFOR
    /// Både institusjon og taksongruppe har indekser med verdien som første
    /// nøkkelkolonne. Med én verdi blir det ett sammenhengende intervall, og
    /// SQL Server kan lese det baklengs for å få DateTimeCollected DESC. Da
    /// stopper TOP-en på de første radene.
    ///
    /// Med IN over to verdier blir det to intervaller, og rekkefølgen kan ikke
    /// bevares på tvers av dem. Planen må hente alle treffene og sortere før
    /// TOP-en kan tas. Målt på Observation-listevisningen, side 1:
    ///
    ///   Molltax (22 872 obs) alene                      18 ms
    ///   Veterinærinstituttet (32 obs) alene             18 ms
    ///   begge sammen                                  2520 ms
    ///   Hjuldyr (44 519) + Mesozoa (1)                 344 ms
    ///
    /// Legges en vanlig verdi til settet, forsvinner problemet: med Birdlife
    /// Norge (29,2 M) i settet er fem institusjoner 20 ms, fordi optimalisereren
    /// da forlater indeksen og skanner datoindeksen i stedet — og treffer nok
    /// rader med en gang. Problemet oppstår altså nøyaktig når ALLE verdiene er
    /// selektive.
    ///
    /// Spørringen er allerede merket med RecompileTag, så dette er ikke dårlige
    /// estimater: optimalisereren ser de faktiske verdiene og velger likevel
    /// sorteringsplanen. OPTION (RECOMPILE) kan derfor ikke løse det.
    ///
    /// HVORFOR SVARET BLIR DET SAMME
    /// Det globale topp-K ligger alltid i unionen av gren-vise topp-K: en rad som
    /// ikke er blant de K nyeste i sin egen gren, kan ikke være blant de K nyeste
    /// samlet. Derfor henter hver gren skip+take rader. Samme argument som
    /// <see cref="GetAreaFilteredObservationIdsAsync"/> hviler på.
    /// </summary>
    private async Task<List<int>?> GetBranchedObservationIdsAsync(
        IObservationFilter filter, LocationSelection? locationSelection, int[]? customAreaLocationIds, DateOrder order,
        int skip, int take, CancellationToken cancellationToken)
    {
        // Institusjon først: den har det klart verste utslaget. Er begge
        // dimensjonene flerverdi, blir den andre et restledd inne i hver gren —
        // grenen seeker fortsatt på ett intervall, så rekkefølgen holder.
        var organisasjoner = filter.OrganizationIds;
        var taksongrupper = filter.TaxonGroupIds;

        Func<int, IObservationFilter> lagGrenfilter;
        int[] verdier;

        if (organisasjoner is { Length: > 1 and <= MaxBranches })
        {
            verdier = organisasjoner;
            lagGrenfilter = verdi => new SingleValueFilter(filter, organizationIds: [verdi]);
        }
        else if (taksongrupper is { Length: > 1 and <= MaxBranches })
        {
            verdier = taksongrupper;
            lagGrenfilter = verdi => new SingleValueFilter(filter, taxonGroupIds: [verdi]);
        }
        else
        {
            return null;
        }

        var trengs = skip + take;

        // SAMME BUDSJETT SOM OMRÅDEGRENENE — DET MANGLET HER
        //
        // Minnebruken er grener × (skip + take), ikke (skip + take): hver gren
        // henter TOP(trengs), og alt flettes i kandidater-listen under. Takene hver
        // for seg ser rimelige ut — 8 grener, 100 000 i offset, 10 000 per side —
        // men PRODUKTET hadde ingen vakt: side 11 à 10 000 med åtte organisasjoner
        // er 8 × 110 000 = 880 000 rader, 1,76 ganger budsjettet, fra ett anonymt
        // kall. Rate limiteren tillater 32 slike samtidig.
        //
        // Vakten fantes allerede og var i bruk for områdegrenene; den var bare ikke
        // koblet inn her. Over budsjettet returnerer vi null, og kalleren faller
        // gjennom til den vanlige stien: tregere per spørring, men den sorterer og
        // paginerer i databasen og holder ingenting i minnet. Normale brukerreiser
        // ligger langt under — side 1 med 10 per side er 8 × 50 = 400 rader.
        if (BrukEllerFormen(verdier.Length, trengs))
            return null;

        var kandidater = new List<DatedObservation>();

        foreach (var verdi in verdier)
        {
            var gren = ApplyCommonFilters(ListQuery(), lagGrenfilter(verdi), locationSelection, customAreaLocationIds);
            kandidater.AddRange(await InDateOrder(Dated(gren), order).Take(trengs).ToListAsync(cancellationToken));
        }

        return MergeBranches(kandidater, order, skip, take);
    }

    /// <summary>
    /// Filteret uendret, bortsett fra én dimensjon som byttes ut.
    ///
    /// Grenene i <see cref="GetBranchedObservationIdsAsync"/> trenger samme filter
    /// med én verdi i stedet for flere. Null betyr «uendret», ikke «tøm» — ingen
    /// gren har bruk for å fjerne en dimensjon.
    /// </summary>
    private sealed class SingleValueFilter(
        IObservationFilter inner,
        int[]? taxonGroupIds = null,
        int[]? organizationIds = null) : IObservationFilter
    {
        public int[]? TaxonGroupIds => taxonGroupIds ?? inner.TaxonGroupIds;
        public int[]? OrganizationIds => organizationIds ?? inner.OrganizationIds;

        public int[]? TaxonIds => inner.TaxonIds;
        public bool IncludeDescendantTaxa => inner.IncludeDescendantTaxa;
        public int[]? CategoryIds => inner.CategoryIds;
        public string[]? MunicipalityIds => inner.MunicipalityIds;
        public string[]? CountyIds => inner.CountyIds;
        public string[]? RestrictedAreaIds => inner.RestrictedAreaIds;
        public string[]? OceanAreaIds => inner.OceanAreaIds;
        public string[]? CadastralUnitIds => inner.CadastralUnitIds;
        public int[]? HistoricalAreaIds => inner.HistoricalAreaIds;
        public string? CustomAreaWkt => inner.CustomAreaWkt;
        public int[]? BehaviorIds => inner.BehaviorIds;
        public int[]? BasisOfRecordIds => inner.BasisOfRecordIds;
        public int? RegistrationStatusId => inner.RegistrationStatusId;
        public CoordinatePrecisionDto? CoordinatePrecision => inner.CoordinatePrecision;
        public PeriodDto? Period => inner.Period;
        public int[]? DatasetOrgIds => inner.DatasetOrgIds;
        public bool ExcludeDatasets => inner.ExcludeDatasets;
        public int[]? ProjectOrgIds => inner.ProjectOrgIds;
        public int[]? ObservationIds => inner.ObservationIds;
        public bool? WithImages => inner.WithImages;
        public bool? ChangedByAnnotation => inner.ChangedByAnnotation;
        public HiddenObservationFilter HiddenObservations => inner.HiddenObservations;
        public bool? Sensitive => inner.Sensitive;
        public bool? UncertainIdentification => inner.UncertainIdentification;
        public bool? Introduced => inner.Introduced;
    }

    /// <summary>
    /// Henter de N neste observasjons-IDene i datosortert rekkefølge, drevet av
    /// ObservationEntityIndex i stedet for Observation.
    ///
    /// HVORFOR EGEN STI
    /// Områdefilteret er en mange-til-mange-relasjon og kan ikke bli en kolonne på
    /// Observation. Skrevet som EXISTS mot indekstabellen må optimalisereren velge
    /// mellom å sortere alle treff i området, eller å scanne datoindeksen og probe
    /// per rad. Begge er dårlige når området er stort og de øvrige filtrene smale.
    ///
    /// Her er området i stedet NØKKELEN vi seeker på, og dato er neste
    /// nøkkelkolonne — så radene kommer ferdig sortert og TOP-en stopper tidlig.
    ///
    /// DISTINCT er nødvendig, ikke defensivt: verneområder overlapper, og velges
    /// både en kommune og et fylke, treffer samme observasjon to rader. Uten den
    /// ville en observasjon dukket opp flere ganger i lista.
    /// </summary>
    private async Task<List<int>> GetAreaFilteredObservationIdsAsync(
        ObservationSearchFilterDto filter, LocationSelection? locationSelection, int[]? customAreaLocationIds, DateOrder order,
        int skip, int take, CancellationToken cancellationToken)
    {
        // Alle de fem listene forhåndsfiltreres mot områder som faktisk finnes i
        // indeksen, ikke bare fylkene. Hver gjenstående id blir én egen spørring i
        // løkka under, med sitt eget RECOMPILE — så en liste med 500 vilkårlige
        // tall ville blitt 500 tur-retur og 500 plankompileringer for null treff.
        // Filtrert bort her forsvinner grenen i stedet helt.
        var municipalityIds = _areaHierarchy.FilterToExistingAreas(
            _areaHierarchy.FidsToEntityIds(filter.MunicipalityIds),
            (int)ObservationIndexEntityType.Municipality);
        var countyIds       = _areaHierarchy.FidsToEntityIds(filter.CountyIds);
        var svalbardIds     = _areaHierarchy.FilterToExistingAreas(
            countyIds, (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen);
        countyIds           = _areaHierarchy.FilterToExistingAreas(
            countyIds, (int)ObservationIndexEntityType.County);
        var restrictedIds   = _areaHierarchy.FilterToExistingAreas(
            _areaHierarchy.RestrictedAreaFidsToEntityIds(filter.RestrictedAreaIds),
            (int)ObservationIndexEntityType.RestrictedArea);
        var oceanIds        = _areaHierarchy.FilterToExistingAreas(
            _areaHierarchy.FidsToEntityIds(filter.OceanAreaIds),
            (int)ObservationIndexEntityType.OceanArea);

        // ÉN GREN PER OMRÅDE, SLÅTT SAMMEN MED UNION ALL
        //
        // Det nærliggende er ett predikat med ELLER over alle områdene. Da kan
        // ikke IX_OEI_AreaListView (EntityTypeId, EntityId, DateTimeCollected
        // DESC) lenger levere radene ferdig sortert: optimizeren må slå sammen
        // flere strømmer, og materialiserer i stedet alle treff i områdene før
        // den sorterer. For største fylke er det 7 976 997 rader.
        //
        // Målt, topp 40 datosortert:
        //   ett fylke                              2 ms
        //   to fylker med IN                     986 ms
        //   to fylker som UNION ALL av TOP-er      4 ms
        //
        // Med én gren per område blir hver et rent søk som stopper etter sine
        // egne skip+take rader. Deretter slås maks (antall områder × skip+take)
        // rader sammen.
        //
        // AT DETTE ER KORREKT hviler på at en rad i den globale topp N
        // nødvendigvis er i sitt eget områdes topp N: alle rader foran den i
        // samme område er også foran den globalt. Tar vi skip+take fra hvert
        // område, kan ingen rad som skulle vært med mangle.
        var omraader = new List<(int Type, int[] Ids)>
        {
            ((int)ObservationIndexEntityType.Municipality, municipalityIds),
            ((int)ObservationIndexEntityType.County, countyIds),
            // Svalbard/Bjørnøya/Jan Mayen slås opp med fylkes-IDene, som ellers
            // i løsningen. Uten denne grenen ville et fylkesvalg på Svalbard
            // gitt treff på kartet og tom liste. ID-ene er forhåndsfiltrert, så
            // grenen forsvinner helt for et vanlig fylke.
            ((int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen, svalbardIds),
            ((int)ObservationIndexEntityType.RestrictedArea, restrictedIds),
            ((int)ObservationIndexEntityType.OceanArea, oceanIds),
        };

        // GRENENE KJØRES HVER FOR SEG OG SLÅS SAMMEN I MINNET
        //
        // Først forsøkt som ett UNION ALL via Concat, men EF Core klarer ikke
        // oversette OrderBy+Take inne i en operand til en mengdeoperasjon.
        // Separate kall er uansett tryggere: hver gren er en spørring
        // optimizeren ikke kan ta feil av.
        //
        // Kostnaden er ett tur-retur per område. Med femten fylker er det
        // femten kall à 2–4 ms mot ett på 1736 ms.
        // OVER TAKET KOSTER ÉN SPØRRING PER OMRÅDE MER ENN DEN SPARER
        //
        // Hver gren er både en tur-retur og en PLANKOMPILERING, siden den er merket
        // med RecompileTag (~20 ms målt). Femten fylker er femten raske kall, men
        // filtervalidatoren tillater 500 id-er per liste, og kommune + verneområde +
        // havområde gir da 1500 grener — rundt 30 s SQL-CPU og 1500 sekvensielle
        // tur-returer for ÉN forespørsel på et anonymt endepunkt.
        //
        // Over taket brukes ELLER-formen i stedet: tregere per spørring, men én
        // spørring, og sortering og paginering blir igjen på databasen. Taket er satt
        // romslig nok til at ingen reell brukerreise treffer det.
        // To tak, ikke ett: antall grener, OG hvor mange rader de til sammen drar inn
        // i minnet. Hver gren henter TOP(skip + take), så et dypt offset gjør en
        // lovlig grenmengde til hundrevis av megabyte. Se MaxBranchCandidates.
        //
        // Matrikkelenhetene og de historiske områdene er én gren til, se under løkka. Kanten til
        // et oppdelt egendefinert område kommer på samme plass og leses som polygonet ellers, se
        // CustomAreaLocationBranchesAsync.
        var kant = IsCustomAreaEdge(filter);
        var lokasjonsgrener = locationSelection == null ? 0 : (kant ? 2 : 1);
        var grener = omraader.Sum(o => o.Ids.Length) + lokasjonsgrener;
        var overTaket = BrukEllerFormen(grener, skip + take);

        // Med lokasjonene til et egendefinert område må hver gren lese hele området fra
        // columnstore, så grenene stopper ikke tidlig og koster én skanning hver. ELLER-formen
        // gjør det i én. Målt 16.11.2026 med Oslo-polygonet: 60 kommuner 13 s som grener.
        if (overTaket || customAreaLocationIds != null)
        {
            if (overTaket)
                _logger.LogInformation(
                    "Områdefilteret ga {Grener} grener og {Kandidater} kandidatrader (tak {GrenTak} / {KandidatTak}). Bruker ELLER-formen.",
                    grener, (long)grener * (skip + take), MaxAreaBranches, MaxBranchCandidates);

            var orIds = new AreaFilterIds(
                municipalityIds, countyIds, svalbardIds, restrictedIds, oceanIds,
                IsUnset: false, IsEmptied: false);

            // GROUP BY ObservationId, ikke DISTINCT på (id, dato).
            //
            // Distinct på paret ville hvilt på at datoen er den samme på alle
            // områderadene til en observasjon. Den er denormalisert per rad, og
            // ingenting håndhever det: et skript som skriver områderader for bare
            // noen områdetyper, kan få to rader for samme observasjon til å
            // drifte fra hverandre — det er nettopp hva
            // CheckAreaIndexDrift.sql finnes for. Da ville paret overlevd
            // dedupliseringen, observasjonen dukket opp to ganger i samme side, og
            // siden inneholdt færre distinkte observasjoner enn den skulle. Grenformen
            // grupperer på ObservationId og ville gitt én. Samme filter, ulike sider
            // over og under taket.
            //
            // Max(dato) velger én verdi deterministisk. Grenformen tar g.First(),
            // som ved drift kan velge en annen rad — men den driften er en
            // datafeil, ikke et tilfelle noen av stiene skal gi et pent svar på.
            var rader = ApplyAreaFilterToEntityIndex(
                    ApplyListViewFiltersToEntityIndex(
                        _context.Set<ObservationEntityIndex>()
                            .AsNoTracking()
                            .TagWith(QueryHintInterceptor.RecompileTag),
                        filter,
                        customAreaLocationIds),
                    orIds,
                    locationSelection)
                .Select(idx => new { idx.ObservationId, idx.DateTimeCollected });

            // Kantlokasjoner uten områderader har ingen rader i indekstabellen, så de hentes fra
            // Observation som i grenformen, se CustomAreaLocationBranchesAsync. Det er sjelden noen.
            var utenOmraader = kant
                ? await _customAreas.GetLocationsWithoutAreasAsync(locationSelection!.CadastralLocationIds!, cancellationToken)
                : [];
            if (utenOmraader.Length > 0)
            {
                rader = rader.Concat(
                    ApplyCommonFilters(_context.Set<Observation>().AsNoTracking(), filter, null, utenOmraader, NoAreaFilter)
                        .Select(o => new { ObservationId = o.Id, o.DateTimeCollected }));
            }

            var unike = rader
                .GroupBy(x => x.ObservationId)
                .Select(g => new DatedObservation { ObservationId = g.Key, Dato = g.Max(x => x.DateTimeCollected) });

            return await InDateOrder(unike, order)
                .Skip(skip)
                .Take(take)
                .Select(x => x.ObservationId)
                .ToListAsync(cancellationToken);
        }

        var trengs = skip + take;
        var kandidater = new List<DatedObservation>();

        foreach (var (type, ids) in omraader)
        {
            foreach (var id in ids)
            {
                kandidater.AddRange(await AreaBranchAsync(type, id, filter, order, trengs, cancellationToken));
            }
        }

        // MATRIKKELENHETENE OG DE HISTORISKE OMRÅDENE SOM EGEN GREN
        //
        // De OR-es med områdene, og samme topp-N-argument gjelder: en rad i den
        // globale topp N er i topp N av grenen sin. Grenen går mot Observation, som
        // har én rad per observasjon og IX_Observation_LocationId. Mot indekstabellen
        // ville TOP-en talt flere rader per observasjon og levert for få.
        if (locationSelection != null)
        {
            kandidater.AddRange(kant
                ? await CustomAreaLocationBranchesAsync(filter, locationSelection.CadastralLocationIds!, order, trengs, cancellationToken)
                : await LocationBranchAsync(filter, locationSelection, customAreaLocationIds, order, trengs, cancellationToken));
        }

        return MergeBranches(kandidater, order, skip, take);
    }

    /// <summary>
    /// Listevisningen for et egendefinert område uten andre områdefiltre, se
    /// <see cref="CustomAreaLocationBranchesAsync"/>.
    ///
    /// Uten dette må alle funnene på polygonets lokasjoner hentes fra Observation og sorteres
    /// før siden kan tas: målt 4-5 s for sentrale Oslo. Null når grenene blir for mange, og da
    /// brukes den vanlige stien.
    /// </summary>
    private async Task<List<int>?> GetCustomAreaObservationIdsAsync(
        IObservationFilter filter, int[] customAreaLocationIds, DateOrder order, int skip, int take,
        CancellationToken cancellationToken)
    {
        var trengs = skip + take;
        if (BrukEllerFormen(2, trengs)) return null;

        return MergeBranches(
            await CustomAreaLocationBranchesAsync(filter, customAreaLocationIds, order, trengs, cancellationToken), order, skip, take);
    }

    /// <summary>
    /// De <paramref name="trengs"/> første funnene i ett område. Området er nøkkelen det søkes
    /// på, og dato neste nøkkelkolonne, så TOP-en kan stoppe tidlig.
    /// </summary>
    private async Task<List<DatedObservation>> AreaBranchAsync(
        int type, int id, IObservationFilter filter, DateOrder order, int trengs, CancellationToken cancellationToken)
    {
        var kilde = _context.Set<ObservationEntityIndex>()
            .AsNoTracking()
            .TagWith(QueryHintInterceptor.RecompileTag);
        if (NeedsLookupsOutsideAreaListIndexes(filter))
            kilde = kilde.TagWith(QueryHintInterceptor.NoRowGoalTag);

        var rader = ApplyListViewFiltersToEntityIndex(
            kilde.Where(idx => idx.EntityTypeId == type && idx.EntityId == id),
            filter,
            null);

        return await InDateOrder(Dated(rader), order).Take(trengs).ToListAsync(cancellationToken);
    }

    // Områdetypene alle lokasjoner med områderader har en rad i, de samme som
    // CustomAreaService deler polygonet etter.
    private static readonly int[] LocationAreaEntityTypes =
    [
        (int)ObservationIndexEntityType.Municipality,
        (int)ObservationIndexEntityType.OceanArea,
        (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen,
    ];

    /// <summary>
    /// De <paramref name="trengs"/> første funnene på lokasjonene i et egendefinert område, eller
    /// på kanten av et oppdelt.
    ///
    /// Én spørring mot indekstabellen for alle lokasjonene, gruppert på observasjonen fordi en
    /// lokasjon ved kysten kan ligge i både en kommune og et havområde. Målt rundt Oslo med
    /// 210 000-277 000 lokasjoner: 0,26-0,28 s for galleriet og 0,34-0,44 s for listen. Med én
    /// spørring per område polygonet dekker mye av og én mot Observation for resten var det
    /// 0,46-0,99 s, og med én per område for kanten alene 2,0-2,3 s.
    ///
    /// Lokasjonene uten områderader har ingen rader av disse typene, så de hentes fra
    /// Observation. Det er sjelden noen.
    /// </summary>
    private async Task<List<DatedObservation>> CustomAreaLocationBranchesAsync(
        IObservationFilter filter, int[] locationIds, DateOrder order, int trengs, CancellationToken cancellationToken)
    {
        var types = LocationAreaEntityTypes;
        var rader = ApplyListViewFiltersToEntityIndex(
                _context.Set<ObservationEntityIndex>()
                    .AsNoTracking()
                    .TagWith(QueryHintInterceptor.RecompileTag)
                    .Where(idx => types.Contains(idx.EntityTypeId)),
                filter,
                locationIds)
            .GroupBy(idx => idx.ObservationId)
            .Select(g => new DatedObservation { ObservationId = g.Key, Dato = g.Max(idx => idx.DateTimeCollected) });
        var kandidater = await InDateOrder(rader, order).Take(trengs).ToListAsync(cancellationToken);

        var utenOmraader = await _customAreas.GetLocationsWithoutAreasAsync(locationIds, cancellationToken);
        if (utenOmraader.Length > 0)
        {
            kandidater.AddRange(await LocationBranchAsync(filter, null, utenOmraader, order, trengs, cancellationToken));
        }

        return kandidater;
    }

    /// <summary>
    /// De <paramref name="trengs"/> første funnene på et sett lokasjoner. Grenen går mot
    /// Observation, som har én rad per observasjon og IX_Observation_LocationId. Mot
    /// indekstabellen ville TOP-en talt flere rader per observasjon og levert for få.
    /// </summary>
    private async Task<List<DatedObservation>> LocationBranchAsync(
        IObservationFilter filter, LocationSelection? locationSelection, int[]? customAreaLocationIds, DateOrder order,
        int trengs, CancellationToken cancellationToken)
    {
        var rader = ApplyCommonFilters(ListQuery(), filter, locationSelection, customAreaLocationIds, NoAreaFilter);

        return await InDateOrder(Dated(rader), order).Take(trengs).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Fletter grenene til én side.
    ///
    /// Deduplisering er nødvendig, ikke defensiv: en observasjon kan ligge i
    /// flere av de valgte områdene — en kommune og fylket over den, eller to
    /// overlappende verneområder — og ville ellers dukket opp flere ganger.
    ///
    /// Sorteringen må være identisk med <see cref="InDateOrder"/>. NULL-dato sorterer sist
    /// synkende, som i SQL. Stigende finnes den ikke sammen med daterte funn.
    /// </summary>
    private static List<int> MergeBranches(List<DatedObservation> kandidater, DateOrder order, int skip, int take)
    {
        var unike = kandidater.DistinctBy(x => x.ObservationId);
        var sortert = order == DateOrder.NewestFirst
            ? unike.OrderByDescending(x => x.Dato).ThenByDescending(x => x.ObservationId)
            : unike.OrderBy(x => x.Dato).ThenBy(x => x.ObservationId);

        return sortert.Skip(skip).Take(take).Select(x => x.ObservationId).ToList();
    }

    /// <summary>
    /// Speiler ApplyCommonFilters, men mot ObservationEntityIndex.
    ///
    /// Alle filtrene listevisningen bruker finnes som denormaliserte kolonner på
    /// indekstabellen. Avviker denne fra ApplyCommonFilters, gir de to stiene
    /// ulike resultater for samme filter — derfor står de side om side og bør
    /// endres sammen.
    /// </summary>
    /// <summary>
    /// Områdefilteret mot indekstabellen, som EXISTS mot radene for de valgte
    /// områdene.
    ///
    /// Kan ikke bli et kolonnepredikat: en observasjon har én rad per områdetype,
    /// og filteret er en OR på tvers av dem. Ytterspørringen står på kommuneraden
    /// for å få én rad per observasjon, så områdevalget må slås opp på søsterrader.
    /// </summary>
    private IQueryable<ObservationEntityIndex> ApplyAreaFilterToEntityIndex(
        IQueryable<ObservationEntityIndex> query, AreaFilterIds ids, LocationSelection? locationSelection, bool useStoredList = true)
    {
        var locationRows = locationSelection?.Apply(_context, query, useStoredList);

        if (ids.IsUnset)
        {
            return locationRows ?? query;
        }

        if (ids.IsEmptied && locationRows != null)
        {
            return locationRows;
        }

        var municipalityIds = ids.Municipality;
        var countyIds = ids.County;
        var svalbardIds = ids.Svalbard;
        var restrictedIds = ids.Restricted;
        var oceanIds = ids.Ocean;

        // FORANKRET PÅ OMRÅDERADEN, IKKE SLÅTT OPP SOM SØSTERRAD
        //
        // Hver rad i indekstabellen ER «observasjon X i område Y», med
        // LocationId denormalisert på samme rad. Når filteret spør etter
        // observasjoner i bestemte områder, er områderaden altså selve treffet
        // — den trenger ikke slås opp.
        //
        // Før sto dette som EXISTS mot en søsterrad, og da måtte indekstabellen
        // leses to ganger: én gang for alle radene, én gang til for å avgjøre
        // hvilke observasjoner som kvalifiserte. Målt på Oslo-utsnittet:
        //
        //   7 fylker                              2593 → 1052 ms
        //   kommune + verneområde + havområde     1444 → 1037 ms
        //
        // Områdefilteret var 1413 av 3070 ms i det tregeste lokasjonskallet.
        //
        // OVERLAPP DOBBELTTELLES IKKE. En observasjon i både kommune og
        // havområde får to rader som begge treffer, men kalleren teller
        // COUNT(DISTINCT ObservationId). Verifisert på et ekte overlapp —
        // kommune 4215 og havområde 13 deler 301 observasjoner — der begge
        // formene gir 71 305 lokasjoner og 2 439 265 observasjoner, null avvik.
        //
        // IKKE I KONFLIKT MED ADVARSELEN I GetLocationsAsync. Den gjelder å
        // forankre på kommuneraden UTEN områdefilter; da faller havet, Svalbard
        // og alt utenfor kommunegrensene stille ut. Med et områdefilter er det
        // nettopp de valgte områdene vi vil ha, så forankringen er riktig.
        var areaRows = query.Where(idx =>
            (idx.EntityTypeId == (int)ObservationIndexEntityType.Municipality && municipalityIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.County && countyIds.Contains(idx.EntityId)) ||
            // Svalbard/Bjørnøya/Jan Mayen slås opp med fylkes-IDene, som ellers
            // i løsningen.
            (idx.EntityTypeId == (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen && svalbardIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.RestrictedArea && restrictedIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.OceanArea && oceanIds.Contains(idx.EntityId)));

        // MATRIKKELENHETENE OG DE HISTORISKE OMRÅDENE SOM EGEN GREN I UNION ALL, IKKE SOM OR
        //
        // Med OR mellom områdene og lokasjonslisten kan ingen av sidene bruke pushdown,
        // og hele indekstabellen skannes med listen som restfilter. Målt 20 s for
        // LocationCount med kommune:tung + matrikkel:tung. Hver side for seg er rask.
        // En rad kan komme fra begge sider, men alle kallerne grupperer på ObservationId
        // eller teller distinkte observasjoner.
        return locationRows == null ? areaRows : areaRows.Concat(locationRows);
    }

    /// <summary>
    /// RECOMPILE for lokasjons- og områdetellingene med historiske områder, og med
    /// matrikkelenheter eller et egendefinert område når filteret har andre filtre enn geografi.
    ///
    /// Historiske områder får det alltid. Lokasjonene kommer fra en delspørring, og
    /// antallet varierer fra noen tusen for en kommune til flere hundre tusen for et
    /// fylke, så en plan kompilert for det ene kan bli gjenbrukt for det andre.
    /// Filteret er sjeldent, og kompileringen er billig mot en feil plan.
    ///
    /// Med slike filtre kan en plan fra et smalt filter gjenbrukes for et bredt. Målt:
    /// planen fra matrikkel:tung + taksongruppe:lett (1 observasjon) gjenbrukt for
    /// taksongruppe:tung (fugler) går over 60 s. Uten dem blir planen den samme
    /// uansett verdier: lokasjonslisten går som OPENJSON, som får samme estimat
    /// uansett innhold, eller som en lagret liste, som statistikken nesten aldri
    /// kjenner ennå, og områdene kjøres uten RECOMPILE også ellers. Kompileringen
    /// koster 150–185 ms per kall, målt under Rosetta, så eiendommer alene skal ikke
    /// betale for den.
    ///
    /// Offentlig og statisk fordi den er verdt å teste for seg, som
    /// <see cref="BrukEllerFormen"/>: en bom her gir enten timeouter eller
    /// kompileringskostnaden på alle eiendommer.
    /// </summary>
    public static bool NeedsRecompileWithLocationBasedAreas(LocationSearchFilterDto filter)
    {
        if (filter.HistoricalAreaIds?.Length > 0) return true;
        if (!filter.HasLocationLists) return false;

        var attributes = filter.WithoutLocationLists();
        attributes.RestrictedAreaIds = null;
        return attributes.HasObservationAttributeFilters;
    }

    /// <summary>
    /// Største utsnitt (150 × 150 km) der lokasjonssøket gjenbruker en bufret plan. En plan
    /// kompilert for et smalt filter i et større utsnitt gjør brede filtre i små utsnitt flere
    /// ganger tregere.
    /// </summary>
    private const double MaxEnvelopeAreaForCachedPlan = 150_000d * 150_000d;

    public static bool NeedsRecompileForEnvelope(EnvelopeDto? envelope) =>
        envelope != null
        && (envelope.MaxX - envelope.MinX) * (envelope.MaxY - envelope.MinY) > MaxEnvelopeAreaForCachedPlan;

    /// <summary>
    /// Samme regel for fasett-tellingene. Masken sjekkes også, for en bool-fasett legger til
    /// et filter som ikke står i <paramref name="filter"/>.
    /// </summary>
    public static bool FacetNeedsRecompile(IObservationFilter filter, FilterMask.Selection mask)
    {
        if (filter.HistoricalAreaIds?.Length > 0) return true;

        // ForAreaFacet fjerner eiendommene, men de er en lokasjonsliste i fasett-spørringene.
        var withoutAreas = FacetFilters.ForAreaFacet(filter);
        withoutAreas.CadastralUnitIds = filter.CadastralUnitIds;
        return NeedsRecompileWithLocationBasedAreas(withoutAreas)
               || (withoutAreas.HasLocationLists && mask != FilterMask.Select(new LocationSearchFilterDto()));
    }

    private static HiddenObservationFilter HiddenObservationsIn(FilterMask.Selection mask)
    {
        if ((mask.Care & FilterMask.HiddenByAnnotation) == 0) return HiddenObservationFilter.Include;

        return (mask.Want & FilterMask.HiddenByAnnotation) != 0
            ? HiddenObservationFilter.Only
            : HiddenObservationFilter.Exclude;
    }

    /// <summary>
    /// Bare radene i det egendefinerte området. AND-es med resten av filteret, også
    /// områdene. Null betyr at filteret ikke har noe egendefinert område.
    /// </summary>
    private IQueryable<ObservationEntityIndex> WhereInCustomArea(
        IQueryable<ObservationEntityIndex> query, int[]? customAreaLocationIds) =>
        customAreaLocationIds == null ? query : LocationListStore.WhereAtLocations(_context, query, customAreaLocationIds);

    /// <summary>
    /// Områdefilteret oversatt til EntityId-er, luket mot kartutsnittet.
    ///
    /// De to flaggene skiller to tilstander som begge gir tomme ID-lister, men
    /// betyr motsatte ting:
    ///   IsUnset   - brukeren har ikke valgt noe område. Ingen områdebegrensning.
    ///   IsEmptied - brukeren HAR valgt områder, men ingen av dem når utsnittet.
    ///               Svaret er tomt, og spørringen trenger ikke kjøres.
    /// </summary>
    /// <summary>
    /// FYLKE OG SVALBARD HOLDES FRA HVERANDRE
    /// County er fylkes-ID-ene som faktisk finnes som fylker; Svalbard er de
    /// samme ID-ene filtrert til dem som finnes som Svalbard-områder — nesten
    /// alltid tom. Fylkesvalg slås opp mot begge typene fordi et valg på
    /// Svalbard ellers ville falt ut, men Svalbard har bare seks områder
    /// (2101–2105, 2201) og ingen av dem deler ID med et fylke.
    ///
    /// Grunnen til at de er skilt er at en tom gren ikke er gratis: den gjør
    /// predikatet til en ELLER over to områdetyper, og da kan ikke
    /// IX_OEI_AreaListView levere radene ferdig datosortert — optimizeren må
    /// slå sammen to strømmer og materialiserer i stedet. Målt på største
    /// fylke, 7 976 997 indeksrader: 2 ms med én gren, 719 ms med to.
    /// </summary>
    private readonly record struct AreaFilterIds(
        int[] Municipality, int[] County, int[] Svalbard, int[] Restricted, int[] Ocean,
        bool IsUnset, bool IsEmptied);

    private static readonly AreaFilterIds NoAreaFilter = new([], [], [], [], [], IsUnset: true, IsEmptied: false);

    /// <summary>
    /// Indeksradene for de valgte områdene, eller null når ingen er valgt.
    /// </summary>
    private IQueryable<ObservationEntityIndex>? SelectedAreaIndexRows(AreaFilterIds ids)
    {
        if (ids.IsUnset) return null;

        var municipalityIds = ids.Municipality;
        var countyIds = ids.County;
        var svalbardIds = ids.Svalbard;
        var restrictedIds = ids.Restricted;
        var oceanIds = ids.Ocean;

        return _context.Set<ObservationEntityIndex>().Where(idx =>
            (idx.EntityTypeId == (int)ObservationIndexEntityType.Municipality && municipalityIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.County && countyIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen && svalbardIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.RestrictedArea && restrictedIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.OceanArea && oceanIds.Contains(idx.EntityId)));
    }

    /// <summary>
    /// Matrikkelenhetene og de historiske områdene i filteret, eller null når filteret ikke
    /// har noen. Slås opp før spørringen bygges, fordi matrikkelgeometrien kommer fra Kartverket.
    /// </summary>
    private Task<LocationSelection?> ResolveLocationsAsync(IObservationFilter filter, CancellationToken cancellationToken) =>
        LocationSelection.ResolveAsync(filter, _cadastralUnits, _customAreas, cancellationToken);

    /// <inheritdoc />
    public async Task<ResolvedFacetFilter> ResolveFacetFilterAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default)
    {
        IObservationFilter split = filter switch
        {
            ObservationSearchFilterDto observationFilter => await SplitCustomAreaAsync(observationFilter, cancellationToken),
            LocationSearchFilterDto locationFilter => await SplitCustomAreaAsync(locationFilter, cancellationToken),
            _ => filter,
        };

        var locations = await ResolveLocationsAsync(split, cancellationToken);
        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(split, cancellationToken);

        return new ResolvedFacetFilter(
            split, locations?.CadastralLocationIds, locations?.HistoricalAreaIds, customAreaLocationIds);
    }

    private Task<LocationSearchFilterDto> SplitCustomAreaAsync(LocationSearchFilterDto filter, CancellationToken cancellationToken) =>
        CustomAreaFilters.SplitAsync(filter, _customAreas, cancellationToken);

    private Task<ObservationSearchFilterDto> SplitCustomAreaAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken) =>
        CustomAreaFilters.SplitAsync(filter, _customAreas, cancellationToken);

    private Task<int[]?> ResolveCustomAreaLocationIdsAsync(IObservationFilter filter, CancellationToken cancellationToken) =>
        CustomAreaFilters.ResolveLocationIdsAsync(filter, _customAreas, cancellationToken);

    private static bool IsCustomAreaEdge(IObservationFilter filter) => CustomAreaFilters.IsEdge(filter);

    // 308: indeksen finnes ikke. 315: den er deaktivert, f.eks. under vedlikehold. Da ville et
    // tvunget indekshint gitt 500 i stedet for en tregere telling.
    private static readonly int[] MissingIndexErrors = [308, 315];

    /// <summary>
    /// Kjører tellingen med <see cref="QueryHintInterceptor.CountColumnstoreTag"/>, og uten hintet hvis
    /// IX_OEI_Columnstore mangler.
    /// </summary>
    private static async Task<T> WithColumnstoreHintAsync<T>(
        IQueryable<ObservationEntityIndex> query, bool useHint, Func<IQueryable<ObservationEntityIndex>, Task<T>> run)
    {
        if (!useHint) return await run(query);
        try
        {
            return await run(query.TagWith(QueryHintInterceptor.CountColumnstoreTag));
        }
        catch (SqlException e) when (MissingIndexErrors.Contains(e.Number))
        {
            return await run(query);
        }
    }

    // Listene til egendefinerte områder er bufret, så samme liste kommer igjen ved hver
    // panorering. Settet lages én gang per liste i stedet for ett på opptil 600 000 lokasjoner
    // per kall.
    private static readonly ConditionalWeakTable<int[], HashSet<int>> LocationSets = new();

    private static IReadOnlySet<int>? LocationSetOf(int[]? locationIds) =>
        locationIds == null ? null : LocationSets.GetValue(locationIds, ids => [.. ids]);

    /// <summary>
    /// Slår opp områdefilteret og fjerner områder som ikke kan nå kartutsnittet.
    ///
    /// Områdefilteret er en ELLER på tvers av valgte områder. Hvert resultat må
    /// dessuten ligge i kartutsnittet, så en gren der ingen observasjonslokasjon
    /// når utsnittet kan ikke bidra — den er bare arbeid for databasen.
    ///
    /// Manglende overlapp er et bevis; overlapp er bare en mulighet. Feilen går
    /// altså i trygg retning: vi fjerner bare områder som umulig kan telle med.
    ///
    /// Målt mot Full-baselinjen 24.09.2026 ville 972 av 2 864 lokasjonsmålinger
    /// kortsluttet helt, og 61,8 av 177,8 minutter forsvunnet. Alle fire
    /// Locations-timeoutene var kommune:tung mot et utsnitt Farsund ikke når.
    /// Merk at suitens områdefixturer er spredt over hele landet med vilje, så
    /// den andelen er suitens, ikke produksjonens.
    ///
    /// Uten utsnitt gjøres ingen luking — da finnes det ikke noe å luke mot.
    /// </summary>
    private AreaFilterIds ResolveAreaFilterIds(IObservationFilter filter, EnvelopeDto? envelope)
    {
        var harValg = filter.MunicipalityIds?.Length > 0
                      || filter.CountyIds?.Length > 0
                      || filter.RestrictedAreaIds?.Length > 0
                      || filter.OceanAreaIds?.Length > 0;

        if (!harValg)
        {
            return NoAreaFilter;
        }

        var municipalityIds = _areaHierarchy.FidsToEntityIds(filter.MunicipalityIds);
        var countyIds = _areaHierarchy.FidsToEntityIds(filter.CountyIds);
        var restrictedIds = _areaHierarchy.RestrictedAreaFidsToEntityIds(filter.RestrictedAreaIds);
        var oceanIds = _areaHierarchy.FidsToEntityIds(filter.OceanAreaIds);

        if (envelope is { IsValid: true })
        {
            var boks = new AreaBounds(
                (int)envelope.MinX, (int)envelope.MinY, (int)envelope.MaxX, (int)envelope.MaxY);

            municipalityIds = _areaHierarchy.PruneToEnvelope(municipalityIds, boks,
                (int)ObservationIndexEntityType.Municipality);

            // Fylkes-ID-ene slås opp mot BÅDE fylke og Svalbard, som ellers i
            // løsningen. Et fylkesvalg på Svalbard har ingen rad av type 2, så
            // luking på fylkesboksen alene ville fjernet det.
            countyIds = _areaHierarchy.PruneToEnvelope(countyIds, boks,
                (int)ObservationIndexEntityType.County,
                (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen);

            restrictedIds = _areaHierarchy.PruneToEnvelope(restrictedIds, boks,
                (int)ObservationIndexEntityType.RestrictedArea);

            oceanIds = _areaHierarchy.PruneToEnvelope(oceanIds, boks,
                (int)ObservationIndexEntityType.OceanArea);
        }

        // Fylkes-ID-ene deles i de som finnes som fylke og de som finnes som
        // Svalbard-område. Nesten alltid er den siste tom, og da forsvinner
        // ELLER-grenen helt — EF utelater en gren med tomt ID-sett.
        //
        // Begge filtreres: velger brukeren et Svalbard-område, resolver Fid-en
        // til en ID som finnes som type 6 men IKKE som fylke, og da er det
        // fylkesgrenen som er den tomme.
        var svalbardIds = _areaHierarchy.FilterToExistingAreas(
            countyIds, (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen);
        var fylkeIds = _areaHierarchy.FilterToExistingAreas(
            countyIds, (int)ObservationIndexEntityType.County);

        var tomt = municipalityIds.Length == 0 && fylkeIds.Length == 0 && svalbardIds.Length == 0
                   && restrictedIds.Length == 0 && oceanIds.Length == 0;

        return new AreaFilterIds(municipalityIds, fylkeIds, svalbardIds, restrictedIds, oceanIds,
            IsUnset: false, IsEmptied: tomt);
    }

    /// <summary>
    /// Kartutsnittet mot indekstabellen.
    ///
    /// LocationId-ene hentes fra Location først, som har IX_EastNorth over et lite
    /// sett, og predikatet treffer deretter den denormaliserte LocationId-kolonnen
    /// uten join tilbake til Observation.
    ///
    /// Skrevet motsatt vei — utsnittet som etterfilter på en join fra Observation —
    /// må hele tabellen skannes uansett hvor lite utsnittet er: målt til ~3 s både
    /// for 122x61 km og for 4x2 km, altså flat kostnad uten sammenheng med
    /// utsnittets størrelse.
    /// </summary>
    private IQueryable<ObservationEntityIndex> ApplyEnvelopeFilterToEntityIndex(
        IQueryable<ObservationEntityIndex> query, EnvelopeDto? envelope, int? geometriSrid)
    {
        if (envelope == null) return query;

        var locationIds = LocationIdsInEnvelope(envelope, geometriSrid);

        return query.Where(idx => idx.LocationId.HasValue && locationIds.Contains(idx.LocationId.Value));
    }

    /// <summary>
    /// Lokasjonene i kartutsnittet: punktene på East/North, flatene på utstrekning.
    /// </summary>
    private IQueryable<int> LocationIdsInEnvelope(EnvelopeDto envelope, int? geometriSrid)
    {
        var minX = (int)envelope.MinX;
        var maxX = (int)envelope.MaxX;
        var minY = (int)envelope.MinY;
        var maxY = (int)envelope.MaxY;

        var punktTreff = _context.Set<Location>()
            .Where(l => l.East >= minX && l.East <= maxX &&
                        l.North >= minY && l.North <= maxY);

        if (geometriSrid is not { } srid)
        {
            // Ingen lokasjon har geometri — da finnes det ingen flater å ta hensyn til.
            return punktTreff.Select(l => l.Id);
        }

        var utsnitt = NetTopologySuite.NtsGeometryServices.Instance
            .CreateGeometryFactory(srid)
            .ToGeometry(new NetTopologySuite.Geometries.Envelope(minX, maxX, minY, maxY));

        // FLATENE MÅ TESTES PÅ UTSTREKNING, IKKE PÅ SENTROIDE. East/North er punktet, og
        // for en flate er det tyngdepunktet: en kommune, en innsjø eller et transekt som
        // strekker seg inn i utsnittet, men har tyngdepunkt utenfor, falt før helt ut av
        // søket. Det er 75 999 av 5 100 794 lokaliteter (1,5 %), men de bærer 3,9
        // millioner observasjoner.
        //
        // Begge grenene søker i IX_Location_GeometryTypeEastNorth. OR-en holder
        // optimalisereren unna det spatiale indekset: det inneholder også alle punktene,
        // så et stort utsnitt henter millioner av kandidater derfra.
        var punkter = punktTreff
            .Where(l => l.GeometryTypeId == LocationGeometryType.Point)
            .Select(l => l.Id);

        var ikkePunkter = _context.Set<Location>()
            .Where(l => l.GeometryTypeId != LocationGeometryType.Point
                        && ((l.Geometry == null
                             && l.East >= minX && l.East <= maxX
                             && l.North >= minY && l.North <= maxY)
                            || (l.Geometry != null && l.Geometry.Intersects(utsnitt))))
            .Select(l => l.Id);

        return punkter.Concat(ikkePunkter);
    }

    /// <summary>
    /// De av lokasjonene som ligger i kartutsnittet. Bare for korte lister: de lange lagres
    /// i LocationListStore og må sendes uendret for å bli funnet der.
    /// </summary>
    private async Task<int[]> NarrowToEnvelopeAsync(
        int[] locationIds, EnvelopeDto envelope, int? geometriSrid, CancellationToken cancellationToken) =>
        await LocationIdsInEnvelope(envelope, geometriSrid)
            .Where(id => EF.Parameter(locationIds).Contains(id))
            .ToArrayAsync(cancellationToken);

    /// <summary>
    /// SRID-en <c>Location.Geometry</c> er lagret med, slått opp én gang.
    /// </summary>
    private async Task<int?> HentGeometriSridAsync(CancellationToken cancellationToken)
    {
        if (_geometriSridLest) return _geometriSrid;

        if (_memoryCache is not null)
        {
            _geometriSrid = await LocationIntersection.GetLocationSridAsync(
                _context, _memoryCache, cancellationToken);
        }
        else
        {
            // Uten buffer slås den opp per repository. Den er scoped per forespørsel, og
            // spørringen stopper på første rad med geometri — 98,5 % av radene har en.
            _geometriSrid = await _context.Set<Location>()
                .Where(l => l.Geometry != null)
                .Select(l => (int?)l.Geometry!.SRID)
                .FirstOrDefaultAsync(cancellationToken);
        }

        _geometriSridLest = true;

        return _geometriSrid;
    }

    private IQueryable<ObservationEntityIndex> ApplyListViewFiltersToEntityIndex(
        IQueryable<ObservationEntityIndex> query, IObservationFilter filter, int[]? customAreaLocationIds,
        bool forceAlienSpeciesIndex = false)
    {
        query = WhereInCustomArea(query, customAreaLocationIds);

        if (filter.TaxonGroupIds?.Any() == true)
        {
            var taxonGroupIds = filter.TaxonGroupIds.ToList();
            query = query.Where(idx => taxonGroupIds.Contains(idx.TaxonGroupId));
        }

        if (filter.TaxonIds?.Any() == true && !filter.IncludeDescendantTaxa)
        {
            // Uten underliggende taksa: indekstabellen har ingen kolonne for
            // observasjonens eget takson, så det slås opp i Observation. Samme
            // form som i ApplyAttributeFiltersToEntityIndex — rangnivå-kolonnene
            // er alltid etterkommer-inklusive og kan ikke uttrykke dette.
            var taxonIds = filter.TaxonIds;
            query = query.Where(idx => _context.Set<Observation>()
                .Any(o => o.Id == idx.ObservationId && taxonIds.Contains(o.TaxonId)));
        }
        else if (filter.TaxonIds?.Any() == true)
        {
            query = ApplyTaxonFilterToEntityIndex(query, filter.TaxonIds);
        }

        if (filter.CategoryIds?.Any() == true)
        {
            query = ApplyCategoryFilter(query, filter.CategoryIds, forceAlienSpeciesIndex);
        }

        if (filter.OrganizationIds?.Any() == true)
        {
            var orgIds = filter.OrganizationIds;
            query = query.Where(idx => idx.InstitutionOrgId.HasValue && orgIds.Contains(idx.InstitutionOrgId.Value));
        }

        if (filter.BehaviorIds?.Any() == true)
        {
            // Samme tinyint-vakt som de andre stiene: C# caster unchecked, så
            // (byte)257 ville blitt 1.
            var behaviorIds = filter.BehaviorIds
                .Where(id => id is >= byte.MinValue and <= byte.MaxValue)
                .Select(id => (byte)id)
                .ToList();

            query = behaviorIds.Count == 0
                ? query.Where(idx => false)
                : query.Where(idx => idx.BehaviorId.HasValue && behaviorIds.Contains(idx.BehaviorId.Value));
        }

        if (filter.BasisOfRecordIds?.Any() == true)
        {
            var basisOfRecordIds = filter.BasisOfRecordIds.ToList();
            query = query.Where(idx => basisOfRecordIds.Contains(idx.BasisOfRecordId));
        }

        if (filter.RegistrationStatusId.HasValue)
        {
            var registrationStatusId = (byte)filter.RegistrationStatusId.Value;
            query = query.Where(idx => idx.RegistrationStatusId == registrationStatusId);
        }

        if (filter.WithImages.HasValue)
        {
            var withImages = filter.WithImages.Value;
            query = query.Where(idx => idx.HasMediaFiles == withImages);
        }

        if (filter.CoordinatePrecision?.From.HasValue == true)
        {
            var from = filter.CoordinatePrecision.From.Value;
            query = query.Where(idx => idx.CoordinatePrecisionInMeters >= from);
        }

        if (filter.CoordinatePrecision?.To.HasValue == true)
        {
            var to = filter.CoordinatePrecision.To.Value;
            query = query.Where(idx => idx.CoordinatePrecisionInMeters <= to);
        }

        if (filter.Period?.From.HasValue == true)
        {
            var fromDate = PeriodBounds.InclusiveLower(filter.Period.From.Value);
            query = query.Where(idx => idx.DateTimeCollected >= fromDate);
        }

        if (filter.Period?.To.HasValue == true)
        {
            // Eksklusiv øvre grense, se PeriodBounds: datetime2 har brøkdeler av
            // et sekund, og <= 23:59:59 utelot dem.
            var beforeDate = PeriodBounds.ExclusiveUpper(filter.Period.To.Value);
            query = query.Where(idx => idx.DateTimeCollected < beforeDate);
        }

        if (filter.Period?.Months?.Any() == true)
        {
            // MonthCollected, ikke DATEPART(month, DateTimeCollected).
            //
            // Funksjonen på kolonnen er ikke sargbar: columnstore måtte levere
            // alle 133 mill. rader ut av scanningen og beregne den per rad før
            // filteret slo til. Målt på Oslo-utsnittet 4271 ms mot 1550 for et
            // sargbart intervall, enda månedsfilteret slipper gjennom færre
            // rader. Kolonnen gir samme svar - verifisert 22 688 357 treff for
            // sommermånedene med begge formene.
            //
            // Samme tinyint-vakt som de andre stiene: C# caster unchecked, så
            // (byte)268 ville blitt 12.
            var months = filter.Period.Months
                .Where(m => m is >= 1 and <= 12)
                .Select(m => (byte)m)
                .Distinct()
                .ToList();

            query = months.Count == 0
                ? query.Where(idx => false)
                : query.Where(idx => idx.MonthCollected.HasValue && months.Contains(idx.MonthCollected.Value));
        }

        query = ObservationQueryBuilder.ApplyDatasetFilter(query, filter);

        // Prosjekt er ikke denormalisert — datasett er ikke 1:1, så koblingen må
        // være en egen tabell. Semi-join, som i områdetellingene.
        if (filter.ProjectOrgIds?.Any() == true)
        {
            var projectOrgIds = filter.ProjectOrgIds;
            query = query.Where(idx => _context.Set<ObservationProject>()
                .Any(d => d.ObservationId == idx.ObservationId && projectOrgIds.Contains(d.ProjectOrgId)));
        }

        if (filter.ObservationIds?.Any() == true)
        {
            var observationIds = filter.ObservationIds;
            query = query.Where(idx => observationIds.Contains(idx.ObservationId));
        }

        // Annotering og sensitivitet — denormaliserte kolonner, som på Observation.
        // Uten disse to ville filtrene blitt stille droppet på områdestien, og
        // lista vist alle observasjoner som om ingen tagg var valgt.
        if (filter.ChangedByAnnotation.HasValue)
        {
            var changedByAnnotation = filter.ChangedByAnnotation.Value;
            query = query.Where(idx => idx.ChangedByAnnotation == changedByAnnotation);
        }

        query = ObservationQueryBuilder.ApplyHiddenFilter(query, filter.HiddenObservations);

        if (filter.Sensitive.HasValue)
        {
            var sensitive = filter.Sensitive.Value;
            query = query.Where(idx => idx.Sensitive == sensitive);
        }

        if (filter.UncertainIdentification.HasValue)
        {
            var uncertainIdentification = filter.UncertainIdentification.Value;
            query = query.Where(idx => idx.UncertainIdentification == uncertainIdentification);
        }

        if (filter.Introduced.HasValue)
        {
            var introduced = filter.Introduced.Value;
            query = query.Where(idx => idx.Introduced == introduced);
        }

        return query;
    }

    /// <summary>
    /// Om områdegrenene må slå opp i klyngeindeksen for å sjekke filteret. IX_OEI_AreaListView
    /// dekker område, dato, observasjon, artsgruppe, kategori og skjulte funn, og
    /// IX_OEI_MediaListView i tillegg «med bilder». Se QueryHintInterceptor.NoRowGoalTag. Et nytt filter i
    /// ApplyListViewFiltersToEntityIndex hører hjemme her også.
    /// </summary>
    private static bool NeedsLookupsOutsideAreaListIndexes(IObservationFilter filter) =>
        filter.TaxonIds?.Any() == true
        || filter.OrganizationIds?.Any() == true
        || filter.BehaviorIds?.Any() == true
        || filter.BasisOfRecordIds?.Any() == true
        || filter.RegistrationStatusId.HasValue
        || filter.WithImages == false
        || filter.CoordinatePrecision?.From.HasValue == true
        || filter.CoordinatePrecision?.To.HasValue == true
        || filter.Period?.Months?.Any() == true
        || filter.DatasetOrgIds?.Any() == true
        || filter.ProjectOrgIds?.Any() == true
        || filter.ChangedByAnnotation.HasValue
        || filter.Sensitive.HasValue
        || filter.UncertainIdentification.HasValue
        || filter.Introduced.HasValue;

    private async Task<List<ObservationDto>> ProjectInOrderAsync(List<int> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var observations = await ProjectObservationsAsync(ListQuery().Where(o => ids.Contains(o.Id)), cancellationToken);
        var byId = observations.ToDictionary(o => o.Id);

        // Et bufret ID-sett kan ha funn som er fjernet siden.
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    /// <summary>
    /// Projiserer et allerede filtrert og begrenset observasjonssett til DTO-er.
    ///
    /// Delt mellom de to stiene i FindObservationsAsync — uten deling ville
    /// områdestien og den vanlige stien kunne drifte fra hverandre i hvilke felt
    /// de fyller.
    /// </summary>
    private async Task<List<ObservationDto>> ProjectObservationsAsync(
        IQueryable<Observation> query, CancellationToken cancellationToken)
    {
        // Merk: Subspørringene for Institution, MunicipalityId og fremmedartskategorien ser ut som
        // korrelerte N+1-spørringer, men EF Core kompilerer hele LINQ-uttrykket til én enkelt
        // SQL-setning med skalare subselects. ObservationEntityIndex har PK på (ObservationId,
        // EntityTypeId, EntityId), så hver subselect er et indeksoppslag på maks 1 rad. Resultatet
        // er allerede begrenset via Take(), så dette er effektivt nok. Batch-lasting med ekstra
        // round-trip ville vært tregere.
        var alienSpeciesCategoryIds = _alienSpeciesCategories.Categories.Keys.ToArray();
        return await (from row in ObservationQueryBuilder.WithAlienSpeciesCategory(_context, query)
            let o = row.Observation
            select new ObservationDto
        {
            Id = o.Id,
            PreferredPopularName = o.Taxon.PreferredPopularName,
            ScientificName = o.Taxon.ValidScientificName,
            Author = o.Taxon.ValidScientificNameAuthorship,
            // Slår opp navnet direkte fra den denormaliserte kolonnen. Tidligere gikk
            // dette via institusjonsradene i ObservationEntityIndex — de fjernes i
            // oppryddingssteget, så oppslaget måtte flyttes uansett. Dette er også
            // billigere: ett PK-oppslag mot Organization (25 943 rader) i stedet for
            // et indeksoppslag pluss join.
            Institution = _context.Set<Organization>()
                .Where(org => org.Id == o.InstitutionOrgId)
                .Select(org => org.Name)
                .FirstOrDefault(),
            Locality = o.Location != null ? o.Location.Locality : null,
            MunicipalityId = _context.Set<ObservationEntityIndex>()
                .Where(idx => idx.ObservationId == o.Id && idx.EntityTypeId == (int)ObservationIndexEntityType.Municipality)
                .Select(idx => idx.EntityId.ToString())
                .FirstOrDefault(),
            TaxonGroupId = o.TaxonGroupId,
            CategoryId = o.CategoryId.HasValue && alienSpeciesCategoryIds.Contains(o.CategoryId.Value) ? null : o.CategoryId,
            AlienSpeciesCategoryId = row.CategoryId > 0 ? row.CategoryId : null,
            DateTimeCollected = o.DateTimeCollected,
            CoordinatePrecisionInMeters = o.CoordinatePrecisionInMeters,
            Point = new ObservationPointDto(o.Latitude, o.Longitude, o.East, o.North)
        }).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Høyeste antall valgte områder der galleriet henter funn med én spørring per område.
    ///
    /// Fylker og kommuner går fortere med den generelle spørringen, verne- og havområder
    /// mye tregere. Med to som tak ble det verste tilfellet lavest.
    /// </summary>
    private const int MaxGalleryAreaBranches = 2;

    /// <summary>
    /// Høyeste antall funn-ID-er galleriet holder i minnet. Dypere sider sorteres og
    /// pagineres i databasen.
    /// </summary>
    private const int MaxGalleryObservationIds = 10_000;

    public async Task<List<ObservationImageDto>> GetObservationImagesAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default)
    {
        filter = await SplitCustomAreaAsync(filter, cancellationToken);
        var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);

        var take = filter.ResultsPerPage!.Value * _paginationOptions.LookaheadMultiplier;
        var skip = (filter.PageNumber!.Value - 1) * filter.ResultsPerPage!.Value;

        // FUNNENE FØRST, SÅ BILDENE
        //
        // Som i listevisningen hentes de nyeste funnene med mediefiler først, og bildene
        // deretter bare for dem. Da kan sorteringen stoppe så snart siden er fylt.
        //
        // Hvert funn med bilder har minst ett, så de skip + take nyeste funnene rommer
        // siden. HasMediaFiles teller også lyd og slettede filer, så blir siden kort mens
        // det kan finnes flere funn, hentes dobbelt så mange. Hjelper ikke det, eller er
        // siden for dyp til å holde ID-ene i minnet, sorterer og paginerer databasen
        // bildene selv: alltid riktig, men tregere.
        var medMediefiler = filter.WithMediaFilesOnly();
        var perOmraade = SelectedAreaCount(filter) is > 0 and <= MaxGalleryAreaBranches || IsCustomAreaEdge(filter);
        var egendefinert = SelectedAreaCount(filter) == 0 && customAreaLocationIds != null && locationSelection == null;
        var trengs = skip + take;
        var maksFunn = Math.Min(4 * trengs, MaxGalleryObservationIds);

        for (var funnTrengs = trengs; funnTrengs <= maksFunn; funnTrengs *= 2)
        {
            var ids = perOmraade
                ? await GetAreaFilteredObservationIdsAsync(medMediefiler, locationSelection, customAreaLocationIds, DateOrder.NewestFirst, 0, funnTrengs, cancellationToken)
                : (egendefinert ? await GetCustomAreaObservationIdsAsync(medMediefiler, customAreaLocationIds!, DateOrder.NewestFirst, 0, funnTrengs, cancellationToken) : null)
                  ?? await ApplyCommonFilters(
                        _context.Set<Observation>().AsNoTracking().TagWith(QueryHintInterceptor.RecompileTag),
                        medMediefiler,
                        locationSelection,
                        customAreaLocationIds)
                    .OrderByDescending(o => o.DateTimeCollected)
                    .ThenByDescending(o => o.Id)
                    .Take(funnTrengs)
                    .Select(o => o.Id)
                    .ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                return [];
            }

            var side = await ImagesPageAsync(
                _context.Set<Observation>().AsNoTracking().Where(o => ids.Contains(o.Id)), skip, take, cancellationToken);
            if (side.Count == take || ids.Count < funnTrengs)
            {
                return side;
            }
        }

        var funn = ApplyCommonFilters(
            _context.Set<Observation>().AsNoTracking().TagWith(QueryHintInterceptor.RecompileTag),
            medMediefiler,
            locationSelection,
            customAreaLocationIds);
        return await ImagesPageAsync(funn, skip, take, cancellationToken);
    }

    private static int SelectedAreaCount(IObservationFilter filter) =>
        (filter.MunicipalityIds?.Length ?? 0) +
        (filter.CountyIds?.Length ?? 0) +
        (filter.RestrictedAreaIds?.Length ?? 0) +
        (filter.OceanAreaIds?.Length ?? 0);

    private async Task<List<ObservationImageDto>> ImagesPageAsync(
        IQueryable<Observation> observations, int skip, int take, CancellationToken cancellationToken)
    {
        // Slettede funn utelates fordi detaljvisningen ikke kan åpne dem.
        var query = from o in observations
                    join m in _context.Set<MediaFile>().AsNoTracking().Where(MediaFileQueries.IsViewableImage)
                        on (int?)o.Id equals m.ObservationId
                    where !o.IsDeleted
                    orderby o.DateTimeCollected descending, o.Id descending, m.Id
                    select new ObservationImageDto
                    {
                        ObservationId = o.Id,
                        PopularName = o.Taxon.PreferredPopularName,
                        ScientificName = o.Taxon.ValidScientificName != null
                            ? o.Taxon.ValidScientificName.Replace("<i>", "").Replace("</i>", "") : null,
                        Author = o.Taxon.ValidScientificNameAuthorship,
                        Point = new ObservationPointDto(o.Latitude, o.Longitude, o.East, o.North),
                        CoordinatePrecision = o.CoordinatePrecisionInMeters,
                        Image = new ObservationMediaDto
                        {
                            Id = m.Id, Origin = m.Origin, MimeType = m.MediaFileType.MimeType!,
                            HasStoredImage = m.Image != null && m.Image.Length > 0,
                            Description = m.Description, RightsHolder = m.RightsHolder, License = m.License,
                        },
                    };

        if (skip > 0)
        {
            query = query.Skip(skip);
        }

        return await query.Take(take).ToListAsync(cancellationToken);
    }

    public async Task<List<ObservationSummaryRowDto>> GetObservationSummaryAsync(ObservationSummaryRequestDto request, CancellationToken cancellationToken = default)
    {
        var observations = await FilteredObservationsAtLocationsAsync(request.LocationIds, request.Filter, cancellationToken);
        var legacyAlienIds = _alienSpeciesCategories.Categories.Keys.ToArray();
        var categorizedObservations =
            from row in ObservationQueryBuilder.WithAlienSpeciesCategory(_context, observations)
            let o = row.Observation
            select new
            {
                o.Id, LocationId = o.LocationId!.Value, o.TaxonId, o.TaxonGroupId, o.RegistrationStatusId,
                CategoryId = o.CategoryId.HasValue && legacyAlienIds.Contains(o.CategoryId.Value) ? null : o.CategoryId,
                AlienSpeciesCategoryId = row.CategoryId > 0 ? row.CategoryId : null
            };
        var groups = categorizedObservations
            .GroupBy(o => new { o.LocationId, o.TaxonId, o.TaxonGroupId, o.CategoryId, o.AlienSpeciesCategoryId, o.RegistrationStatusId })
            .Select(g => new
            {
                g.Key.LocationId,
                g.Key.TaxonId,
                g.Key.TaxonGroupId,
                g.Key.CategoryId,
                g.Key.AlienSpeciesCategoryId,
                g.Key.RegistrationStatusId,
                Count = g.Count(),
                MinId = g.Min(o => o.Id),
            });
        var rows = await (
            from g in groups
            join location in _context.Set<Location>() on g.LocationId equals location.Id
            join taxon in _context.Set<Taxon>() on g.TaxonId equals taxon.Id
            join taxonGroup in _context.Set<TaxonGroup>() on g.TaxonGroupId equals taxonGroup.Id into taxonGroups
            from taxonGroup in taxonGroups.DefaultIfEmpty()
            join category in _context.Set<Core.Domain.Entities.Category>() on g.CategoryId equals (int?)category.Id into categories
            from category in categories.DefaultIfEmpty()
            select new ObservationSummaryRowDto
            {
                LocationId = g.LocationId,
                Locality = location.Locality,
                CoordinatePrecision = location.CoordinatePrecision,
                TaxonId = g.TaxonId,
                PreferredPopularName = taxon.PreferredPopularName,
                ScientificName = taxon.ValidScientificName,
                TaxonGroupId = g.TaxonGroupId,
                TaxonGroupName = taxonGroup != null ? taxonGroup.Name : null,
                CategoryId = g.CategoryId,
                AlienSpeciesCategoryId = g.AlienSpeciesCategoryId,
                CategoryCode = category != null ? category.Code : null,
                CategoryTypeId = category != null ? (int?)category.CategoryTypeId : null,
                RegistrationStatusId = g.RegistrationStatusId,
                Count = g.Count,
                ObservationId = g.Count == 1 ? (int?)g.MinId : null,
            }).ToListAsync(cancellationToken);

        var namesByLocation = await AreaNamesByLocationAsync(rows.Select(r => r.LocationId).Distinct().ToArray(), cancellationToken);
        foreach (var row in rows)
        {
            if (row.AlienSpeciesCategoryId is int categoryId &&
                _alienSpeciesCategories.Categories.TryGetValue(categoryId, out var category))
            {
                row.AlienSpeciesCategoryCode = category.Code;
            }
            row.ScientificName = row.ScientificName?.Replace("<i>", "").Replace("</i>", "");
            if (!namesByLocation.TryGetValue(row.LocationId, out var names)) continue;
            row.MunicipalityName = names.Municipality;
            row.CountyName = names.County;
        }
        return rows;
    }

    public async Task<List<ObservationSummaryItemDto>> GetObservationSummaryPageAsync(ObservationSummaryPageRequestDto request, CancellationToken cancellationToken = default)
    {
        var registrationStatusId = (byte)request.RegistrationStatusId;
        var query = (await FilteredObservationsAtLocationsAsync(request.LocationIds, request.Filter, cancellationToken))
            .Where(o => o.TaxonId == request.TaxonId && o.RegistrationStatusId == registrationStatusId);
        if (request.TaxonGroupId is { } taxonGroupId)
        {
            query = query.Where(o => o.TaxonGroupId == taxonGroupId);
        }
        if (request.CategoryIds != null)
        {
            var legacyAlienIds = _alienSpeciesCategories.Categories.Keys.ToArray();
            var categoryIds = request.CategoryIds.OfType<int>().ToArray();
            var redListIds = categoryIds.Except(legacyAlienIds).ToArray();
            var alienIds = categoryIds.Intersect(legacyAlienIds).ToArray();
            var includeWithoutRedList = request.CategoryIds.Contains(null);
            if (alienIds.Length == 0)
            {
                query = query.Where(o =>
                    (o.CategoryId.HasValue && redListIds.Contains(o.CategoryId.Value)) ||
                    (includeWithoutRedList && (!o.CategoryId.HasValue || legacyAlienIds.Contains(o.CategoryId.Value))));
            }
            else
            {
                query = ObservationQueryBuilder.WithAlienSpeciesCategory(_context, query)
                    .Where(row =>
                        (row.Observation.CategoryId.HasValue && redListIds.Contains(row.Observation.CategoryId.Value)) ||
                        (includeWithoutRedList && (!row.Observation.CategoryId.HasValue ||
                            legacyAlienIds.Contains(row.Observation.CategoryId.Value))) ||
                        (row.CategoryId > 0 && alienIds.Contains(row.CategoryId.Value)))
                    .Select(row => row.Observation);
            }
        }
        if (request.AlienSpeciesCategoryIds != null)
        {
            var categoryIds = request.AlienSpeciesCategoryIds.OfType<int>().ToArray();
            var includeUnassessed = request.AlienSpeciesCategoryIds.Contains(null);
            query = ObservationQueryBuilder.WithAlienSpeciesCategory(_context, query)
                .Where(row => row.CategoryId > 0 ? categoryIds.Contains(row.CategoryId.Value) : includeUnassessed)
                .Select(row => row.Observation);
        }

        return await query
            .OrderByDescending(o => o.DateTimeCollected)
            .ThenByDescending(o => o.Id)
            .Skip(request.Skip)
            .Take(request.Take)
            .Select(o => new ObservationSummaryItemDto
            {
                Id = o.Id,
                DateTimeCollected = o.DateTimeCollected,
                Collector = o.ObservationDetail != null ? o.ObservationDetail.Collector : null,
                LocationId = o.LocationId!.Value,
            })
            .ToListAsync(cancellationToken);
    }

    private async Task<IQueryable<Observation>> FilteredObservationsAtLocationsAsync(
        IEnumerable<int> locationIds, ObservationSearchFilterDto? requestFilter, CancellationToken cancellationToken)
    {
        var filter = await SplitCustomAreaAsync(requestFilter ?? new ObservationSearchFilterDto(), cancellationToken);
        var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);
        var ids = locationIds.ToArray();
        return ApplyCommonFilters(_context.Set<Observation>().AsNoTracking(), filter, locationSelection, customAreaLocationIds)
            .Where(o => o.LocationId.HasValue && ids.Contains(o.LocationId.Value));
    }

    /// <summary>Kommune- og fylkesnavn per lokasjon, null der lokasjonen ligger i flere.</summary>
    private async Task<Dictionary<int, (string? Municipality, string? County)>> AreaNamesByLocationAsync(
        int[] locationIds, CancellationToken cancellationToken)
    {
        if (locationIds.Length == 0) return [];
        var areas = await _context.Set<Location>().AsNoTracking()
            .Where(l => locationIds.Contains(l.Id))
            .SelectMany(l => l.Areas
                .Where(a => a.IsCurrent &&
                    (a.AreaTypeId == (int)AreaType.Municipality || a.AreaTypeId == (int)AreaType.County))
                .Select(a => new { LocationId = l.Id, a.Id, a.Name, a.AreaTypeId }))
            .ToListAsync(cancellationToken);
        return areas.GroupBy(a => a.LocationId).ToDictionary(g => g.Key, g =>
        {
            var municipalities = g.Where(a => a.AreaTypeId == (int)AreaType.Municipality).DistinctBy(a => a.Id).ToList();
            var counties = g.Where(a => a.AreaTypeId == (int)AreaType.County).DistinctBy(a => a.Id).ToList();
            return (
                Municipality: municipalities.Count == 1 ? municipalities[0].Name : null,
                County: counties.Count == 1 ? counties[0].Name : null);
        });
    }


    /// <summary>
    /// Henter observasjonslokasjoner filtrert etter taksongruppe, kategori, område m.m.
    /// Aggregerer observasjonsantall per lokasjon, sortert synkende.
    /// </summary>
    public async Task<List<LocationModel>> GetLocationsAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            filter = await SplitCustomAreaAsync(filter ?? new LocationSearchFilterDto(), cancellationToken);

            var maxResults = filter.MaxResults > 0 && filter.MaxResults <= SearchConstants.MaxLocationResults
                ? filter.MaxResults
                : SearchConstants.DefaultMaxLocations;

            // Områdefilteret lukes mot kartutsnittet før spørringen bygges. Når
            // ingen av de valgte områdene kan nå utsnittet, er svaret tomt og
            // databasen slipper å bli spurt i det hele tatt — med mindre en
            // matrikkelenhet eller et historisk område kan gi treff.
            var areaIds = ResolveAreaFilterIds(filter, filter.Envelope);
            var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
            if (areaIds.IsEmptied && locationSelection == null)
            {
                _logger.LogDebug(
                    "Ingen av de valgte områdene overlapper kartutsnittet. Returnerer tomt uten å spørre databasen.");
                return [];
            }
            var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);

            // LOKASJONSBUFFEREN FØRST
            //
            // Den svarer på filtre med null eller én dimensjon — som er der
            // tiden faktisk går. Etter at områdefilteret og polygonstien var
            // ryddet, var de tregeste kallene ikke lenger trege filtre, men
            // aggregeringen selv: rundt to sekunder for Oslo-utsnittet nesten
            // uansett filter. Det gulvet er det bufferen fjerner.
            //
            // null betyr «kan ikke besvares herfra» og er det normale utfallet
            // for alt den ikke dekker. Da faller vi gjennom til aggregeringen
            // under, uendret.
            //
            // Registreringsstatusen følger med fra bufferen: radene bærer MIN og
            // MAX av RegistrationStatusId, og utledningen der er den samme som
            // under. Uten de kolonnene måtte bufferen stått av for dette
            // endepunktet — en buffer som ikke kjenner statusen ville svart Found
            // for alt, raskt og galt.
            if (_locationCountCache is not null)
            {
                var buffret = await _locationCountCache
                    .TryGetTopLocationsAsync(filter, maxResults, cancellationToken);

                if (buffret is not null)
                {
                    _logger.LogInformation(
                        "Location search answered from cache. Returned {LocationCount} locations", buffret.Count);

                    return buffret;
                }
            }

            // AGGREGERES FRA INDEKSTABELLEN, IKKE FRA OBSERVATION
            //
            // GROUP BY LocationId over titalls millioner rader er nøyaktig det
            // columnstore er laget for. ObservationEntityIndex har
            // IX_OEI_Columnstore og kjører i batch mode; Observation har ingen
            // columnstore og faller til row mode.
            //
            // Dette ble prøvd snudd 28.09 — telle fra Observation med COUNT(*) i
            // stedet for COUNT(DISTINCT) her — og målt over hele Standard-nivået
            // ble det verre, ikke bedre:
            //
            //   Indekstabellen                              196 s
            //   Observation + tvunget loop join fra Location 322 s
            //   Observation + RECOMPILE                      488 s
            //
            // Den tvungne planen var 10x raskere på brede filtre, men 260x
            // tregere på smale (katalognr:tung gikk fra 9 ms til 13 007 ms).
            // RECOMPILE rettet den enden og åpnet den andre: regstatus:tung gikk
            // fra 1341 til 15 452 ms. Batch mode slår dedupliseringskostnaden for
            // de brede filtrene, og de er flertallet.
            //
            // GetLocationPolygonsAsync teller derimot FRA Observation, og det er
            // riktig der: den henter langt færre rader (MaxPolygonResults), så
            // columnstore-fordelen veier mindre enn deduplisering koster. Målt
            // 1029 s mot 457 s. At de to endepunktene bruker hver sin sti er et
            // bevisst valg, ikke et etterslep.
            //
            // FLERE RADER PER OBSERVASJON: en observasjon har én rad per område
            // den ligger i, så det er distinkte ObservationId som telles, ikke
            // rader. Å forankre på kommuneraden i stedet ville gitt COUNT(*),
            // men er FEIL: 4 374 852 observasjoner har lokalitet uten
            // kommunerad — de ligger i havet, på Svalbard eller utenfor
            // kommunegrensene — og ville falt stille ut.
            // En kort lokasjonsliste som avgrenser søket romlig, snevres inn til utsnittet først,
            // og utsnittet holdes utenfor hovedspørringen. Med det der velger SQL Server en
            // seriell plan som leser hele columnstore på én tråd.
            var geometriSrid = await HentGeometriSridAsync(cancellationToken);
            var utsnitt = filter.Envelope;
            if (utsnitt != null)
            {
                if (customAreaLocationIds is { Length: < LocationListStore.MinStoredLength })
                {
                    customAreaLocationIds = await NarrowToEnvelopeAsync(customAreaLocationIds, utsnitt, geometriSrid, cancellationToken);
                    if (customAreaLocationIds.Length == 0) return [];
                    utsnitt = null;
                }
                else if (locationSelection is { HistoricalAreaIds: null, CadastralLocationIds: { Length: < LocationListStore.MinStoredLength } cadastral }
                         && (areaIds.IsUnset || areaIds.IsEmptied))
                {
                    var iUtsnittet = await NarrowToEnvelopeAsync(cadastral, utsnitt, geometriSrid, cancellationToken);
                    if (iUtsnittet.Length == 0) return [];
                    locationSelection = locationSelection with { CadastralLocationIds = iUtsnittet };
                    utsnitt = null;
                }
            }

            var indexQuery = _context.Set<ObservationEntityIndex>()
                .AsNoTracking()
                .Where(idx => idx.LocationId != null);

            if (NeedsRecompileForEnvelope(utsnitt) || NeedsRecompileWithLocationBasedAreas(filter))
            {
                indexQuery = indexQuery.TagWith(QueryHintInterceptor.RecompileTag);
            }

            indexQuery = ApplyListViewFiltersToEntityIndex(indexQuery, filter, customAreaLocationIds);
            indexQuery = ApplyEnvelopeFilterToEntityIndex(indexQuery, utsnitt, geometriSrid);
            indexQuery = ApplyAreaFilterToEntityIndex(indexQuery, areaIds, locationSelection);

            // ThenBy(LocationId) gjør Take deterministisk. Sortering på antall
            // alene holder ikke: for Oslo-utsnittet uten filtre ligger
            // grenseverdien ved TOP 100 000 på to observasjoner, og 42 308
            // lokasjoner har nøyaktig to.
            //
            // Koordinatene hentes ETTER Take. Har man Latitude/Longitude med i
            // GROUP BY-nøkkelen, må joinen mot Location skje før aggregeringen,
            // for alle treff — målt 2332 ms / 10 855 ms CPU mot 36 ms / 104 ms
            // CPU med joinen etterpå.
            var locationModels = await indexQuery
                .GroupBy(idx => idx.LocationId!.Value)
                .Select(g => new
                {
                    LocationId = g.Key,
                    ObservationCount = g.Select(idx => idx.ObservationId).Distinct().Count(),
                    LavesteStatus = g.Min(idx => idx.RegistrationStatusId),
                    HoyesteStatus = g.Max(idx => idx.RegistrationStatusId)
                })
                .OrderByDescending(x => x.ObservationCount)
                .ThenBy(x => x.LocationId)
                .Take(maxResults)
                .Join(_context.Set<Location>(),
                    a => a.LocationId,
                    l => l.Id,
                    (a, l) => new LocationModel
                    {
                        Id = a.LocationId,
                        Latitude = l.Latitude ?? 0,
                        Longitude = l.Longitude ?? 0,
                        ObservationCount = a.ObservationCount,
                        // STATUS FRA DEN DENORMALISERTE KOLONNEN, IKKE FRA TAGGENE
                        //
                        // RegistrationStatusId på indekstabellen er satt med
                        // nøyaktig samme regel som en join mot ObservationTags ville
                        // gitt: 3 når funnet har NotRecovered-taggen, ellers 2 ved
                        // Absent, ellers 1. Se DerivedTableSql.
                        //
                        // MIN og MAX i stedet for å telle: en observasjon har én rad
                        // per område den ligger i, så enhver telling her måtte
                        // deduplisere på ObservationId først. MIN og MAX er
                        // upåvirket av duplikater og gir samme svar gratis.
                        //
                        //   MIN = 1  -> minst ett funn matcher    -> Found
                        //   MAX = 2  -> alle er ikke funnet       -> Absent
                        //   ellers   -> noen er ikke gjenfunnet   -> NotRecovered
                        RegistrationStatus = a.LavesteStatus == (byte)RegistrationStatus.Found
                            ? RegistrationStatus.Found
                            : a.HoyesteStatus == (byte)RegistrationStatus.Absent
                                ? RegistrationStatus.Absent
                                : RegistrationStatus.NotRecovered
                    })
                .ToListAsync(cancellationToken);

            _logger.LogInformation("Location search completed successfully. Returned {LocationCount} locations", locationModels.Count);

            return locationModels;
        }
        catch (InvalidOperationException ex)
        {
            throw new ApplicationException("Failed to retrieve locations due to an invalid operation. Please verify your search parameters.", ex);
        }
        catch (DbUpdateException ex)
        {
            throw new ApplicationException("A database error occurred while retrieving locations. Please try again later.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ApplicationException("An unexpected error occurred while retrieving locations. Please contact support if the problem persists.", ex);
        }
    }

    /// <summary>
    /// Teller distinkte lokasjoner som matcher filteret, cappet til MaxLocationCount.
    /// Samme gruppering som GetLocationsAsync, men uten koordinat-join — brukes av
    /// frontend til å velge mellom områdelag og direkte lokasjonsklustering.
    /// </summary>
    public async Task<LocationCountDto> GetLocationCountAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            filter = await SplitCustomAreaAsync(filter ?? new LocationSearchFilterDto(), cancellationToken);

            // Samme luking som GetLocationsAsync: når ingen av de valgte områdene
            // kan nå kartutsnittet, er svaret tomt og databasen slipper å bli spurt.
            var areaIds = ResolveAreaFilterIds(filter, filter.Envelope);
            var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
            if (areaIds.IsEmptied && locationSelection == null)
            {
                _logger.LogDebug(
                    "Ingen av de valgte områdene overlapper kartutsnittet. Returnerer 0 uten å spørre databasen.");
                return new LocationCountDto { Count = 0, Truncated = false };
            }
            var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);

            // SAMME KILDE SOM GetLocationsAsync
            //
            // Telles fra indekstabellen, ikke fra Observation. To grunner:
            //
            // 1. Tallet skal stemme med det kartet faktisk tegner.
            //    Observation.LocationId er et ekte supersett: målt mot
            //    Artskart3IndexProdLikeTestMigrations har Observation 5 090 922
            //    distinkte lokasjoner mot indeksens 5 090 711. De 211 lokasjonene
            //    som skiller — 722 048 observasjoner — har ingen områderad, og
            //    GetLocationsAsync returnerer dem derfor aldri. Avviket er ikke
            //    teoretisk: regstatus=2 gir 5 925 lokasjoner telt fra Observation
            //    mot 5 923 fra indeksen. Telt fra Observation kunne endepunktet si
            //    «under taket» for lokasjoner kartet ikke får se.
            //
            // 2. Selektive filtre blir dramatisk raskere. Målt, ufiltrert og med
            //    fire filtre (elapsed / CPU):
            //
            //      filter              Observation        indekstabellen
            //      ingen filter          46 /   31 ms      75 / 109 ms
            //      regstatus=1 (bredt)   73 /  203 ms      73 / 142 ms
            //      taksongruppe=19       39 /   47 ms      42 /  31 ms
            //      regstatus=3          979 / 3 498 ms     21 /  31 ms
            //      regstatus=2        1 738 / 7 451 ms     48 /  79 ms
            //
            //    Skillet er om taket nås. Gjør det det, stopper begge stier tidlig
            //    og Observation er marginalt raskest — IX_LocationId er sortert på
            //    LocationId, så TOP kan strømme ut grupper og gi seg. Men da er
            //    Truncated svaret, og det eksakte tallet kastes uansett.
            //
            //    Under taket finnes ingen tidlig exit: hele det filtrerte settet må
            //    aggregeres, og da er columnstore i batch mode 36-47x raskere.
            //    Det er nettopp DER svaret betyr noe — frontend klustrer direkte
            //    først når antallet er lavt (DIRECT_CLUSTER_MAX_LOCATIONS).
            //
            // Her trengs verken COUNT(DISTINCT ObservationId) per lokasjon eller
            // sortering, bare lokasjonens identitet. Flere indeksrader per
            // observasjon er dermed uproblematisk: GROUP BY kollapser dem. Det er
            // nettopp dedupliseringen som gjør tellingen dyr i GetLocationsAsync,
            // og den slipper vi her.
            var indexQuery = _context.Set<ObservationEntityIndex>()
                .AsNoTracking()
                .Where(idx => idx.LocationId != null);

            indexQuery = ApplyListViewFiltersToEntityIndex(indexQuery, filter, customAreaLocationIds, forceAlienSpeciesIndex: true);
            indexQuery = ApplyEnvelopeFilterToEntityIndex(indexQuery, filter.Envelope, await HentGeometriSridAsync(cancellationToken));

            // Kanten av et egendefinert område kommer hit som lokasjonsliste ved siden av
            // områdene helt innenfor. Den tellingen ble tregere med listen lagret enn som
            // JSON: målt 0,39 mot 0,22 s for 220 000 lokasjoner rundt Oslo.
            indexQuery = ApplyAreaFilterToEntityIndex(indexQuery, areaIds, locationSelection, useStoredList: false);

            // TELLES I DATABASEN, IKKE OVER LEDNINGEN
            //
            // Take + CountAsync blir SELECT COUNT(*) FROM (SELECT TOP (n) ...).
            // Den forrige formen hentet opptil 100 001 ID-er ut av SQL Server bare
            // for å måle lengden på listen.
            //
            // Taket er MaxLocationCount + 1 fordi én over grensen er nok til å
            // vite at den er passert. Over taket er Truncated svaret, og det
            // eksakte tallet uinteressant.
            // RECOMPILE, FORDI ET BOOL-FILTER ER TO HELT ULIKE SPØRRINGER
            //
            // Bool-filtrene er ekstremt skjeve: 9 739 rader har Sensitive = 1 og
            // 134 695 602 har 0. Planen som er riktig for den ene verdien er
            // katastrofal for den andre, og EF sender verdien som parameter — så
            // den første kjøringen etter oppstart bestemmer planen for begge.
            //
            // Målt på sensitivitet, samme spørring, bare ulik plan:
            //
            //   plan kompilert for Sensitive = 1 (sjelden)     32 ms
            //   SAMME plan gjenbrukt for Sensitive = 0       3 603 ms
            //   egen plan for Sensitive = 0                    86 ms
            //
            // Hverken statistikk eller indeks hjelper mot dette — det er ikke et
            // estimatproblem, men gjenbruk av en plan for en annen verdi. Prøvd og
            // forkastet: FULLSCAN-statistikk på de fire bool-kolonnene (de var
            // samplet på 0,54 %, og det var en reell feil å rette, men tiden endret
            // seg ikke), og en egen indeks med LocationId som ledende nøkkel
            // (optimizeren valgte den aldri — 0 seeks, 0 scans — og columnstore
            // gjør samme jobb i 105 ms når planen først er riktig).
            //
            // Samme avveining som listevisningen gjør: ~20 ms per kall for å
            // kompilere, mot sekunder når planen er feil. Tellingen kjøres ved hver
            // filterendring, så den dyre enden er den som merkes.
            var antall = await indexQuery
                .GroupBy(idx => idx.LocationId!.Value)
                .Select(g => g.Key)
                .Take(SearchConstants.MaxLocationCount + 1)
                .TagWith(QueryHintInterceptor.RecompileTag)
                .TagWith(QueryHintInterceptor.NoGrantFeedbackTag)
                .CountAsync(cancellationToken);

            var truncated = antall > SearchConstants.MaxLocationCount;
            return new LocationCountDto
            {
                Count = truncated ? SearchConstants.MaxLocationCount : antall,
                Truncated = truncated,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ApplicationException("An unexpected error occurred while counting locations. Please contact support if the problem persists.", ex);
        }
    }

    /// <summary>
    /// Legger til felles filterpredikater (taksongruppe, kategori, område, atferd, etc.) på en observasjonsspørring.
    /// Brukes av både lokasjons- og områdemarkørspørringer.
    /// </summary>
    /// <summary>
    /// Filtrene som er felles for listevisningen, lokasjonssøket og
    /// polygonhentingen.
    ///
    /// <paramref name="areaIds"/> er ferdig oppslåtte område-ID-er, eventuelt
    /// luket mot kartutsnittet. Utelates de, slås de opp her uten luking — som er
    /// riktig for listevisningen, der det ikke finnes noe utsnitt å luke mot.
    /// </summary>
    private IQueryable<Observation> ApplyCommonFilters(
        IQueryable<Observation> query, IObservationFilter filter, LocationSelection? locationSelection, int[]? customAreaLocationIds,
        AreaFilterIds? areaIds = null)
    {
        if (filter.TaxonGroupIds?.Any() == true)
        {
            var taxonGroupIds = filter.TaxonGroupIds.ToList();
            query = query.Where(o => taxonGroupIds.Contains(o.TaxonGroupId));
        }

        if (filter.TaxonIds?.Any() == true && !filter.IncludeDescendantTaxa)
        {
            var taxonIds = filter.TaxonIds;
            query = query.Where(o => taxonIds.Contains(o.TaxonId));
        }
        else if (filter.TaxonIds?.Any() == true)
        {
            // Hierarkisk filtrering via ObservationTaxonHierarchy — inkluderer alle etterkommere.
            // Etterkommere som allerede er dekket av et annet valgt takson fjernes først:
            // deres UNION-gren ville bare gjentatt rader grenen over allerede ga.
            IQueryable<int>? combinedQuery = null;
            foreach (var taxonId in _taxonHierarchy.RemoveRedundantDescendants(filter.TaxonIds)!)
            {
                var subquery = GetObservationIdsByTaxonHierarchy(taxonId);
                combinedQuery = combinedQuery == null ? subquery : combinedQuery.Union(subquery);
            }
            query = query.Where(o => combinedQuery!.Contains(o.Id));
        }

        query = ObservationQueryBuilder.ApplyCategoryFilter(
            _context,
            query,
            filter.CategoryIds,
            id => _alienSpeciesCategories.Categories.ContainsKey(id));

        // Geografiske områdefiltre (OR — observasjon i minst ett av områdene). Fylker,
        // kommuner, verneområder og havområder via ObservationEntityIndex, matrikkelenheter
        // og historiske områder via lokasjonene som ligger innenfor dem.
        //
        // Har kalleren allerede slått opp og luket ID-ene mot kartutsnittet,
        // brukes de. Ellers slås de opp her, som før.
        var area = areaIds ?? ResolveAreaFilterIds(filter, envelope: null);
        query = ObservationQueryBuilder.WhereInAreasOrLocations(_context, query, SelectedAreaIndexRows(area), locationSelection);
        query = ObservationQueryBuilder.WhereInCustomArea(_context, query, customAreaLocationIds);

        // Institusjonsfilter (AND — separat fra geografiske filtre).
        // Denormalisert kolonne, ikke lenger self-join mot indekstabellen.
        if (filter.OrganizationIds?.Any() == true)
        {
            var orgIds = filter.OrganizationIds;
            query = query.Where(o => o.InstitutionOrgId.HasValue && orgIds.Contains(o.InstitutionOrgId.Value));
        }

        // Atferd — denormalisert kolonne i stedet for semi-join mot Behaviors.
        // Fylles med laveste BehaviorId fra ObservationBehaviors, se DerivedTableSql.
        //
        // Verdiene filtreres til tinyint-området FØR castet, som i
        // ComputeFilteredAreaCounts. C# caster unchecked, så (byte)257 blir 1:
        // uten dette ville behaviorIds=[257] gitt treff på atferd 1. Før denne
        // endringen sammenlignet listevisningen rå int og fant korrekt ingenting,
        // så vakten er det som bevarer oppførselen.
        if (filter.BehaviorIds?.Any() == true)
        {
            var behaviorIds = filter.BehaviorIds
                .Where(id => id is >= byte.MinValue and <= byte.MaxValue)
                .Select(id => (byte)id)
                .ToList();

            // Alle oppgitte IDer var utenfor tinyint-området. Da finnes ingen
            // matchende rader — returner tomt, aldri ufiltrert.
            query = behaviorIds.Count == 0
                ? query.Where(o => false)
                : query.Where(o => o.BehaviorId.HasValue && behaviorIds.Contains(o.BehaviorId.Value));
        }

        if (filter.BasisOfRecordIds?.Any() == true)
        {
            var basisOfRecordIds = filter.BasisOfRecordIds.ToList();
            query = query.Where(o => basisOfRecordIds.Contains(o.BasisOfRecordId));
        }

        // Registreringsstatus — denormalisert kolonne, ikke lenger utledet av
        // tagger per rad. Verdiene er de samme: 1 = funnet, 2 = ikke påvist
        // (TagId 5), 3 = ikke gjenfunnet (TagId 6), og kolonnen fylles av samme
        // CASE som importen bruker, se DerivedTableSql.
        //
        // Målt på verdi 2 (193 510 observasjoner, 0,32 %): 1548 ms med taggene,
        // 89 ms med kolonnen. Kostnaden lå i oppslagene semi-joinen tvang fram,
        // ikke i predikatet.
        //
        // Verdi 1 var billig også før — med sortert indeks fyller den TOP-en på
        // de første radene, så anti-joinen evalueres noen hundre ganger, ikke 61
        // millioner. Den er med her for konsistens, ikke for ytelse.
        if (filter.RegistrationStatusId.HasValue)
        {
            var registrationStatusId = (byte)filter.RegistrationStatusId.Value;
            query = query.Where(o => o.RegistrationStatusId == registrationStatusId);
        }

        if (filter.CoordinatePrecision?.From.HasValue == true)
        {
            query = query.Where(o => o.CoordinatePrecisionInMeters >= filter.CoordinatePrecision.From.Value);
        }

        if (filter.CoordinatePrecision?.To.HasValue == true)
        {
            query = query.Where(o => o.CoordinatePrecisionInMeters <= filter.CoordinatePrecision.To.Value);
        }

        if (filter.Period?.From.HasValue == true)
        {
            var fromDate = PeriodBounds.InclusiveLower(filter.Period.From.Value);
            query = query.Where(o => o.DateTimeCollected >= fromDate);
        }

        if (filter.Period?.To.HasValue == true)
        {
            // Eksklusiv øvre grense, se PeriodBounds: datetime2 har brøkdeler av
            // et sekund, og <= 23:59:59 utelot dem.
            var beforeDate = PeriodBounds.ExclusiveUpper(filter.Period.To.Value);
            query = query.Where(o => o.DateTimeCollected < beforeDate);
        }

        // Prosjekt/datasett — semi-join mot ObservationProject. Egen tabell fordi
        // datasett ikke er 1:1: 745 066 observasjoner har flere enn ett.
        if (filter.ProjectOrgIds?.Any() == true)
        {
            var projectOrgIds = filter.ProjectOrgIds;
            query = query.Where(o => _context.Set<ObservationProject>()
                .Any(d => d.ObservationId == o.Id && projectOrgIds.Contains(d.ProjectOrgId)));
        }

        // Samling — denormalisert kolonne. Frontend sender ID fra typeahead, så
        // strengsammenligningen mot CollectionCode er borte.
        query = ObservationQueryBuilder.ApplyDatasetFilter(query, filter);

        // Katalognummer løses opp til ObservationId-er av oppslagsendepunktet.
        // Her er det bare en PK-liste igjen.
        if (filter.ObservationIds?.Any() == true)
        {
            var observationIds = filter.ObservationIds;
            query = query.Where(o => observationIds.Contains(o.Id));
        }

        // Bilder — denormalisert kolonne i stedet for MediaFiles.Any(). Samme
        // grep og samme grunn som registreringsstatus: semi-joinen tvang fram
        // oppslag per kandidatrad.
        if (filter.WithImages.HasValue)
        {
            var withImages = filter.WithImages.Value;
            query = query.Where(o => o.HasMediaFiles == withImages);
        }

        // Annotering og sensitivitet — denormaliserte kolonner i stedet for
        // Tags.Any(). Den SELEKTIVE halvdelen var den trege: listevisningen
        // sorterer på dato og tar TOP 10, så semi-joinen måtte probe
        // ObservationTags for hver rad nedover datoindeksen til ti treff hadde
        // samlet seg — 1,5 millioner rader for annotering, 6,3 for sensitivitet.
        // De filtrerte indeksene i AddObservationAnnotationAndSensitiveColumns
        // betjener kolonnene; negasjonen går som før på datoindeksen.
        if (filter.ChangedByAnnotation.HasValue)
        {
            var changedByAnnotation = filter.ChangedByAnnotation.Value;
            query = query.Where(o => o.ChangedByAnnotation == changedByAnnotation);
        }

        query = ObservationQueryBuilder.ApplyHiddenFilter(query, filter.HiddenObservations);

        if (filter.Sensitive.HasValue)
        {
            var sensitive = filter.Sensitive.Value;
            query = query.Where(o => o.Sensitive == sensitive);
        }

        if (filter.UncertainIdentification.HasValue)
        {
            var uncertainIdentification = filter.UncertainIdentification.Value;
            query = query.Where(o => o.UncertainIdentification == uncertainIdentification);
        }

        if (filter.Introduced.HasValue)
        {
            var introduced = filter.Introduced.Value;
            query = query.Where(o => o.Introduced == introduced);
        }

        if (filter.Period?.Months?.Any() == true)
        {
            // Observation.MonthCollected har IX_Observation_MonthCollected.
            // DATEPART på DateTimeCollected kunne ikke bruke den.
            //
            // Distinct som i de to andre filterstiene. Validatoren begrenser lista
            // til tolv, så det er ikke lenger et volumspørsmål — men stiene skal gi
            // samme spørring for samme filter.
            //
            // Eksporten går IKKE gjennom denne: den bygger sitt eget filter i
            // ObservationQueryBuilder.ApplyRangeFilters. Den leser nå samme kolonne
            // med samme form, og endres denne grenen, må den endres også.
            var months = filter.Period.Months
                .Where(m => m is >= 1 and <= 12)
                .Distinct()
                .ToList();

            query = months.Count == 0
                ? query.Where(o => false)
                : query.Where(o => o.MonthCollected.HasValue && months.Contains(o.MonthCollected.Value));
        }

        return query;
    }
    /// <summary>
    /// Returnerer ObservationId-er som matcher et gitt taxonId via ObservationTaxonHierarchy.
    /// </summary>
    private IQueryable<int> GetObservationIdsByTaxonHierarchy(int taxonId) =>
        ObservationQueryBuilder.GetObservationIdsByTaxonHierarchy(_context, _taxonHierarchy, taxonId);

    /// <summary>
    /// Henter områdemarkører (fylker/kommuner) gruppert etter navn med observasjonsantall.
    /// Hybrid tilnærming: uten filtre brukes pre-beregnet antall fra Area-tabellen,
    /// med filtre beregnes antall dynamisk via ObservationEntityIndex.
    /// </summary>
    /// <summary>
    /// Laster områder for et gitt zoomnivå, inkludert havområder og Svalbard/Bjørnøya/Jan Mayen
    /// når de er i filteret eller vi laster zoomnivå 1 uten filtre (for prefetch av geometrier).
    /// </summary>
    /// <summary>
    /// Laster områdene for et zoomnivå.
    ///
    /// includeGeometry = false utelater WktPolygon og Centroid. Områdetellingene trenger
    /// dem ikke — de grupperer på Fid og returnerer bare tall — men de utgjør 15 MB på
    /// zoomnivå 2, og EF må materialisere hver av dem til et geometriobjekt.
    ///
    /// Målt på AreaCounts: zoomnivå 1 (25 områder, 2 MB geometri) 61 ms mot zoomnivå 2
    /// (357 områder, 15 MB) 231 ms. Differansen skalerer med geometri som aldri brukes.
    /// </summary>
    private async Task<List<Area>> LoadAreasForZoomLevel(
        int zoomLevel, LocationSearchFilterDto? filter, CancellationToken cancellationToken, bool includeGeometry = true)
    {
        var query = _context.Set<Area>().AsNoTracking();

        // Havområder og Svalbard/Bjørnøya/Jan Mayen finnes kun med zoomnivå 1 i databasen,
        // men skal vises på både zoomnivå 1 og 2 (cross-level areas)
        if (zoomLevel is 1 or 2)
        {
            return await SelectAreas(query
                .Where(a => a.IsCurrent == true && (
                    a.ZoomLevel == zoomLevel ||
                    a.AreaTypeId == (int)Artskart3.Core.Domain.Enums.AreaType.OceanArea ||
                    a.AreaTypeId == (int)Artskart3.Core.Domain.Enums.AreaType.SvalbardBjørnøyaAndJanMayen
                )), includeGeometry)
                .ToListAsync(cancellationToken);
        }

        var areas = await SelectAreas(query
            .Where(a => a.ZoomLevel == zoomLevel && a.IsCurrent == true), includeGeometry)
            .ToListAsync(cancellationToken);

        // Havområder kan ha et annet zoomnivå — last inn separat når de er i filteret
        if (filter?.OceanAreaIds?.Any() == true)
        {
            var loadedFids = areas.Select(a => a.Fid).ToHashSet();
            var missingOceanFids = filter.OceanAreaIds.Where(fid => !loadedFids.Contains(fid)).ToArray();
            if (missingOceanFids.Length > 0)
            {
                var oceanAreas = await SelectAreas(query
                    .Where(a => a.IsCurrent && missingOceanFids.Contains(a.Fid)), includeGeometry)
                    .ToListAsync(cancellationToken);
                areas.AddRange(oceanAreas);
            }
        }

        return areas;
    }

    /// <summary>
    /// Feltene som faktisk leses nedstrøms. Uten geometri projiseres det til en
    /// Area-instans med bare disse — resten står som default, og ingen av dem leses.
    ///
    /// Holdes bevisst eksplisitt: legger noen til et felt i markør-stien uten å ta det
    /// med her, blir det stille null i tellestien i stedet for en kompileringsfeil.
    /// </summary>
    private static IQueryable<Area> SelectAreas(IQueryable<Area> query, bool includeGeometry) =>
        includeGeometry
            ? query
            : query.Select(a => new Area
            {
                Id = a.Id,
                Fid = a.Fid,
                Name = a.Name,
                AreaTypeId = a.AreaTypeId,
                ParentFid = a.ParentFid,
                ZoomLevel = a.ZoomLevel,
                ObservationCount = a.ObservationCount,
                DocumentId = a.DocumentId,
                IsCurrent = a.IsCurrent,
            });

    /// <summary>
    /// Filtrerer områder og beregner observasjonsantall basert på aktive filtre.
    /// Returnerer den filtrerte områdelisten og en funksjon for å slå opp antall per Fid.
    /// </summary>
    private async Task<(List<Area> areas, Func<Area, int> countFor)> FilterAndComputeCounts(
        List<Area> areas, LocationSearchFilterDto? filter, CancellationToken cancellationToken)
    {
        if (filter?.HasLocationBasedAreas == true && HasAreaFilter(filter))
        {
            return await FilterAndComputeCountsWithLocationBasedAreas(areas, filter, cancellationToken);
        }

        var hasFilters = filter?.HasActiveFilters == true;
        var needsDynamicCounts = hasFilters && filter!.HasObservationAttributeFilters;
        Dictionary<(int entityTypeId, int entityId), int>? dynamicCounts = null;
        Dictionary<string, int>? municipalityCountsByCounty = null;
        Dictionary<(int AreaTypeId, string Fid), int>? selectedAreaCounts = null;

        // Steg 1: Filtrer hvilke områder som vises
        var hasAreaSelection = hasFilters && (
            filter!.CountyIds?.Length > 0 ||
            filter.MunicipalityIds?.Length > 0 ||
            filter.OceanAreaIds?.Length > 0);

        // Sann bare når områdelista faktisk ble kortere. Se ComputeFilteredAreaCounts:
        // en uendret liste trenger ikke id-filteret i spørringen i det hele tatt.
        var areasAreNarrowed = false;

        if (hasAreaSelection)
        {
            var filtered = FilterAreasBySelection(areas, filter!);
            if (filtered.Count > 0)
            {
                areasAreNarrowed = filtered.Count < areas.Count;
                areas = filtered;
            }
            else if (!needsDynamicCounts)
            {
                areas = filtered;
            }
        }

        // Steg 2: Bestem tellemåte
        if (needsDynamicCounts)
        {
            // Bufferen svarer bare på filtre den faktisk dekker; null betyr «tell som
            // før». Den kan altså aldri gi et dårligere svar enn tellingen — i verste
            // fall koster den ett raskt oppslag mot en liten tabell før vi teller
            // likevel. Se AreaCountCacheService for hva som dekkes.
            dynamicCounts = null;
            if (_areaCountCache is not null)
                dynamicCounts = await _areaCountCache.TryGetCountsAsync(filter!, areas, areasAreNarrowed, cancellationToken);

            // Er valget finere enn utdatanivået, lønner det seg å ankre på det
            // fine nivået og rulle opp. Null betyr «ikke denne formen».
            dynamicCounts ??= await ComputeRolledUpAreaCounts(areas, filter!, cancellationToken);

            dynamicCounts ??= await ComputeFilteredAreaCounts(areas, filter!, areasAreNarrowed, cancellationToken);
        }
        else
        {
            var hasMunicipalityFilter = hasAreaSelection && filter!.MunicipalityIds?.Length > 0;
            var areasAreCounties = areas.Count > 0 && !areas.Any(a => filter?.MunicipalityIds?.Contains(a.Fid) == true);

            if (hasMunicipalityFilter && areasAreCounties)
            {
                municipalityCountsByCounty = await AggregateMunicipalityCountsByCounty(
                    filter!.MunicipalityIds!, cancellationToken);

                // Et fylke eller havområde som er valgt selv, telles helt, ikke som summen av de
                // valgte kommunene i det. Oppdelingen av et egendefinert område gir ofte et slikt
                // valg, for eksempel Oslo som fylke og Bærum som kommune.
                var selectedThemselves = areas
                    .Where(a => filter.CountyIds?.Contains(a.Fid) == true || filter.OceanAreaIds?.Contains(a.Fid) == true)
                    .ToList();
                if (selectedThemselves.Count > 0)
                {
                    var visible = _areaCountCache is null
                        ? null
                        : await CountVisibleInAreasAsync(selectedThemselves, areasAreNarrowed: true, cancellationToken);
                    selectedAreaCounts = selectedThemselves.ToDictionary(
                        a => (a.AreaTypeId, a.Fid),
                        a => visible is null ? a.ObservationCount ?? 0 : CountFromCells(visible, a));
                }
            }
            else if (_areaCountCache is not null)
            {
                dynamicCounts = await CountVisibleInAreasAsync(areas, areasAreNarrowed, cancellationToken);
            }
        }

        int CountFor(Area a)
        {
            if (dynamicCounts is not null)
            {
                return CountFromCells(dynamicCounts, a);
            }

            if (municipalityCountsByCounty != null)
            {
                return selectedAreaCounts?.TryGetValue((a.AreaTypeId, a.Fid), out var own) == true
                    ? own
                    : municipalityCountsByCounty.GetValueOrDefault(a.Fid, 0);
            }

            return a.ObservationCount ?? 0;
        }

        return (areas, CountFor);
    }

    /// <summary>
    /// Totalene per område uten skjulte funn. Area.ObservationCount teller dem med, så
    /// standardutvalget må lese bufferen. Null når den ikke er klar: da brukes de
    /// forhåndsberegnede tallene, litt for høye, framfor å telle hele tabellen.
    ///
    /// Filteret er tomt med vilje, også med områdevalg. Områdene er allerede luket, og
    /// geografi-dimensjonen ville gitt samme tall, men målt 37 mot 568 ms.
    /// </summary>
    private Task<Dictionary<(int EntityTypeId, int EntityId), int>?> CountVisibleInAreasAsync(
        List<Area> areas, bool areasAreNarrowed, CancellationToken cancellationToken) =>
        _areaCountCache!.TryGetCountsAsync(new LocationSearchFilterDto(), areas, areasAreNarrowed, cancellationToken);

    private int CountFromCells(Dictionary<(int entityTypeId, int entityId), int> counts, Area area)
    {
        var entityId = _areaHierarchy.FidToEntityId(area.Fid);
        return entityId.HasValue ? counts.GetValueOrDefault((area.AreaTypeId, entityId.Value), 0) : 0;
    }

    /// <summary>
    /// Områder og matrikkelenheter eller historiske områder, som OR-es. Områdene telles som
    /// om de lokasjonsbaserte valgene ikke var i filteret, slik at bufferen, opprullingen og
    /// innsnevringen til de valgte områdene virker som ellers. Deretter legges de
    /// lokasjonsbaserte valgenes observasjoner UTENFOR de valgte områdene til. De to
    /// delene er disjunkte, så tallene kan summeres.
    ///
    /// Telt samlet, med områdene og matrikkelenhetene i én spørring, måtte alle cellene
    /// telles med geo-semijoin og distinkte observasjoner: 1,9 s for de 15 største
    /// kommunene og en liten eiendom, mot 40 ms for kommunene alene.
    ///
    /// Celler utenfor valget teller bare de lokasjonsbaserte valgenes observasjoner, som
    /// når områdene filtreres alene og bare de valgte cellene vises.
    /// </summary>
    private async Task<(List<Area> areas, Func<Area, int> countFor)> FilterAndComputeCountsWithLocationBasedAreas(
        List<Area> areas, LocationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        var (areaCells, countInAreas) = await FilterAndComputeCounts(areas, filter.WithoutLocationBasedAreas(), cancellationToken);
        var outsideAreas = await ComputeLocationBasedCountsOutsideAreas(areas, filter, cancellationToken);

        var shownForAreas = areaCells.ToHashSet();
        int CountFor(Area a) => (shownForAreas.Contains(a) ? countInAreas(a) : 0) + CountFromCells(outsideAreas, a);

        return (areas.Where(a => shownForAreas.Contains(a) || CountFromCells(outsideAreas, a) > 0).ToList(), CountFor);
    }

    /// <summary>
    /// Observasjonene på lokasjonene til matrikkelenhetene og de historiske områdene som
    /// ikke ligger i noen av de valgte områdene, per celle. Bare disse observasjonene leses,
    /// og hver av dem slås opp på primærnøkkelen for å utelukke områdene.
    /// </summary>
    private async Task<Dictionary<(int entityTypeId, int entityId), int>> ComputeLocationBasedCountsOutsideAreas(
        List<Area> areas, LocationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        var locationSelection = (await ResolveLocationsAsync(filter, cancellationToken))!;
        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);
        var inSelectedAreas = SelectedAreaIndexRows(ResolveAreaFilterIds(filter, envelope: null))!;
        var entityTypeIds = areas.Select(a => a.AreaTypeId).Distinct().ToArray();

        var query = locationSelection.Apply(
            _context, _context.Set<ObservationEntityIndex>().Where(idx => entityTypeIds.Contains(idx.EntityTypeId)));

        // Kantlokasjonene til et oppdelt egendefinert område har per definisjon ingen rader i
        // områdene, så utelukkelsen er unødvendig der. Den er ett oppslag per observasjon.
        if (!IsCustomAreaEdge(filter))
        {
            query = query.Where(idx => !inSelectedAreas.Any(geo => geo.ObservationId == idx.ObservationId));
        }

        if (NeedsRecompileWithLocationBasedAreas(filter))
        {
            query = query.TagWith(QueryHintInterceptor.RecompileTag);
        }

        var counts = await ApplyAttributeFiltersToEntityIndex(query, filter, customAreaLocationIds)
            .GroupBy(idx => new { idx.EntityTypeId, idx.EntityId })
            .Select(g => new { g.Key.EntityTypeId, g.Key.EntityId, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return counts.ToDictionary(x => (x.EntityTypeId, x.EntityId), x => x.Count);
    }

    public async Task<IEnumerable<AreaMarkerDto>> GetAreaMarkersAsync(int zoomLevel, LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (filter != null) filter = await SplitCustomAreaAsync(filter, cancellationToken);
            var areas = await LoadAreasForZoomLevel(zoomLevel, filter, cancellationToken);
            var (filteredAreas, countFor) = await FilterAndComputeCounts(areas, filter, cancellationToken);

            return filteredAreas
                .GroupBy(a => a.Name)
                .Select(g =>
                {
                    var firstArea = g.FirstOrDefault(a => a.WktPolygon != null) ?? g.First();
                    var count = g.Sum(countFor);

                    return new AreaMarkerDto
                    {
                        Id = g.Min(a => a.Id),
                        DocumentId = firstArea.DocumentId,
                        Fid = firstArea.Fid,
                        Name = g.Key,
                        AreaTypeId = firstArea.AreaTypeId,
                        ParentFid = firstArea.ParentFid,
                        ObservationCount = count,
                        WktsPolygon = firstArea.WktPolygon?.AsText(),
                        Centroid = firstArea.Centroid?.Coordinate != null
                            ? new CentroidDto { X = firstArea.Centroid.Coordinate.X, Y = firstArea.Centroid.Coordinate.Y }
                            : null
                    };
                })
                .Where(a => a.ObservationCount > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Feil ved henting av områder for zoomnivå: {ZoomLevel}", zoomLevel);
            throw new ApplicationException(
                "En feil oppstod ved henting av områder. Prøv igjen senere.", ex);
        }
    }

    public async Task<IEnumerable<AreaCountDto>> GetAreaCountsAsync(int zoomLevel, LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (filter != null) filter = await SplitCustomAreaAsync(filter, cancellationToken);
            // Uten geometri: endepunktet returnerer Fid og antall, og rører aldri
            // polygonene. Se LoadAreasForZoomLevel for målingene.
            var areas = await LoadAreasForZoomLevel(zoomLevel, filter, cancellationToken, includeGeometry: false);
            var (filteredAreas, countFor) = await FilterAndComputeCounts(areas, filter, cancellationToken);

            return filteredAreas
                .GroupBy(a => a.Fid)
                .Select(g =>
                {
                    var count = g.Sum(countFor);
                    return new AreaCountDto
                    {
                        Fid = g.Key,
                        ObservationCount = count
                    };
                })
                .Where(a => a.ObservationCount > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Feil ved henting av områdeantall for zoomnivå: {ZoomLevel}", zoomLevel);
            throw new ApplicationException(
                "En feil oppstod ved henting av områdeantall. Prøv igjen senere.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<Dictionary<string, int>> GetAreaFacetCountsAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default)
    {
        // Gjenbruker hele tellestien til GetAreaCountsAsync — buffer, opprulling og
        // telling — men med geografien og kartutsnittet fjernet, se FacetFilters.
        //
        // DET ER DET SOM GJØR GJENBRUKEN RIKTIG: uten områdevalg er hasAreaSelection
        // usann i FilterAndComputeCounts, så FilterAreasBySelection hopper over og ALLE
        // områdene beholdes som utdataceller. Det er nettopp det en fasett trenger —
        // tallet for hvert område, ikke bare for de valgte.
        //
        // Uten filtre faller stien tilbake til Area.ObservationCount. Det er trygt her:
        // den kolonnen er målt identisk med en telling fra indekstabellen for alle
        // fylker, i motsetning til ObservationCount på Taxon og Category, som teller fra
        // Observation og ligger opptil 5 % høyere.
        var unsplitFilter = FacetFilters.ForAreaFacet(filter);
        var areaFilter = await SplitCustomAreaAsync(unsplitFilter, cancellationToken);

        // Et oppdelt område blir et områdevalg, og da må nivåene telles hver for seg: med
        // kommunene i samme liste får et delvis dekket fylke totalen for hele fylket.
        if (!ReferenceEquals(areaFilter, unsplitFilter))
        {
            var counts = await CountZoomLevelAsync(1);

            // Havområder og Svalbard er med på begge nivåene og skal bare telles én gang.
            foreach (var (fid, count) in await CountZoomLevelAsync(2))
                counts.TryAdd(fid, count);

            return counts;
        }

        // Begge zoomnivåene i én liste: fylker (1), kommuner (2), og havområder og
        // Svalbard, som ligger på nivå 1 men vises på begge. Ett kall gir hele
        // områdelista i panelet, og bufferoppslaget tåler flere områdetyper samtidig.
        var areas = await SelectAreas(
                _context.Set<Area>().AsNoTracking()
                    .Where(a => a.IsCurrent == true && (
                        a.ZoomLevel == 1 ||
                        a.ZoomLevel == 2 ||
                        a.AreaTypeId == (int)AreaType.OceanArea ||
                        a.AreaTypeId == (int)AreaType.SvalbardBjørnøyaAndJanMayen)),
                includeGeometry: false)
            .ToListAsync(cancellationToken);

        return await CountByFidAsync(areas);

        async Task<Dictionary<string, int>> CountZoomLevelAsync(int zoomLevel) =>
            await CountByFidAsync(
                await LoadAreasForZoomLevel(zoomLevel, areaFilter, cancellationToken, includeGeometry: false));

        async Task<Dictionary<string, int>> CountByFidAsync(List<Area> outputAreas)
        {
            var (filteredAreas, countFor) = await FilterAndComputeCounts(outputAreas, areaFilter, cancellationToken);

            // Gruppert på Fid: samme Fid kan forekomme i flere rader når et område finnes
            // på begge zoomnivåene, og da er tallet det samme — summen er over cellene
            // CountResolver slo opp, ikke over duplikater.
            return filteredAreas
                .GroupBy(a => a.Fid)
                .Select(g => new { Fid = g.Key, Count = g.Sum(countFor) })
                .Where(x => x.Count > 0)
                .ToDictionary(x => x.Fid, x => x.Count);
        }
    }

    /// <summary>
    /// Henter pre-beregnede observasjonsantall for valgte kommuner og aggregerer per forelder-fylke.
    /// Brukes når kommune-filter er aktivt på fylkesnivå — unngår tung observasjonstelling.
    /// </summary>
    private async Task<Dictionary<string, int>> AggregateMunicipalityCountsByCounty(
        string[] municipalityFids, CancellationToken cancellationToken)
    {
        var fidsSet = municipalityFids.ToHashSet();

        var municipalityAreas = await SelectAreas(
                _context.Set<Area>().AsNoTracking().Where(a => a.IsCurrent && fidsSet.Contains(a.Fid)),
                includeGeometry: false)
            .ToListAsync(cancellationToken);

        var visible = _areaCountCache is null
            ? null
            : await CountVisibleInAreasAsync(municipalityAreas, areasAreNarrowed: true, cancellationToken);

        var countsByCounty = new Dictionary<string, int>();

        foreach (var m in municipalityAreas)
        {
            var countyFid = m.ParentFid ?? _areaHierarchy.GetCountyFid(m.Fid);
            if (countyFid == null) continue;

            countsByCounty.TryGetValue(countyFid, out var current);
            countsByCounty[countyFid] = current + (visible is null ? m.ObservationCount ?? 0 : CountFromCells(visible, m));
        }

        return countsByCounty;
    }

    /// <summary>
    /// Beregner filtrerte observasjonsantall per område via ObservationEntityIndex.
    /// Bruker denormaliserte kolonner (TaxonGroupId, CategoryId, etc.) direkte på indekstabellen
    /// for å unngå tung subquery mot Observation-tabellen.
    /// Faller tilbake til subquery for filtre som ikke er denormalisert (atferd, prosjekt, etc.).
    /// </summary>
    private async Task<Dictionary<(int entityTypeId, int entityId), int>> ComputeFilteredAreaCounts(
        List<Area> areas, LocationSearchFilterDto filter, bool areasAreNarrowed, CancellationToken cancellationToken)
    {
        // Når id-lista sendes, er den en egen liste kombinert med typefilteret med AND,
        // ikke et eksakt parsett. Det er bevisst, og det er målt — ikke skriv om til en
        // OR per områdetype.
        //
        // Formelt er dette et kryssprodukt: er Svalbard 2101 med i utvalget,
        // treffer predikatet også (kommune, 2101). To grunner til at det er
        // ufarlig:
        //
        // 1. Det kan ikke gi galt svar. CountResolver slår bare opp par som
        //    faktisk ligger i filteredAreas, og grupperingen på
        //    (EntityTypeId, EntityId) gjør at et bredere predikat kan legge til
        //    nøkler — aldri endre en eksisterende.
        // 2. Det oppstår ingen ekstra celler heller. Bare områdetype 1, 2, 4 og
        //    6 når hit (3 og 5 har ZoomLevel 0), og ingen Fid finnes i to av dem.
        //    Fylke er tosifret, kommune firesifret, Svalbard i den reserverte
        //    2100-blokken. Målt til null kollisjoner på begge zoomnivåene.
        //
        // Den eksakte varianten — (EntityTypeId = t AND EntityId IN (…)) OR … —
        // ble prøvd og er 4,4x tregere: 1217 ms mot 279 ms på zoomnivå 2 med 367
        // områder. Columnstore predicate pushdown håndterer ikke disjunksjonen,
        // så OR-en blir et residualt Filter over skannet i stedet for å presses
        // ned i det: 16,5 millioner rader ut av Index Scan mot 1,17 millioner.
        // Å legge det brede predikatet foran som prefilter hjalp ikke — hele
        // uttrykket havner i Filter-operatoren uansett.
        //
        // Det som gjenstår er en latent skjørhet, ikke en feil: får en ny
        // utdatatype et id-område som overlapper en eksisterende, begynner
        // spørringen å aggregere celler ingen har bedt om. Fortsatt riktig svar,
        // bare bortkastet arbeid. Luk det da ved å gi utdatatyper adskilte
        // id-rom, ikke ved å bygge om predikatet.
        var entityTypeIds = areas.Select(a => a.AreaTypeId).Distinct().ToArray();

        var query = _context.Set<ObservationEntityIndex>()
            .Where(idx => entityTypeIds.Contains(idx.EntityTypeId));

        // ID-LISTA SENDES BARE NÅR DEN BETYR NOE
        //
        // Er områdelista ikke innsnevret av et område­valg, er den ALLE områdene for de
        // aktuelle typene — 357 kommuner av 357, 15 fylker av 15. Predikatet
        // «EntityId IN (alle id-ene)» fjerner da ingen rader, og typefilteret alene gir
        // nøyaktig samme resultat.
        //
        // Å sende den likevel er dyrt, og kostnaden ligger ikke i databasen: EF
        // ekspanderer kolleksjonen til én navngitt parameter per id. Målt på zoomnivå 2
        // ga det 400 entityIds-parametere, ~440 totalt og 13 943 tegn spørringstekst —
        // 1969 ms for et kall der SQL Server brukte 1,0 ms på tellingen og 1,7 ms på
        // områdelastingen. Resten gikk med til uttrykkstre, SQL-generering og
        // parameterbinding i EF.
        //
        // Cellene som kommer ekstra ut — områdetyper som ikke vises på dette zoomnivået
        // — leses aldri: CountResolver slår bare opp par som finnes i filteredAreas.
        if (areasAreNarrowed)
        {
            var entityIds = areas
                .Select(a => _areaHierarchy.FidToEntityId(a.Fid))
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .ToArray();

            query = query.Where(idx => entityIds.Contains(idx.EntityId));
        }

        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);
        query = ApplyAttributeFiltersToEntityIndex(query, filter, customAreaLocationIds);

        // Geografiske filtre via ObservationEntityIndex (OR — observasjon i minst ett av områdene)
        var hasMunicipality = filter.MunicipalityIds?.Any() == true;
        var hasCounty = filter.CountyIds?.Any() == true;
        var hasRestricted = filter.RestrictedAreaIds?.Any() == true;
        var hasOcean = filter.OceanAreaIds?.Any() == true;

        if (hasMunicipality || hasCounty || hasRestricted || hasOcean)
        {
            var municipalityIds = _areaHierarchy.FidsToEntityIds(filter.MunicipalityIds);
            var countyIds = _areaHierarchy.FidsToEntityIds(filter.CountyIds);
            var svalbardIds = _areaHierarchy.FilterToExistingAreas(
                countyIds, (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen);
            countyIds = _areaHierarchy.FilterToExistingAreas(
                countyIds, (int)ObservationIndexEntityType.County);
            var restrictedIds = _areaHierarchy.RestrictedAreaFidsToEntityIds(filter.RestrictedAreaIds);
            var oceanIds = _areaHierarchy.FidsToEntityIds(filter.OceanAreaIds);

            if (!AreaCountGeoJoinRules.CanSkipGeoJoin(
                    areas, _areaHierarchy.FidToEntityId,
                    municipalityIds, countyIds, svalbardIds, restrictedIds, oceanIds))
            {
                query = query.Where(idx => _context.Set<ObservationEntityIndex>().Any(geo =>
                    geo.ObservationId == idx.ObservationId && (
                        (geo.EntityTypeId == (int)ObservationIndexEntityType.Municipality && municipalityIds.Contains(geo.EntityId)) ||
                        (geo.EntityTypeId == (int)ObservationIndexEntityType.County && countyIds.Contains(geo.EntityId)) ||
                        (geo.EntityTypeId == (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen && svalbardIds.Contains(geo.EntityId)) ||
                        (geo.EntityTypeId == (int)ObservationIndexEntityType.RestrictedArea && restrictedIds.Contains(geo.EntityId)) ||
                        (geo.EntityTypeId == (int)ObservationIndexEntityType.OceanArea && oceanIds.Contains(geo.EntityId))
                    )));
            }
        }

        // Matrikkelenheter og historiske områder uten andre områder. Sammen med områder
        // telles de i FilterAndComputeCountsWithLocationBasedAreas.
        var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
        if (locationSelection != null)
        {
            query = locationSelection.Apply(_context, query);
        }

        if (NeedsRecompileWithLocationBasedAreas(filter))
        {
            query = query.TagWith(QueryHintInterceptor.RecompileTag);
        }

        // BETINGELSEN ER SMAL MED VILJE — Å TVINGE ALLTID ER PRØVD OG FORKASTET
        //
        // IX_OEI_AreaListView ble dekkende for listevisningen (se ArtskartDbContext), og dekker
        // dermed også denne tellingen. Da kan optimizeren velge den framfor columnstore: målt
        // 26.11.2026, reise:marin AreaCounts 5 → 104 ms. Den har avgrenset område men ingen
        // periode, så betingelsen under fyrer ikke for den.
        //
        // Det ble forsøkt løst ved å tvinge columnstore uansett filter. Full suite 26.11.2026:
        // 1 702 regresjoner mot 85 forbedringer. LocationCount 2,54×, AreaCounts 1,99×,
        // ObservationImages 1,83× med NULL forbedringer, Observation 1,70×. Verste enkeltcase
        // historisk:tung+kategori:tung Locations/oslo 2 581 → 14 239 ms.
        //
        // Med betingelsen som den står: LocationCount 1,10× og AreaCounts 1,07×. Altså er den
        // smale betingelsen klart best, og reise:marin-tilfellet er prisen vi tar.
        var counts = await WithColumnstoreHintAsync(query, areasAreNarrowed && HasPeriodRange(filter), q => q
            .GroupBy(idx => new { idx.EntityTypeId, idx.EntityId })
            .Select(g => new { g.Key.EntityTypeId, g.Key.EntityId, Count = g.Count() })
            .ToListAsync(cancellationToken));

        return counts.ToDictionary(x => (x.EntityTypeId, x.EntityId), x => x.Count);
    }

    /// <summary>
    /// Fasett-tall for én dimensjon, aggregert live: antall observasjoner per bøtte,
    /// med filteret anvendt MINUS dimensjonens egen gruppe.
    ///
    /// Dette er fall-through-en når fasett-bufferen ikke dekker filteret, altså ved to
    /// eller flere andre aktive dimensjoner, katalognummer, matrikkelenheter eller
    /// takson under ordensnivå. At det er de SELEKTIVE filtrene som havner her, er
    /// grunnen til at det går an: målt 130-250 ms ved to eller flere filtre, mot
    /// 3,5-7,5 s for de brede filtrene bufferen tar.
    ///
    /// COUNT(DISTINCT ObservationId) ER NØDVENDIG
    /// Indekstabellen har én rad per (observasjon, områdetype), i snitt ~2,2 per
    /// observasjon. COUNT(*) ville gitt for høye tall, og det finnes ingen kanonisk rad
    /// å forankre på: fylkesraden dekker 56 677 364 av 61 052 216 observasjoner.
    ///
    /// NULL-BØTTA UTELATES, som i bufferen. Et filter peker alltid ut konkrete verdier,
    /// så «uten kategori» kan ikke velges — og tallene må stemme mellom de to stiene.
    /// </summary>
    public async Task<Dictionary<int, int>> AggregateFacetCountsAsync(
        ResolvedFacetFilter filter, FacetDimension facet, FilterMask.Selection mask,
        CancellationToken cancellationToken = default)
    {
        var query = FacetBaseQuery(filter, facet.DimensionId, mask);

        List<FacetBucketCount> rows = facet.DimensionId switch
        {
            FacetDimensionIds.TaxonGroup => await query
                .GroupBy(idx => idx.TaxonGroupId)
                .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
                .ToListAsync(cancellationToken),

            FacetDimensionIds.Category => await AggregateCategoryFacetAsync(query, cancellationToken),

            FacetDimensionIds.Behavior => await query
                .Where(idx => idx.BehaviorId != null)
                .GroupBy(idx => idx.BehaviorId!.Value)
                .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
                .ToListAsync(cancellationToken),

            FacetDimensionIds.BasisOfRecord => await query
                .GroupBy(idx => idx.BasisOfRecordId)
                .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
                .ToListAsync(cancellationToken),

            FacetDimensionIds.Institution => await query
                .Where(idx => idx.InstitutionOrgId != null)
                .GroupBy(idx => idx.InstitutionOrgId!.Value)
                .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
                .ToListAsync(cancellationToken),

            FacetDimensionIds.RegistrationStatus => await query
                .GroupBy(idx => idx.RegistrationStatusId)
                .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
                .ToListAsync(cancellationToken),

            // Registeret slipper bare de seks gjennom, og det sjekkes ved oppstart. Er
            // vi her, er registeret utvidet uten at denne ble det.
            _ => throw new NotSupportedException(
                $"Fasetten «{facet.Key}» peker på dimensjon {facet.DimensionId}, som ikke har " +
                "en grupperingsgren i AggregateFacetCountsAsync."),
        };

        return rows.ToDictionary(r => r.BucketId, r => r.Count);
    }

    /// <summary>
    /// Antall observasjoner for filteret med ett bool-alternativ satt. Fall-through for
    /// maskefasettene, og samme grunnlag som <see cref="AggregateFacetCountsAsync"/>.
    /// </summary>
    public async Task<int> AggregateFacetTotalAsync(
        ResolvedFacetFilter filter, FilterMask.Selection mask,
        CancellationToken cancellationToken = default)
    {
        var query = FacetBaseQuery(filter, excludeDimensionId: null, mask);

        return await query
            .Select(idx => idx.ObservationId)
            .Distinct()
            .CountAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, int>> AggregateYearCountsAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default)
    {
        var rows = await StatisticsBaseQuery(filter)
            .Where(idx => idx.DateTimeCollected != null)
            .GroupBy(idx => idx.DateTimeCollected!.Value.Year)
            .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.ObservationId).Distinct().Count()))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.BucketId, r => r.Count);
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, int>> AggregateSpeciesPerInstitutionAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default)
    {
        var rows = await StatisticsBaseQuery(filter)
            .Where(idx => idx.InstitutionOrgId != null && idx.SpeciesTaxonId != null)
            .GroupBy(idx => idx.InstitutionOrgId!.Value)
            .Select(g => new FacetBucketCount(g.Key, g.Select(x => x.SpeciesTaxonId).Distinct().Count()))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.BucketId, r => r.Count);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SpeciesCategoryCount>> AggregateSpeciesCountsAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default)
    {
        var legacyAlienIds = _alienSpeciesCategories.Categories.Keys.ToArray();
        var rows = await StatisticsBaseQuery(filter)
            .Where(idx => idx.SpeciesTaxonId != null)
            .GroupBy(idx => new
            {
                TaxonId = idx.SpeciesTaxonId!.Value,
                CategoryId = idx.CategoryId.HasValue && legacyAlienIds.Contains(idx.CategoryId.Value) ? null : idx.CategoryId
            })
            .Select(g => new { g.Key.TaxonId, g.Key.CategoryId, Count = g.Select(x => x.ObservationId).Distinct().Count() })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new SpeciesCategoryCount(r.TaxonId, r.CategoryId, r.Count)).ToList();
    }

    public async Task<Dictionary<int, int>> GetSpeciesAlienCategoryIdsAsync(
        ResolvedFacetFilter filter, int[] taxonIds, CancellationToken cancellationToken = default)
    {
        if (taxonIds.Length == 0) return [];

        var rows = await StatisticsBaseQuery(filter)
            .Where(idx => idx.AlienSpeciesCategoryId > 0 && idx.SpeciesTaxonId.HasValue &&
                taxonIds.Contains(idx.SpeciesTaxonId.Value))
            .GroupBy(idx => new { TaxonId = idx.SpeciesTaxonId!.Value, CategoryId = idx.AlienSpeciesCategoryId!.Value })
            .Select(g => new { g.Key.TaxonId, g.Key.CategoryId, Count = g.Select(x => x.ObservationId).Distinct().Count() })
            .ToListAsync(cancellationToken);

        return rows.GroupBy(r => r.TaxonId).ToDictionary(
            g => g.Key, g => g.OrderByDescending(r => r.Count).ThenBy(r => r.CategoryId).First().CategoryId);
    }

    private Task<List<FacetBucketCount>> AggregateCategoryFacetAsync(
        IQueryable<ObservationEntityIndex> query, CancellationToken cancellationToken)
    {
        var legacyAlienIds = _alienSpeciesCategories.Categories.Keys.ToArray();
        var categories = query
            .Where(idx => idx.CategoryId.HasValue && !legacyAlienIds.Contains(idx.CategoryId.Value))
            .Select(idx => new { idx.ObservationId, CategoryId = idx.CategoryId!.Value })
            .Concat(query.Where(idx => idx.AlienSpeciesCategoryId > 0)
                .Select(idx => new { idx.ObservationId, CategoryId = idx.AlienSpeciesCategoryId!.Value }));

        return categories.GroupBy(row => row.CategoryId)
            .Select(g => new FacetBucketCount(g.Key, g.Select(row => row.ObservationId).Distinct().Count()))
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<int, int>> AggregateAlienSpeciesCategoryCountsAsync(
        ResolvedFacetFilter filter, FilterMask.Selection mask, CancellationToken cancellationToken = default)
    {
        var rows = await FacetBaseQuery(filter, FacetDimensionIds.Category, mask)
            .Where(idx => idx.AlienSpeciesCategoryId > 0)
            .GroupBy(idx => idx.AlienSpeciesCategoryId!.Value)
            .Select(g => new FacetBucketCount(g.Key, g.Select(idx => idx.ObservationId).Distinct().Count()))
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.BucketId, row => row.Count);
    }

    /// <summary>Radene statistikken teller: hele filteret, uten at noen dimensjon utelates.</summary>
    private IQueryable<ObservationEntityIndex> StatisticsBaseQuery(ResolvedFacetFilter filter) =>
        FacetBaseQuery(filter, excludeDimensionId: null, FilterMask.Select(filter.Filter));

    /// <inheritdoc />
    public async Task<Dictionary<int, SpeciesNames>> GetSpeciesNamesAsync(
        IReadOnlyCollection<int> taxonIds, CancellationToken cancellationToken = default)
    {
        if (taxonIds.Count == 0) return [];

        var ids = taxonIds.ToArray();
        var rows = await _context.Set<Taxon>().AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.ValidScientificName, t.ValidScientificNameAuthorship, t.PreferredPopularName })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            r => r.Id,
            r => new SpeciesNames(r.ValidScientificName, r.ValidScientificNameAuthorship, r.PreferredPopularName));
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, int>> GetTaxonNameRanksAsync(
        StatisticsSpeciesSortColumn column, CancellationToken cancellationToken = default)
    {
        var taxa = _context.Set<Taxon>().AsNoTracking();
        var names = column switch
        {
            StatisticsSpeciesSortColumn.PopularName => taxa.Select(t => new { t.Id, Name = t.PreferredPopularName }),
            StatisticsSpeciesSortColumn.ScientificName => taxa.Select(t => new
            {
                t.Id, Name = (string?)t.ValidScientificName!.Replace("<i>", "").Replace("</i>", ""),
            }),
            StatisticsSpeciesSortColumn.Author => taxa.Select(t => new
            {
                t.Id, Name = (string?)t.ValidScientificNameAuthorship!.Replace("(", ""),
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(column), column, "Kolonnen er ikke et navn."),
        };

        var ranks = new Dictionary<int, int>();
        string? previous = null;
        var rank = 0;
        var sorted = names.Where(t => t.Name != null && t.Name != "").OrderBy(t => t.Name).ThenBy(t => t.Id);
        await foreach (var taxon in sorted.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            if (taxon.Name != previous) rank++;
            previous = taxon.Name;
            ranks[taxon.Id] = rank;
        }

        return ranks;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FacetCombination>> AggregateFacetCombinationsAsync(
        ResolvedFacetFilter filter, IReadOnlyList<FacetDimension> facets, byte bits, FilterMask.Selection mask,
        CancellationToken cancellationToken = default)
    {
        var columns = facets.Select(FacetColumn)
            .Concat(FacetBitColumns.Where(c => (bits & c.Bit) != 0).Select(c => c.Column));
        var hasCategory = facets.Any(f => f.DimensionId == FacetDimensionIds.Category);
        if (hasCategory)
            columns = columns.Append(nameof(FacetKey.AlienSpeciesCategoryId));

        // RECOMPILE gir en plan for akkurat dette filteret. Kompileringen er billig mot
        // tellingen, og en gjenbrukt plan kunne fått feil minnemengde.
        var rows = await FacetBaseQuery(filter, excludeDimensionId: null, mask)
            .TagWith(QueryHintInterceptor.RecompileTag)
            .TagWith(QueryHintInterceptor.FacetCombinationsTag)
            .GroupBy(FacetKeySelector(columns))
            .Select(g => new { g.Key, Count = g.Select(x => x.ObservationId).Distinct().Count() })
            .ToListAsync(cancellationToken);

        var legacyAlienIds = hasCategory ? _alienSpeciesCategories.Categories : null;
        return rows
            .Select(r => new FacetCombination(
                facets.Select(f =>
                {
                    var value = FacetValue(r.Key, f);
                    return f.DimensionId == FacetDimensionIds.Category &&
                           value is int categoryId && legacyAlienIds!.ContainsKey(categoryId) ? null : value;
                }).ToArray(),
                FacetMask(r.Key), r.Count, r.Key.AlienSpeciesCategoryId > 0 ? r.Key.AlienSpeciesCategoryId : null))
            .ToList();
    }

    /// <summary>
    /// Feltene den samlede tellingen kan gruppere på, med samme navn som i
    /// <see cref="ObservationEntityIndex"/>. Felt som ikke er med i spørringen, er null.
    /// </summary>
    private sealed class FacetKey
    {
        public int? TaxonGroupId { get; set; }
        public int? CategoryId { get; set; }
        public int? AlienSpeciesCategoryId { get; set; }
        public byte? BehaviorId { get; set; }
        public int? BasisOfRecordId { get; set; }
        public int? InstitutionOrgId { get; set; }
        public byte? RegistrationStatusId { get; set; }
        public bool? ChangedByAnnotation { get; set; }
        public bool? Sensitive { get; set; }
        public bool? UncertainIdentification { get; set; }
        public bool? Introduced { get; set; }
        public bool? HasMediaFiles { get; set; }
    }

    private static readonly (byte Bit, string Column)[] FacetBitColumns =
    [
        (FilterMask.ChangedByAnnotation, nameof(FacetKey.ChangedByAnnotation)),
        (FilterMask.Sensitive, nameof(FacetKey.Sensitive)),
        (FilterMask.UncertainIdentification, nameof(FacetKey.UncertainIdentification)),
        (FilterMask.Introduced, nameof(FacetKey.Introduced)),
        (FilterMask.HasMediaFiles, nameof(FacetKey.HasMediaFiles)),
    ];

    private static string FacetColumn(FacetDimension facet) => facet.DimensionId switch
    {
        FacetDimensionIds.TaxonGroup => nameof(FacetKey.TaxonGroupId),
        FacetDimensionIds.Category => nameof(FacetKey.CategoryId),
        FacetDimensionIds.Behavior => nameof(FacetKey.BehaviorId),
        FacetDimensionIds.BasisOfRecord => nameof(FacetKey.BasisOfRecordId),
        FacetDimensionIds.Institution => nameof(FacetKey.InstitutionOrgId),
        FacetDimensionIds.RegistrationStatus => nameof(FacetKey.RegistrationStatusId),
        _ => throw new NotSupportedException(
            $"Fasetten «{facet.Key}» peker på dimensjon {facet.DimensionId}, som mangler i FacetColumn."),
    };

    private static int? FacetValue(FacetKey key, FacetDimension facet) => facet.DimensionId switch
    {
        FacetDimensionIds.TaxonGroup => key.TaxonGroupId,
        FacetDimensionIds.Category => key.CategoryId,
        FacetDimensionIds.Behavior => key.BehaviorId,
        FacetDimensionIds.BasisOfRecord => key.BasisOfRecordId,
        FacetDimensionIds.Institution => key.InstitutionOrgId,
        FacetDimensionIds.RegistrationStatus => key.RegistrationStatusId,
        _ => throw new NotSupportedException(
            $"Fasetten «{facet.Key}» peker på dimensjon {facet.DimensionId}, som mangler i FacetValue."),
    };

    private static byte FacetMask(FacetKey key)
    {
        byte mask = 0;
        if (key.ChangedByAnnotation == true) mask |= FilterMask.ChangedByAnnotation;
        if (key.Sensitive == true) mask |= FilterMask.Sensitive;
        if (key.UncertainIdentification == true) mask |= FilterMask.UncertainIdentification;
        if (key.Introduced == true) mask |= FilterMask.Introduced;
        if (key.HasMediaFiles == true) mask |= FilterMask.HasMediaFiles;
        return mask;
    }

    /// <summary>
    /// Nøkkelen med bare de oppgitte feltene. Den bygges som uttrykk, så feltene vi ikke
    /// trenger, hverken leses eller tar plass når duplikatene fjernes.
    /// </summary>
    private static Expression<Func<ObservationEntityIndex, FacetKey>> FacetKeySelector(IEnumerable<string> columns)
    {
        var row = Expression.Parameter(typeof(ObservationEntityIndex), "idx");
        var bindings = columns.Select(column =>
        {
            var target = typeof(FacetKey).GetProperty(column)!;
            Expression value = Expression.Property(row, column);
            if (value.Type != target.PropertyType) value = Expression.Convert(value, target.PropertyType);
            return Expression.Bind(target, value);
        });

        return Expression.Lambda<Func<ObservationEntityIndex, FacetKey>>(
            Expression.MemberInit(Expression.New(typeof(FacetKey)), bindings), row);
    }

    /// <summary>
    /// Radene fasett-tellingene aggregerer over: indekstabellen med områdefilteret og
    /// attributtfiltrene anvendt, men uten fasettens egen dimensjon.
    ///
    /// Det er IKKE forankret på noen områdetype. Uten et områdefilter skal alle rader
    /// være med, og COUNT(DISTINCT ObservationId) hos kalleren rydder opp i at en
    /// observasjon har flere områderader.
    ///
    /// Kartutsnittet er med vilje ikke med: fasett-tallene følger filteret, ikke hva
    /// som er synlig på skjermen. Se semantikken i FacetCountCacheDimensions.
    /// </summary>
    private IQueryable<ObservationEntityIndex> FacetBaseQuery(
        ResolvedFacetFilter resolved, byte? excludeDimensionId, FilterMask.Selection mask)
    {
        var filter = resolved.Filter;
        var areaIds = ResolveAreaFilterIds(filter, envelope: null);

        var query = _context.Set<ObservationEntityIndex>().AsNoTracking();

        if (FacetNeedsRecompile(filter, mask))
        {
            query = query.TagWith(QueryHintInterceptor.RecompileTag);
        }

        var locationSelection = resolved.ListedLocationIds == null && resolved.HistoricalAreaIds == null
            ? null
            : new LocationSelection(resolved.ListedLocationIds, resolved.HistoricalAreaIds);

        query = ApplyAreaFilterToEntityIndex(query, areaIds, locationSelection);

        return ApplyAttributeFiltersToEntityIndex(
            query, filter, resolved.CustomAreaLocationIds, excludeDimensionId, mask);
    }

    /// <summary>Én bøtte med sitt antall. Navngitt fordi EF ikke projiserer til tupler.</summary>
    private readonly record struct FacetBucketCount(int BucketId, int Count);

    /// <summary>
    /// De fem bool-filtrene, anvendt fra maskeutvalget framfor fra filteret direkte.
    ///
    /// Bitene og semantikken er <see cref="FilterMask"/> sine, de samme bufferen
    /// bygges og leses med. Står predikatene her, kan aggregeringen og bufferen ikke
    /// bli uenige om hva «uten bilde» betyr.
    /// </summary>
    private static IQueryable<ObservationEntityIndex> ApplyMaskToEntityIndex(
        IQueryable<ObservationEntityIndex> query, FilterMask.Selection mask)
    {
        if (!mask.IsActive) return query;

        if ((mask.Care & FilterMask.HasMediaFiles) != 0)
        {
            var want = (mask.Want & FilterMask.HasMediaFiles) != 0;
            query = query.Where(idx => idx.HasMediaFiles == want);
        }

        if ((mask.Care & FilterMask.ChangedByAnnotation) != 0)
        {
            var want = (mask.Want & FilterMask.ChangedByAnnotation) != 0;
            query = query.Where(idx => idx.ChangedByAnnotation == want);
        }

        if ((mask.Care & FilterMask.Sensitive) != 0)
        {
            var want = (mask.Want & FilterMask.Sensitive) != 0;
            query = query.Where(idx => idx.Sensitive == want);
        }

        if ((mask.Care & FilterMask.UncertainIdentification) != 0)
        {
            var want = (mask.Want & FilterMask.UncertainIdentification) != 0;
            query = query.Where(idx => idx.UncertainIdentification == want);
        }

        if ((mask.Care & FilterMask.Introduced) != 0)
        {
            var want = (mask.Want & FilterMask.Introduced) != 0;
            query = query.Where(idx => idx.Introduced == want);
        }

        return query;
    }

    /// <summary>
    /// Attributtfiltrene på indekstabellen — alt som ikke er geografi, pluss det
    /// egendefinerte området, som AND-es på samme måte.
    ///
    /// Trukket ut fordi flere stier trenger dem: <c>ComputeFilteredAreaCounts</c>,
    /// som ankrer på utdatacellen, <c>ComputeRolledUpAreaCounts</c>, som
    /// ankrer på kommuneraden og ruller opp, og fasett-tellingene. Hadde de hatt hver
    /// sin kopi, ville et nytt filter lagt til ett sted gitt stille forskjellige tall.
    /// </summary>
    /// <param name="query">Radene som skal filtreres.</param>
    /// <param name="filter">Filteret slik det kom inn.</param>
    /// <param name="customAreaLocationIds">
    /// Lokasjonene i et egendefinert område som ikke er delt opp, slått opp på forhånd.
    /// </param>
    /// <param name="excludeDimensionId">
    /// Dimensjonen som IKKE skal filtreres på, oppgitt som id fra
    /// <c>AreaCountCacheDimensions</c>. Brukes av fasett-tellingene: tallet ved et valg
    /// svarer på «hva får du hvis du velger denne», så brukerens valg i samme gruppe
    /// skal ikke begrense. Artskart 2 gjorde det samme, men i frontend
    /// (<c>countFilter[node.id] = []</c>); her gjøres det serverside, så det er ett
    /// sted å ta feil.
    /// </param>
    /// <param name="maskOverride">
    /// Når satt, erstatter denne de fem bool-filtrene i <paramref name="filter"/>.
    /// Fasett-tallet for «uten bilde» må regnes med den biten AV selv om brukeren har
    /// valgt «med bilde», og <see cref="FilterMask.WithBit"/> har allerede gjort det
    /// valget. Uten dette ville bool-fasettene svart 0 på sitt eget motstykke.
    /// </param>
    private IQueryable<ObservationEntityIndex> ApplyAttributeFiltersToEntityIndex(
        IQueryable<ObservationEntityIndex> query,
        IObservationFilter filter,
        int[]? customAreaLocationIds = null,
        byte? excludeDimensionId = null,
        FilterMask.Selection? maskOverride = null)
    {
        query = WhereInCustomArea(query, customAreaLocationIds);

        // Denormaliserte filtre — anvendes direkte på indekstabellen
        if (filter.TaxonGroupIds?.Any() == true && excludeDimensionId != FacetDimensionIds.TaxonGroup)
        {
            var ids = filter.TaxonGroupIds.ToList();
            query = query.Where(idx => ids.Contains(idx.TaxonGroupId));
        }
        if (filter.CategoryIds?.Any() == true && excludeDimensionId != FacetDimensionIds.Category)
        {
            query = ApplyCategoryFilter(query, filter.CategoryIds);
        }
        if (filter.BasisOfRecordIds?.Any() == true && excludeDimensionId != FacetDimensionIds.BasisOfRecord)
        {
            var ids = filter.BasisOfRecordIds.ToList();
            query = query.Where(idx => ids.Contains(idx.BasisOfRecordId));
        }

        if (filter.CoordinatePrecision?.From.HasValue == true)
            query = query.Where(idx => idx.CoordinatePrecisionInMeters >= filter.CoordinatePrecision.From.Value);

        if (filter.CoordinatePrecision?.To.HasValue == true)
            query = query.Where(idx => idx.CoordinatePrecisionInMeters <= filter.CoordinatePrecision.To.Value);

        if (filter.Period?.From.HasValue == true)
        {
            var fromDate = PeriodBounds.InclusiveLower(filter.Period.From.Value);
            query = query.Where(idx => idx.DateTimeCollected >= fromDate);
        }

        if (filter.Period?.To.HasValue == true)
        {
            // Eksklusiv øvre grense, se PeriodBounds: datetime2 har brøkdeler av
            // et sekund, og <= 23:59:59 utelot dem.
            var beforeDate = PeriodBounds.ExclusiveUpper(filter.Period.To.Value);
            query = query.Where(idx => idx.DateTimeCollected < beforeDate);
        }

        if (filter.Period?.Months?.Any() == true)
        {
            // MonthCollected, ikke DATEPART(month, DateTimeCollected).
            //
            // Funksjonen på kolonnen er ikke sargbar: columnstore måtte levere
            // alle 133 mill. rader ut av scanningen og beregne den per rad før
            // filteret slo til. Målt på Oslo-utsnittet 4271 ms mot 1550 for et
            // sargbart intervall, enda månedsfilteret slipper gjennom færre
            // rader. Kolonnen gir samme svar - verifisert 22 688 357 treff for
            // sommermånedene med begge formene.
            //
            // Samme tinyint-vakt som de andre stiene: C# caster unchecked, så
            // (byte)268 ville blitt 12.
            var months = filter.Period.Months
                .Where(m => m is >= 1 and <= 12)
                .Select(m => (byte)m)
                .Distinct()
                .ToList();

            query = months.Count == 0
                ? query.Where(idx => false)
                : query.Where(idx => idx.MonthCollected.HasValue && months.Contains(idx.MonthCollected.Value));
        }

        if (filter.RegistrationStatusId.HasValue && excludeDimensionId != FacetDimensionIds.RegistrationStatus)
        {
            var statusId = (byte)filter.RegistrationStatusId.Value;
            query = query.Where(idx => idx.RegistrationStatusId == statusId);
        }

        // Bool-filtrene — denormaliserte kolonner i columnstore. Semi-joinen mot
        // ObservationTags kostet 759-1000 ms på negasjonen; kolonnene skannes med
        // resten av filteret i batch mode.
        //
        // Alle fem går gjennom maskeutvalget, også uten overstyring: da leses det ut
        // av filteret og gir nøyaktig de samme predikatene som før. Formen er valgt
        // slik at bool-semantikken står ETT sted, og ikke kan bli ulik mellom
        // fasettveien og resten.
        //
        // Skjulte funn leses også fra masken, som kan overstyre filteret. ApplyHiddenFilter
        // beholdes fordi den skriver verdien som en konstant i SQL-en.
        var mask = maskOverride ?? FilterMask.Select(filter);
        query = ApplyMaskToEntityIndex(query, mask);
        query = ObservationQueryBuilder.ApplyHiddenFilter(query, HiddenObservationsIn(mask));

        if (filter.TaxonIds?.Any() == true && !filter.IncludeDescendantTaxa)
        {
            // Uten underliggende taksa: indekstabellen har ingen kolonne for observasjonens
            // eget takson, så det slås opp i Observation.
            var taxonIds = filter.TaxonIds;
            query = query.Where(idx => _context.Set<Observation>()
                .Any(o => o.Id == idx.ObservationId && taxonIds.Contains(o.TaxonId)));
        }
        else if (filter.TaxonIds?.Any() == true)
        {
            // TaxonIds — bruker denormaliserte rangnivå-kolonner (Order/Family/Genus/Species).
            // Høyere rangnivå (Class+) konverteres til nærmeste denormaliserte nivå via minne-oppslag.
            query = ApplyTaxonFilterToEntityIndex(query, filter.TaxonIds);
        }

        // Institusjon, samling og atferd — denormaliserte kolonner, alle med i
        // IX_OEI_Columnstore. Alle tre er lavselektive (54, 1 908 og 6 distinkte
        // verdier), så kostnaden ligger i aggregeringen, ikke i å finne radene.
        //
        // Institusjonsfilteret gikk tidligere via self-join mot EntityTypeId=101-
        // radene. Kolonnen erstatter både den self-joinen og radene, som fjernes
        // i oppryddingssteget.
        if (filter.OrganizationIds?.Any() == true && excludeDimensionId != FacetDimensionIds.Institution)
        {
            var orgIds = filter.OrganizationIds;
            query = query.Where(idx => idx.InstitutionOrgId.HasValue && orgIds.Contains(idx.InstitutionOrgId.Value));
        }

        query = ObservationQueryBuilder.ApplyDatasetFilter(query, filter);

        if (filter.BehaviorIds?.Any() == true && excludeDimensionId != FacetDimensionIds.Behavior)
        {
            // Atferd er tinyint på indekstabellen — bare 6 mulige verdier.
            //
            // Verdiene filtreres til tinyint-området FØR castet. C# caster
            // unchecked som standard, så (byte)257 blir 1: en forespørsel med
            // behaviorIds=[257] ville telt atferd 1 på kartet, mens listevisningen
            // (som sammenligner rå int) korrekt ikke fant noe. Ikke ufiltrert, men
            // stille forskjøvet — samme bugklasse.
            var behaviorIds = filter.BehaviorIds
                .Where(id => id is >= byte.MinValue and <= byte.MaxValue)
                .Select(id => (byte)id)
                .ToList();

            // Alle oppgitte IDer var utenfor tinyint-området. Da finnes det ingen
            // matchende rader — returner tomt, aldri ufiltrert.
            query = behaviorIds.Count == 0
                ? query.Where(idx => false)
                : query.Where(idx => idx.BehaviorId.HasValue && behaviorIds.Contains(idx.BehaviorId.Value));
        }

        // Prosjekt/datasett — semi-join mot ObservationProject (14,5M smale rader).
        // Ikke en kolonne: 745 066 observasjoner har flere enn ett datasett, og en
        // enkelt kolonne ville stille droppet tilknytningen for dem.
        if (filter.ProjectOrgIds?.Any() == true)
        {
            var projectOrgIds = filter.ProjectOrgIds;
            query = query.Where(idx => _context.Set<ObservationProject>()
                .Any(d => d.ObservationId == idx.ObservationId && projectOrgIds.Contains(d.ProjectOrgId)));
        }

        // Katalognummer er allerede løst opp til ObservationId-er av
        // oppslagsendepunktet, så dette blir et seek på klyngeindeksen.
        if (filter.ObservationIds?.Any() == true)
        {
            var observationIds = filter.ObservationIds;
            query = query.Where(idx => observationIds.Contains(idx.ObservationId));
        }

        return query;
    }

    private IQueryable<ObservationEntityIndex> ApplyCategoryFilter(
        IQueryable<ObservationEntityIndex> query,
        int[] categoryIds,
        bool forceAlienSpeciesIndex = false)
    {
        var selectedCategoryIds = categoryIds.Distinct().ToArray();
        var alienSpeciesCategoryIds = selectedCategoryIds
            .Where(_alienSpeciesCategories.Categories.ContainsKey)
            .ToArray();
        var observationCategoryIds = selectedCategoryIds
            .Except(alienSpeciesCategoryIds)
            .ToArray();
        var materializedAlienSpecies = query.Where(idx =>
            idx.AlienSpeciesCategoryId > 0 &&
            alienSpeciesCategoryIds.Contains(idx.AlienSpeciesCategoryId.Value));

        return observationCategoryIds.Length switch
        {
            > 0 when alienSpeciesCategoryIds.Length > 0 =>
                query.Where(idx =>
                        idx.CategoryId.HasValue &&
                        observationCategoryIds.Contains(idx.CategoryId.Value))
                    .Concat(materializedAlienSpecies.Where(idx =>
                        !idx.CategoryId.HasValue ||
                        !observationCategoryIds.Contains(idx.CategoryId.Value))),
            > 0 => query.Where(idx =>
                idx.CategoryId.HasValue &&
                observationCategoryIds.Contains(idx.CategoryId.Value)),
            _ when alienSpeciesCategoryIds.Length > 0 => forceAlienSpeciesIndex
                ? materializedAlienSpecies.TagWith(QueryHintInterceptor.AlienSpeciesLocationsTag)
                : materializedAlienSpecies,
            _ => query.Where(_ => false)
        };
    }

    /// <summary>
    /// Om filteret har en periode med år. Avgrenset til bestemte områder blir den et
    /// intervall i IX_OEI_AreaListView (EntityTypeId, EntityId, DateTimeCollected), og da
    /// leses områdetellingene fra columnstore i stedet. Se QueryHintInterceptor.CountColumnstoreTag.
    ///
    /// MERK at betingelsen er smal med vilje. Å tvinge columnstore uansett filter er målt og
    /// forkastet — se kommentaren i ComputeFilteredAreaCounts.
    /// </summary>
    private static bool HasPeriodRange(IObservationFilter filter) =>
        filter.Period?.From.HasValue == true || filter.Period?.To.HasValue == true;

    /// <summary>
    /// Teller ved å ankre på det FINE nivået og rulle opp, i stedet for å ankre
    /// på utdatacellen og filtrere ned til valget.
    ///
    /// Returnerer null når formen ikke gjelder — da teller
    /// <see cref="ComputeFilteredAreaCounts"/> som før.
    ///
    /// HVORFOR
    /// Ved zoomnivå 1 med kommunefilter er utdatacellen fylket, men valget er en
    /// kommune. Da er geo-semijoinen IKKE overflødig: den fjerner alle
    /// observasjonene i fylket som ligger utenfor den valgte kommunen, og
    /// <see cref="AreaCountGeoJoinRules.CanSkipGeoJoin"/> svarer med rette nei.
    ///
    /// Snur vi spørringen, forsvinner behovet. Ankrer vi på kommuneraden, er
    /// kommunen både det vi filtrerer på og det vi teller — og da gjelder
    /// delmengderegelen, så semijoinen faller bort av seg selv. Fylkestallet
    /// settes sammen etterpå via <c>Area.ParentFid</c>, samme kilde som
    /// <see cref="FilterAreasBySelection"/> bruker for å velge cellene.
    ///
    /// Målt på suitens tregeste gjenværende tilfelle — kommune Farsund med
    /// koordpresisjon, periode og regstatus: 1101 ms med fylkesanker og
    /// semijoin, 297 ms med kommuneanker. Identisk antall, 2 000 239.
    ///
    /// DISTINKT TELLING ER IKKE VALGFRITT
    /// Velges flere kommuner i samme fylke, kan tallene IKKE summeres: 213 302
    /// observasjoner (0,38 %) har kommunerad i mer enn én kommune, fordi
    /// lokasjonen ligger på en kommunegrense. En summering ville telt dem to
    /// ganger i fylkescellen.
    ///
    /// Det er også grunnen til at <see cref="AggregateMunicipalityCountsByCounty"/>
    /// ikke kan gjenbrukes her — den summerer <c>Area.ObservationCount</c> per
    /// kommune og arver problemet. Bare mønsteret er felles, ikke koden.
    /// </summary>
    private async Task<Dictionary<(int entityTypeId, int entityId), int>?> ComputeRolledUpAreaCounts(
        List<Area> areas, LocationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        var plan = AreaCountRollupRules.LagOpprullingsplan(
            areas,
            filter.MunicipalityIds,
            harFylkesvalg: filter.CountyIds?.Length > 0,
            harHavomraadevalg: filter.OceanAreaIds?.Length > 0,
            harVerneomraadevalg: filter.RestrictedAreaIds?.Length > 0,
            _areaHierarchy.FidToEntityId,
            _areaHierarchy.GetCountyFid);

        if (plan is null) return null;

        var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);
        var resultat = new Dictionary<(int entityTypeId, int entityId), int>();

        // Én spørring per utdatafylke. I praksis én: velger man kommuner, er de
        // nesten alltid i samme fylke.
        foreach (var (fylkeEntityId, kommuneEntityIds) in plan)
        {
            var query = ApplyAttributeFiltersToEntityIndex(
                _context.Set<ObservationEntityIndex>()
                    .Where(idx => idx.EntityTypeId == (int)ObservationIndexEntityType.Municipality
                                  && kommuneEntityIds.Contains(idx.EntityId)),
                filter,
                customAreaLocationIds);

            var antall = await WithColumnstoreHintAsync(query, HasPeriodRange(filter), q => q
                .Select(idx => idx.ObservationId)
                .Distinct()
                .CountAsync(cancellationToken));

            if (antall > 0)
                resultat[((int)ObservationIndexEntityType.County, fylkeEntityId)] = antall;
        }

        return resultat;
    }

    /// <summary>
    /// Filtrerer områdelisten basert på valgte fylker, kommuner og havområder.
    /// Alle er områdemarkører på samme nivå og filtreres via Fid-matching.
    /// Bruker AreaHierarchyService for å slå opp forelder-fylke fra kommune-Fid.
    /// </summary>

    /// <summary>
    /// Konverterer TaxonIds til filtrering på nærmeste denormaliserte rangnivå.
    /// Species/Genus/Family/Order bruker direkte kolonnefilter.
    /// Høyere rangnivå (Class+) konverteres til underliggende ordener via minne-oppslag.
    ///
    /// VIKTIG: Metoden må aldri returnere spørringen ufiltrert. Gjør den det, viser
    /// kartet alle observasjoner som om ingen art var valgt — en feil som ser ut som
    /// gyldige data. Taksoner som ikke lar seg mappe til en kolonne faller derfor
    /// tilbake til ObservationTaxonHierarchy, som dekker alle 26 rangnivåer.
    /// </summary>
    private IQueryable<ObservationEntityIndex> ApplyTaxonFilterToEntityIndex(
        IQueryable<ObservationEntityIndex> query, int[] taxonIds)
    {
        // Fjern etterkommere som allerede er dekket av et annet valgt takson. Endrer
        // ikke treffmengden — OR-en under evalueres på én rad — men holder utvalget på
        // ett rangnivå der det er mulig, slik områdebufferen kan svare uten å
        // dobbelttelle. Se TaxonFilterNormalization.
        taxonIds = _taxonHierarchy.RemoveRedundantDescendants(taxonIds)!;

        // Grupper etter hvilken denormalisert kolonne som skal brukes
        var speciesIds = new List<int>();
        var genusIds = new List<int>();
        var familyIds = new List<int>();
        var orderIds = new List<int>();

        // Taksoner som ikke lar seg mappe til en denormalisert kolonne slås opp via
        // ObservationTaxonHierarchy, som har egen kolonne for alle 26 rangnivåer.
        IQueryable<int>? hierarchyObsIds = null;
        void FallBackToHierarchy(int taxonId)
        {
            var sub = GetObservationIdsByTaxonHierarchy(taxonId);
            hierarchyObsIds = hierarchyObsIds == null ? sub : hierarchyObsIds.Union(sub);
        }

        foreach (var taxonId in taxonIds)
        {
            // MERK: De denormaliserte kolonnene i ObservationEntityIndex inneholder kun
            // eksakte rangnivåer (22 art, 19 slekt, 15 familie, 11 orden — eller
            // nærmeste høyere takson når ordenen mangler) — se
            // DerivedTableSql. Mellomnivåer (f.eks. underart 23,
            // underslekt 20, underfamilie 16, underorden 12) ville gitt null treff via
            // kolonnen og må derfor slås opp i ObservationTaxonHierarchy, som har egen
            // kolonne for alle 26 rangnivåer.
            switch (_taxonHierarchy.GetTaxonRankId(taxonId))
            {
                case 22: // Art
                    speciesIds.Add(taxonId);
                    break;
                case 19: // Slekt
                    genusIds.Add(taxonId);
                    break;
                case 15: // Familie
                    familyIds.Add(taxonId);
                    break;
                case 11: // Orden
                    orderIds.Add(taxonId);
                    break;

                case >= 12 and <= 14:
                case >= 16 and <= 18:
                case >= 20 and <= 21:
                case >= 23:
                    FallBackToHierarchy(taxonId);
                    break;

                // Over orden: OrderTaxonId har nærmeste høyere takson når ordenen
                // mangler, så taksonet selv og alt under det ned til orden dekker alle.
                case not null:
                    orderIds.AddRange(_taxonHierarchy.GetTaxonIdsDownToRank(taxonId, 11));
                    break;

                default: // Ukjent taxonId — skal gi tomt resultat, ikke ufiltrert
                    FallBackToHierarchy(taxonId);
                    break;
            }
        }

        // Bygg OR-betingelse over alle kilder som har treff
        var hasSpecies = speciesIds.Count > 0;
        var hasGenus = genusIds.Count > 0;
        var hasFamily = familyIds.Count > 0;
        var hasOrder = orderIds.Count > 0;
        var hasHierarchy = hierarchyObsIds != null;

        // Skal ikke kunne skje — hver taxonId havner i minst én bøtte. Returner
        // tomt framfor ufiltrert, slik at en eventuell feil blir synlig.
        if (!hasSpecies && !hasGenus && !hasFamily && !hasOrder && !hasHierarchy)
            return query.Where(idx => false);

        // Tomme lister, ikke null. EF Core fjerner et Contains over en tom liste helt
        // fra OR-uttrykket — er alle fire tomme, blir hele leddet WHERE 0 = 1, altså
        // tomt resultat og aldri ufiltrert. Det er også grunnen til at vi slipper én
        // gren per kombinasjon: med bare én ikke-tom liste blir SQL-en identisk med den
        // håndskrevne enkeltkilde-grenen som stod her før.
        var distinctSpecies = speciesIds.Distinct().ToList();
        var distinctGenus = genusIds.Distinct().ToList();
        var distinctFamily = familyIds.Distinct().ToList();
        var distinctOrder = orderIds.Distinct().ToList();

        // Kolonnene er denormalisert per observasjon og gjentas på alle indeksradene til
        // samme observasjon, så en OR direkte på radene gir samme treffmengde som et
        // semi-join på ObservationId — men med én gjennomgang av tabellen.
        //
        // Her stod tidligere en UNION av én subspørring per kilde, semi-joinet mot samme
        // tabell. Den planen leste ObservationEntityIndex én gang per kilde PLUSS én gang
        // for ytterspørringen, og deduperte hele ObservationId-mengden underveis: for
        // orden + underart på zoomnivå 2 gikk ~17,6 millioner rader gjennom UNION-en,
        // målt til 9,2 sekunder mot 0,8 for hver av de to kildene alene.
        //
        // OR-en lot seg ikke skrive før fordi lambdaen inneholdt en null-sjekk på den
        // captured IQueryable-en (hierarchy != null), som EF ikke kan oversette. Løsningen
        // er å avgjøre i C# om hierarkileddet skal med, framfor inne i uttrykket.
        if (!hasHierarchy)
            return query.Where(idx =>
                distinctSpecies.Contains(idx.SpeciesTaxonId!.Value) ||
                distinctGenus.Contains(idx.GenusTaxonId!.Value) ||
                distinctFamily.Contains(idx.FamilyTaxonId!.Value) ||
                distinctOrder.Contains(idx.OrderTaxonId!.Value));

        // Lokal kopi: hierarchyObsIds settes av en lokal funksjon over, og må fanges som
        // en ikke-nullbar verdi for at uttrykket skal kunne oversettes.
        var hierarchy = hierarchyObsIds!;
        return query.Where(idx =>
            distinctSpecies.Contains(idx.SpeciesTaxonId!.Value) ||
            distinctGenus.Contains(idx.GenusTaxonId!.Value) ||
            distinctFamily.Contains(idx.FamilyTaxonId!.Value) ||
            distinctOrder.Contains(idx.OrderTaxonId!.Value) ||
            hierarchy.Contains(idx.ObservationId));
    }

    private List<Area> FilterAreasBySelection(List<Area> areas, LocationSearchFilterDto filter)
    {
        var countyFids = new HashSet<string>(filter.CountyIds ?? []);
        var municipalityFids = new HashSet<string>(filter.MunicipalityIds ?? []);
        var oceanAreaFids = new HashSet<string>(filter.OceanAreaIds ?? []);

        if (countyFids.Count == 0 && municipalityFids.Count == 0 && oceanAreaFids.Count == 0)
            return areas;

        // Slå opp forelder-fylke for valgte kommuner
        var derivedCountyFids = new HashSet<string>();
        foreach (var mFid in municipalityFids)
        {
            var parentCounty = _areaHierarchy.GetCountyFid(mFid);
            if (parentCounty != null)
                derivedCountyFids.Add(parentCounty);
        }

        return areas.Where(a =>
            countyFids.Contains(a.Fid) ||
            municipalityFids.Contains(a.Fid) ||
            oceanAreaFids.Contains(a.Fid) ||
            (a.ParentFid != null && countyFids.Contains(a.ParentFid)) ||
            derivedCountyFids.Contains(a.Fid)
        ).ToList();
    }

    /// <summary>
    /// Begrenser observasjoner til et kartutsnitt ved å la Location drive spørringen.
    ///
    /// Skrevet som <c>o.Location.East >= minX</c> blir utsnittet et etterfilter på en
    /// join fra Observation. Da må hele Observation-tabellen skannes uansett hvor lite
    /// utsnittet er — målt til ~3 s både for 122x61 km og for 4x2 km, altså flat kostnad
    /// uten sammenheng med utsnittets størrelse.
    ///
    /// Ved å hente LocationId-ene først treffer vi IX_EastNorth på Location (et lite
    /// sett), og slår deretter opp observasjonene via IX_Observation_LocationId.
    /// </summary>
    /// <summary>
    /// Snevrer observasjonene inn til lokasjoner som er interessante for kallet.
    ///
    /// Innsnevringen til geometri-lokasjoner er ikke en mikrooptimalisering: bare
    /// 73 888 av 5 100 794 lokasjoner har Polygon eller MultiPolygon — 1,4 %.
    ///
    /// Uten den aggregerte polygonstien over ALLE lokasjoner, tok de 5000 med
    /// flest observasjoner, og oppdaget så at bare 159 av dem hadde polygon.
    /// Taket ble altså brukt opp av punktlokasjoner, og hvilke polygoner
    /// brukeren fikk se var bestemt av observasjonstallet til lokasjoner som
    /// ikke har polygon i det hele tatt.
    ///
    /// Målt på Oslo-utsnittet: 5808 ms og 159 polygoner, mot 1004 ms og 5000
    /// når innsnevringen skjer før aggregeringen.
    ///
    /// At grensen skal telle polygoner står i dens egen begrunnelse —
    /// SearchConstants: «geometry is expensive to transfer and render».
    /// </summary>
    /// <summary>
    /// Lokasjonene et kall kan treffe: innenfor kartutsnittet, og eventuelt
    /// bare de som har en geometri å tegne.
    ///
    /// Skilt ut fordi polygonstien trenger dem som ytre tabell i en join, mens
    /// lokasjonssøket bare trenger ID-ene i en subspørring.
    /// </summary>
    private IQueryable<Location> PolygonLocationsForFilter(EnvelopeDto? envelope)
    {
        var locations = _context.Set<Location>().AsQueryable();

        if (envelope != null)
        {
            var minX = (int)envelope.MinX;
            var maxX = (int)envelope.MaxX;
            var minY = (int)envelope.MinY;
            var maxY = (int)envelope.MaxY;

            locations = locations.Where(l => l.East >= minX && l.East <= maxX &&
                                             l.North >= minY && l.North <= maxY);
        }

        {
            // GeometryTypeId, ikke Geometry.GeometryType. Funksjonen måtte
            // kalles per rad — 967 649 ganger for Oslo-utsnittet, for å finne
            // 10 902 — og kostet 776 av 951 ms. Kolonnen er persistert og har
            // typen som ledende indekskolonne, så utsnittssøket rører aldri de
            // 5 024 795 punktlokasjonene: 951 → 37 ms, og hele
            // polygonspørringen 1010 → 92 ms.
            //
            // LINJER ER MED, TROSS NAVNET
            // Endepunktet heter LocationPolygons og DTO-en LocationPolygonDto,
            // men transekter, elvestrekninger og kystlinjer er reelle
            // geografiske utstrekninger på linje med polygonene — ikke
            // usikkerhetsbokser. Det er dessuten flere linjelokasjoner (2 101,
            // med 62 764 observasjoner) enn MultiPolygon-er (750), som alltid
            // har vært med.
            //
            // Uten dem faller de mellom to stoler: punktlaget viser dem som ett
            // punkt et sted på strekningen, siden Locations returnerer
            // Latitude/Longitude fra Location-raden.
            //
            // Navnebyttet har egen task. Det er bedre å hente dem nå med feil
            // navn enn å la dem være usynlige.
            //
            // GeometryCollection (9 lokasjoner) holdes utenfor: en samling kan
            // inneholde hva som helst, og frontend måtte håndtert blandet
            // innhold.
            locations = locations.Where(l =>
                l.GeometryTypeId == LocationGeometryType.Polygon ||
                l.GeometryTypeId == LocationGeometryType.MultiPolygon ||
                l.GeometryTypeId == LocationGeometryType.LineString ||
                l.GeometryTypeId == LocationGeometryType.MultiLineString);
        }

        return locations;
    }

    /// <summary>
    /// Grunnlaget for polygonhentingen.
    ///
    /// TELLER FRA OBSERVATION, IKKE FRA INDEKSTABELLEN
    /// Indekstabellen har 2,2 rader per observasjon (134,7 mill. mot 61,1), så en
    /// telling der må deduplisere med COUNT(DISTINCT ObservationId). Observation
    /// har allerede LocationId og alle listevisningsfiltrene denormalisert: én
    /// rad per observasjon, COUNT(*), ingen deduplisering. Målt over Standard-
    /// nivået ga byttet 1029 s mot 457 s for dette endepunktet.
    ///
    /// GetLocationsAsync gjør det MOTSATTE og teller fra indekstabellen. Det er
    /// ikke et etterslep: der henter vi opptil MaxLocationResults rader, og da
    /// veier columnstore-fordelen i batch mode tyngre enn dedupliseringen
    /// koster. Samme bytte prøvd der gjorde 196 s til 488 s. Polygonstien henter
    /// langt færre rader (MaxPolygonResults), så avveiningen faller motsatt vei.
    ///
    /// Filterdekningen er verifisert identisk — ApplyCommonFilters dekker hvert
    /// felt ApplyListViewFiltersToEntityIndex dekker, pluss områdefiltrene.
    ///
    /// Stien tar med 186 observasjoner fordelt på 16 lokasjoner som ikke finnes
    /// i indekstabellen. Årsaken er undersøkt: 722 048 observasjoner mangler der
    /// fordi lokasjonen deres ikke har rader i LocationAreas, men 721 862 av dem
    /// ligger på koordinat (0,0) og kan aldri treffe et kartutsnitt. De 186
    /// øvrige har ekte posisjon — de fleste på russergrensa i Pasvik, akkurat
    /// utenfor de norske områdepolygonene.
    ///
    /// BARE POLYGONSTIEN, OG BARE SOM TILBAKEFALL
    /// Polygonsøket svarer fra PolygonLocationStore. Denne spørringen brukes i de
    /// ~37 sekundene minnelageret bygges ved oppstart, og dersom byggingen feiler.
    /// Lokasjonssøket har sin egen sti mot indekstabellen (GetLocationsAsync).
    ///
    /// Ingen tagg og intet planhint: i et vindu på titalls sekunder er «aldri
    /// katastrofal» verdt mer enn «rask i snitt», og den uhintede planen er
    /// nettopp det. Se QueryHintInterceptor.
    /// </summary>
    private IQueryable<Observation> BuildPolygonLocationsQuery(
        LocationSearchFilterDto filter, AreaFilterIds areaIds, LocationSelection? locationSelection, int[]? customAreaLocationIds)
    {
        // Drives FRA Location. Kandidatsettet er de 1,5 % av lokasjonene som ikke
        // er punkt — 10 902 for Oslo-utsnittet mot 967 649 totalt.
        var polygonQuery = PolygonLocationsForFilter(filter.Envelope)
            .Join(_context.Set<Observation>(),
                l => (int?)l.Id, o => o.LocationId, (l, o) => o)
            .AsNoTracking();

        return ApplyCommonFilters(polygonQuery, filter, locationSelection, customAreaLocationIds, areaIds);
    }

    private async Task<List<(int LocationId, int ObservationCount)>> AggregateLocationObservations(
        IQueryable<Observation> query, int maxResults, CancellationToken cancellationToken)
    {
        // ThenBy(LocationId) er det som gjør Take deterministisk. Sortering på
        // antall alene holder ikke: for Oslo-utsnittet uten filtre ligger
        // grenseverdien ved TOP 100 000 på to observasjoner, og 42 308 lokasjoner
        // har nøyaktig to. Kuttet går altså midt i en gruppe med like verdier, og
        // hvilke som kom med var opp til planen — samme utsnitt kunne gi ulike
        // svar mellom kall. LocationId er unik, så sorteringen blir total.
        var results = await query
            .Where(o => o.LocationId != null)
            .GroupBy(o => o.LocationId!.Value)
            .Select(g => new { LocationId = g.Key, ObservationCount = g.Count() })
            .OrderByDescending(x => x.ObservationCount)
            .ThenBy(x => x.LocationId)
            .Take(maxResults)
            .ToListAsync(cancellationToken);

        return results.Select(x => (x.LocationId, x.ObservationCount)).ToList();
    }

    /// <summary>
    /// Henter polygon-geometrier fra Location-tabellen for observasjoner som matcher filteret.
    /// Rektangulære polygoner (nøyaktig 5 punkter i ytre ring = rutenett-firkanter) filtreres bort,
    /// unntatt maskeringsruter for sensitive funn: der er ruta selve posisjonen, og midtpunktet
    /// alene ville sett ut som en eksakt posisjon.
    /// </summary>
    public async Task<IEnumerable<LocationPolygonDto>> GetLocationPolygonsAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default)
    {
        try
        {
            filter = await SplitCustomAreaAsync(filter ?? new LocationSearchFilterDto(), cancellationToken);

            // Samme luking som lokasjonssøket: når ingen av de valgte områdene
            // kan nå kartutsnittet, finnes det ingen polygoner å hente heller.
            var areaIds = ResolveAreaFilterIds(filter, filter.Envelope);
            var locationSelection = await ResolveLocationsAsync(filter, cancellationToken);
            if (areaIds.IsEmptied && locationSelection == null)
            {
                _logger.LogDebug(
                    "Ingen av de valgte områdene overlapper kartutsnittet. Returnerer tomt uten å spørre databasen.");
                return [];
            }
            var customAreaLocationIds = await ResolveCustomAreaLocationIdsAsync(filter, cancellationToken);

            var polygonMaxResults = filter.MaxResults > 0
                ? Math.Min(filter.MaxResults, SearchConstants.MaxPolygonResults)
                : SearchConstants.DefaultMaxPolygons;

            // MINNELAGERET FØRST — det svarer på ALLE filterkombinasjoner.
            //
            // Bufferen under dekker bare null eller ett filter, fordi den
            // lagrer marginaler. Minnelageret skanner observasjonene direkte og
            // har ikke den begrensningen; målt i Full-kjøringen gikk 152 av 266
            // sekunder til nettopp de kombinasjonene bufferen måtte gi opp.
            //
            // Returnerer null til datasettet er ferdig bygget, og da går alt
            // som før.
            if (_polygonStore is not null)
            {
                var fraMinnet = _polygonStore.TryQuery(
                    filter, polygonMaxResults, LocationSetOf(locationSelection?.CadastralLocationIds), LocationSetOf(customAreaLocationIds));
                if (fraMinnet is not null)
                {
                    _logger.LogDebug("Polygonsøket besvart fra minnet med {Count} polygoner.", fraMinnet.Count);
                    return fraMinnet;
                }
            }

            // NÅDDE VI HIT, ER MINNELAGERET IKKE KLART ENNÅ.
            //
            // Denne stien brukes bare i de ~37 sekundene datasettet bygges ved
            // oppstart. Den er derfor holdt så enkel som mulig: ingen buffer,
            // ingen selektivitetssonde, intet planhint. Alt det fantes for å
            // gjøre databasestien rask nok til daglig bruk, og er fjernet med
            // vilje — i et oppstartsvindu er «aldri katastrofal» verdt mer enn
            // «rask i snitt», og den uhintede planen er nettopp det.
            var query = BuildPolygonLocationsQuery(filter, areaIds, locationSelection, customAreaLocationIds);
            var aggregated = await AggregateLocationObservations(query, polygonMaxResults, cancellationToken);

            if (aggregated.Count == 0) return [];

            var locationIds = aggregated.Select(x => x.LocationId).ToList();

            // Typefilteret er allerede gjort i BuildPolygonLocationsQuery, så her
            // hentes bare geometrien for de utvalgte. Å gjenta predikatet ville
            // kalt STGeometryType() på nytt — funksjonen kolonnen finnes for å
            // slippe.
            var locations = await _context.Set<Location>()
                .AsNoTracking()
                .Where(l => locationIds.Contains(l.Id) && l.Geometry != null)
                .Select(l => new
                {
                    l.Id,
                    l.Locality,
                    l.Geometry,
                    IsSensitive = l.LookupId != null
                        && l.LookupId.EndsWith(LocationGeometryRules.SensitivLookupIdSuffix)
                })
                .ToListAsync(cancellationToken);

            if (locations.Count == 0) return [];

            var countLookup = aggregated.ToDictionary(x => x.LocationId, x => x.ObservationCount);

            var result = new List<LocationPolygonDto>();

            // HVOR TIDEN GÅR HER — MÅLT 30.09 MED MIDLERTIDIG INSTRUMENTERING
            // For oslo-utsnittet ufiltrert, 5 000 hentede og 4 452 returnerte
            // polygoner, av en aksjonstid på 281 ms:
            //
            //   henting (SQL + EF/NTS-materialisering)    57 ms
            //   AsText()                                 130 ms
            //   rektangelsjekk                            11 ms
            //   omsluttende boks                           2 ms
            //   DTO-bygging                                0 ms
            //   resten (JSON-serialisering av 6,26 MB)   ~85 ms
            //
            // AsText() alene er 46 % av kallet. En lagret WKT-kolonne ville
            // fjernet både den og NTS-materialiseringen; målt på serversiden
            // koster ferdig tekst ingenting ekstra å lese (55 ms mot 55 ms for
            // binærformatet, tross 2,3 ganger så mange byte).
            //
            // Rektangel- og boksfilteret kjører dessuten ETTER hentingen, så
            // 548 av de 5 000 geometriene konverteres og kastes. Med lagret
            // WKT, lagret boks og et IsGridRectangle-flagg kunne hele
            // filtreringen ligget i spørringen.
            foreach (var location in locations)
            {
                var geo = location.Geometry!;
                var wkt = geo.AsText();
                if (IsRectangularPolygon(wkt) && !location.IsSensitive) continue;

                // Skip polygons whose bounding box doesn't intersect the visible map extent
                if (filter.Envelope != null)
                {
                    var env = geo.EnvelopeInternal;
                    if (env.MaxX < filter.Envelope.MinX || env.MinX > filter.Envelope.MaxX ||
                        env.MaxY < filter.Envelope.MinY || env.MinY > filter.Envelope.MaxY)
                        continue;
                }

                result.Add(new LocationPolygonDto
                {
                    LocationId = location.Id,
                    Locality = location.Locality,
                    WktPolygon = wkt,
                    ObservationCount = countLookup.GetValueOrDefault(location.Id),
                    IsSensitive = location.IsSensitive,
                });
            }

            _logger.LogInformation("Location polygon search completed. Returned {Count} polygons", result.Count);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Feil ved henting av lokasjonspolygoner");
            throw new ApplicationException("An error occurred while retrieving location polygons. Please try again later.", ex);
        }
    }

    /// <summary>
    /// Rektangelregelen ligger i LocationGeometryRules fordi minnelageret må
    /// bruke nøyaktig samme kode. Se kommentaren der.
    /// </summary>
    private static bool IsRectangularPolygon(string? wkt) =>
        LocationGeometryRules.IsRectangularPolygon(wkt);

}
