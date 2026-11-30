using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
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
    public Task<IReadOnlyList<Dictionary<int, int>>> AggregateDimensionsAsync(
        ResolvedFacetFilter filter,
        IReadOnlyList<FacetDimension> facets,
        FilterMask.Selection mask,
        CancellationToken cancellationToken = default) =>
        RunAsync(
            facets,
            (repository, facet, token) =>
                repository.AggregateFacetCountsAsync(filter, facet, mask, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<int>> AggregateTotalsAsync(
        ResolvedFacetFilter filter,
        IReadOnlyList<FilterMask.Selection> masks,
        CancellationToken cancellationToken = default) =>
        RunAsync(
            masks,
            (repository, maskeutvalg, token) =>
                repository.AggregateFacetTotalAsync(filter, maskeutvalg, token),
            cancellationToken);

    /// <summary>
    /// Kjører én jobb per element, maks <see cref="FacetCountOptions.MaxConcurrency"/>
    /// om gangen, og beholder rekkefølgen. Hver jobb må også ha en plass i det felles
    /// taket, se <see cref="FacetQueryLimiter"/>.
    /// </summary>
    private async Task<IReadOnlyList<TResult>> RunAsync<TInput, TResult>(
        IReadOnlyList<TInput> inputs,
        Func<SearchRepository, TInput, CancellationToken, Task<TResult>> job,
        CancellationToken cancellationToken)
    {
        if (inputs.Count == 0)
            return [];

        var concurrency = Math.Max(1, _options.MaxConcurrency);

        using var gate = new SemaphoreSlim(concurrency, concurrency);

        var tasks = inputs.Select(async input =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await _limiter.RunAsync(async token =>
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

                    return await job(repository, input, token);
                }, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        });

        return await Task.WhenAll(tasks);
    }
}
