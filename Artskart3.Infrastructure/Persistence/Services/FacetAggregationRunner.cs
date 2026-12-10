using System.Runtime.ExceptionServices;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Artskart3.Infrastructure.Persistence.Services;

/// <summary>
/// Kjører fasett-aggregeringene samtidig, hver på sin egen DbContext.
///
/// HVORFOR EGNE KONTEKSTER OG IKKE EN DbContextFactory
/// <c>AddDbContext</c> registrerer allerede <see cref="DbContextOptions{TContext}"/>
/// i containeren. Å legge til <c>AddDbContextFactory</c> ved siden av ville ha
/// kollidert om den registreringen og tvunget fram en endring i hvordan HELE
/// applikasjonens context lages — for en sti som bare gjelder fasett-tall. Her
/// gjenbrukes de samme innstillingene direkte, så hovedregistreringen står urørt.
///
/// HVORFOR ET EGET REPOSITORY PER JOBB
/// <see cref="SearchRepository"/> holder sin context som felt. En context tåler bare
/// én operasjon om gangen, så parallelle jobber må ha hvert sitt par.
/// Hierarkitjenestene er trygge å dele. Jobbene skal ikke gjøre oppslag i matrikkel- og
/// områdetjenesten, som kan bruke forespørselens context: de oppslagene er gjort på
/// forhånd, se <see cref="ResolvedFacetFilter"/>.
///
/// Bufferne sendes bevisst ikke med: denne stien ER fall-through-en. Hadde de vært
/// med, ville hver jobb slått opp i en buffer som nettopp har svart nei.
/// </summary>
public class FacetAggregationRunner : IFacetAggregationRunner
{
    private readonly DbContextOptions<ArtskartDbContext> _contextOptions;
    private readonly ILogger<SearchRepository> _repositoryLogger;
    private readonly IOptions<PaginationOptions> _paginationOptions;
    private readonly IAreaHierarchyService _areaHierarchy;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly ICadastralUnitService _cadastralUnits;
    private readonly ICustomAreaService _customAreas;
    private readonly FacetQueryLimiter _limiter;
    private readonly FacetCountOptions _options;

    public FacetAggregationRunner(
        DbContextOptions<ArtskartDbContext> contextOptions,
        ILogger<SearchRepository> repositoryLogger,
        IOptions<PaginationOptions> paginationOptions,
        IAreaHierarchyService areaHierarchy,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        FacetQueryLimiter limiter,
        IOptions<FacetCountOptions> options)
    {
        _contextOptions = contextOptions;
        _repositoryLogger = repositoryLogger;
        _paginationOptions = paginationOptions;
        _areaHierarchy = areaHierarchy;
        _taxonHierarchy = taxonHierarchy;
        _cadastralUnits = cadastralUnits;
        _customAreas = customAreas;
        _limiter = limiter;
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task<FacetAggregationResult> AggregateAsync(
        ResolvedFacetFilter filter,
        IReadOnlyList<FacetDimension> facets,
        IReadOnlyList<FilterMask.Selection> totals,
        FilterMask.Selection mask,
        CancellationToken cancellationToken = default)
    {
        var plan = FacetAggregationPlan.Create(filter.Filter, facets, totals, mask);
        var dimensionCounts = new Dictionary<int, int>[facets.Count];
        var totalCounts = new int[totals.Count];
        var jobs = new List<Func<ISearchRepository, CancellationToken, Task>>();

        // Hver jobb skriver bare til sine egne plasser i svaret. Den samlede er tyngst og
        // starter først.
        if (plan.HasShared)
        {
            jobs.Add(async (repository, token) =>
            {
                var shared = plan.SharedDimensions.Select(i => facets[i]).ToList();
                var combinations = await repository.AggregateFacetCombinationsAsync(
                    filter, shared, plan.SharedBits, mask, token);

                for (var position = 0; position < plan.SharedDimensions.Count; position++)
                    dimensionCounts[plan.SharedDimensions[position]] =
                        FacetAggregationPlan.SumDimension(position, combinations,
                            shared[position].DimensionId == FacetDimensionIds.Category);

                foreach (var index in plan.SharedTotals)
                    totalCounts[index] = plan.SumTotal(index, combinations);
            });
        }

        foreach (var index in plan.SeparateDimensions)
        {
            jobs.Add(async (repository, token) => dimensionCounts[index] =
                await repository.AggregateFacetCountsAsync(filter, facets[index], mask, token));
        }

        foreach (var index in plan.SeparateTotals)
        {
            jobs.Add(async (repository, token) => totalCounts[index] =
                await repository.AggregateFacetTotalAsync(filter, totals[index], token));
        }

        await RunAsync(jobs, cancellationToken);

        return new FacetAggregationResult(dimensionCounts, totalCounts);
    }

    /// <summary>
    /// Kjører jobbene samtidig, hver med sin egen context, innenfor takene for
    /// forespørselen og hele prosessen.
    /// </summary>
    private async Task RunAsync(
        IReadOnlyList<Func<ISearchRepository, CancellationToken, Task>> jobs, CancellationToken cancellationToken)
    {
        var concurrency = Math.Max(1, _options.MaxConcurrency);

        using var gate = new SemaphoreSlim(concurrency, concurrency);

        // Feiler én jobb, feiler hele svaret. De andre avbrytes så de frigir plassene sine.
        using var failure = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? firstError = null;

        var tasks = jobs.Select(async job =>
        {
            try
            {
                await RunJobAsync(job, gate, failure.Token);
            }
            catch (Exception ex) when (!failure.IsCancellationRequested)
            {
                Interlocked.CompareExchange(ref firstError, ex, null);
                await failure.CancelAsync();
                throw;
            }
        }).ToList();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch when (firstError is not null)
        {
            // WhenAll kaster feilen til den første jobben i listen, som kan være en avbrutt.
            ExceptionDispatchInfo.Capture(firstError).Throw();
        }
    }

    private async Task RunJobAsync(
        Func<ISearchRepository, CancellationToken, Task> job, SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await RunOnOwnContextAsync(async (repository, token) =>
            {
                await job(repository, token);
                return true;
            }, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public Task<T> RunOnOwnContextAsync<T>(
        Func<ISearchRepository, CancellationToken, Task<T>> query, CancellationToken cancellationToken = default) =>
        _limiter.RunAsync(async token =>
        {
            // Egen context per jobb, og den lukkes før plassene frigis. Antall åpne
            // tilkoblinger er derfor aldri høyere enn taket.
            await using var context = new ArtskartDbContext(_contextOptions);

            var repository = new SearchRepository(
                context,
                _repositoryLogger,
                _paginationOptions,
                _areaHierarchy,
                _taxonHierarchy,
                _cadastralUnits,
                _customAreas);

            return await query(repository, token);
        }, cancellationToken);
}
