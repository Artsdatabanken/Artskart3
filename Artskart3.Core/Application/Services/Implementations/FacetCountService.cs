using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Microsoft.Extensions.Logging;

namespace Artskart3.Core.Application.Services.Implementations;

/// <summary>
/// Antall observasjoner ved hvert valg i filterpanelet.
///
/// KILDEVALGET
/// Fasett-bufferen spørres først, for hver gruppe. Svarer den <c>null</c>, dekker den
/// ikke filteret, og tallet må aggregeres i stedet.
///
/// TO FASER, OG DET ER POENGET
/// Bufferoppslagene er 4-7 ms og kjøres sekvensielt på forespørselens egen context.
/// Aggregeringene er en helt annen størrelsesorden, så de samles opp og kjøres av
/// <see cref="IFacetAggregationRunner"/>, hver på sin egen tilkobling og med et tak på
/// hvor mange som går om gangen. Områdetallene telles samtidig.
///
/// TELLINGER MED SAMME FILTER DELER ÉN SPØRRING
/// Med alle gruppene åpne leste opptil elleve spørringer de samme radene. De som bruker
/// samme filter, slås sammen, se <see cref="FacetAggregationPlan"/>. Det er ikke GROUPING
/// SETS, som er målt og forkastet: seks fasetter tok da 7631 ms, mot 841 ms hver for seg,
/// fordi <c>COUNT(DISTINCT)</c> faller ut av batch mode.
///
/// ÉN FORESPØRSEL, UANSETT HVOR MANGE GRUPPER
/// Klienten får alt i ett HTTP-kall. Alternativet — ett kall per accordion — ville gitt
/// samme parallellitet, men multiplisert auth, DI-oppsett og matrikkeloppslaget med
/// antall grupper, og brukt like mange plasser i rate limiteren.
/// </summary>
public class FacetCountService : IFacetCountService
{
    private const string FromCache = "cache";
    private const string FromAggregation = "aggregated";

    private readonly IFacetCountCacheService _cache;
    private readonly ISearchRepository _repository;
    private readonly IFacetAggregationRunner _aggregationRunner;
    private readonly FacetQueryLimiter _limiter;
    private readonly ILogger<FacetCountService> _logger;

    public FacetCountService(
        IFacetCountCacheService cache,
        ISearchRepository repository,
        IFacetAggregationRunner aggregationRunner,
        FacetQueryLimiter limiter,
        ILogger<FacetCountService> logger)
    {
        _cache = cache;
        _repository = repository;
        _aggregationRunner = aggregationRunner;
        _limiter = limiter;
        _logger = logger;
    }

    /// <summary>En gruppe som venter på å bli aggregert, med plassen sin i svaret.</summary>
    private sealed record PendingDimension(int Index, FacetDimension Facet);

    private sealed record PendingBool(int Index, bool Value, FilterMask.Selection Mask);

    /// <inheritdoc />
    public async Task<FacetCountsResponseDto> GetFacetCountsAsync(
        IObservationFilter filter,
        IReadOnlyList<string> dimensionKeys,
        IReadOnlyList<string> boolKeys,
        bool includeAreas = false,
        bool includeTotal = false,
        CancellationToken cancellationToken = default)
    {
        var mask = FilterMask.Select(filter);

        // --- Fase 1: bufferen, sekvensielt ------------------------------------
        var filterTotal = includeTotal ? await _cache.TryGetTotalAsync(filter, cancellationToken) : null;
        var totalPending = includeTotal && filterTotal is null;

        var dimensions = new List<FacetCountsDto>();
        var ventendeDimensjoner = new List<PendingDimension>();

        foreach (var key in dimensionKeys.Distinct(StringComparer.Ordinal))
        {
            var facet = FacetCountCacheDimensions.FindDimension(key);
            if (facet is null)
            {
                // Ukjent navn koster ett manglende tall, ikke hele svaret: klient og
                // server kan være i utakt over en deploy.
                _logger.LogWarning("Ukjent fasettdimensjon «{Key}» ble etterspurt og hoppes over.", ForLog(key));
                continue;
            }

            var fromCache = await _cache.TryGetDimensionCountsAsync(facet, filter, cancellationToken);

            // Plassen reserveres nå, slik at svaret beholder rekkefølgen klienten ba om
            // selv om aggregeringene fullfører i en annen.
            dimensions.Add(ToDto(facet.Key, fromCache ?? [], FromCache));

            if (fromCache is null)
                ventendeDimensjoner.Add(new PendingDimension(dimensions.Count - 1, facet));
        }

        var boolFilters = new List<FacetBoolCountsDto>();
        var ventendeBool = new List<PendingBool>();

        foreach (var key in boolKeys.Distinct(StringComparer.Ordinal))
        {
            var facet = FacetCountCacheDimensions.FindMaskFacet(key);
            if (facet is null)
            {
                _logger.LogWarning("Ukjent bool-fasett «{Key}» ble etterspurt og hoppes over.", ForLog(key));
                continue;
            }

            var naar = await _cache.TryGetMaskCountAsync(facet, true, filter, cancellationToken);
            var ikke = facet.CountsFalse
                ? await _cache.TryGetMaskCountAsync(facet, false, filter, cancellationToken)
                : null;

            boolFilters.Add(new FacetBoolCountsDto
            {
                Key = facet.Key,
                WhenTrue = naar ?? 0,
                WhenFalse = facet.CountsFalse ? ikke ?? 0 : null,
            });

            var index = boolFilters.Count - 1;

            // SelectMask brukes også av bufferen, slik at begge kildene ser nøyaktig det
            // samme valget — brukerens eget valg på samme bit overstyrt.
            if (naar is null)
                ventendeBool.Add(new PendingBool(
                    index, true, FacetCountCacheDimensions.SelectMask(facet, true, filter)));

            if (facet.CountsFalse && ikke is null)
                ventendeBool.Add(new PendingBool(
                    index, false, FacetCountCacheDimensions.SelectMask(facet, false, filter)));
        }

        // --- Fase 2: aggregeringene og områdetallene, samtidig -----------------
        var hasPending = ventendeDimensjoner.Count > 0 || ventendeBool.Count > 0 || totalPending;

        // Lokasjonene slås opp ÉN gang, før tellingene starter. Oppslagene deler
        // forespørselens DbContext og kan ikke gjøres mens områdetallene bruker den.
        var resolved = hasPending ? await _repository.ResolveFacetFilterAsync(filter, cancellationToken) : null;

        // Egen vei, ikke en dimensjonsfasett. Geografi er flerverdi i bufferen — én
        // bøtte er HELE settet av områder en observasjon tilhører — så et tall per
        // område kan ikke leses rett ut av en bøtteliste. Repositoriet gjenbruker i
        // stedet tellestien til GetAreaCounts, som alt kan fordele på områder.
        //
        // Repositoriet velger selv mellom buffer og telling, så også raske svar fra
        // bufferen går gjennom taket. Det er alene om forespørselens DbContext her:
        // aggregeringene har hver sin.
        var areaCounting = includeAreas
            ? _limiter.RunAsync(token => _repository.GetAreaFacetCountsAsync(filter, token), cancellationToken)
            : Task.FromResult(new Dictionary<string, int>());

        var totalMasks = ventendeBool.Select(v => v.Mask).ToList();
        var filterTotalIndex = totalMasks.Count;
        if (totalPending)
            totalMasks.Add(mask);

        var aggregating = hasPending
            ? _aggregationRunner.AggregateAsync(
                resolved!,
                ventendeDimensjoner.Select(v => v.Facet).ToList(),
                totalMasks,
                mask,
                cancellationToken)
            : Task.FromResult(new FacetAggregationResult([], []));

        // Venter på begge, også når den ene feiler. Ellers kunne DbContext-en blitt ryddet
        // mens områdetallene fortsatt brukte den.
        await Task.WhenAll(areaCounting, aggregating);

        var aggregated = await aggregating;

        for (var i = 0; i < ventendeDimensjoner.Count; i++)
        {
            var ventende = ventendeDimensjoner[i];
            dimensions[ventende.Index] = ToDto(ventende.Facet.Key, aggregated.Dimensions[i], FromAggregation);
        }

        for (var i = 0; i < ventendeBool.Count; i++)
        {
            var ventende = ventendeBool[i];
            var gjeldende = boolFilters[ventende.Index];
            var total = aggregated.Totals[i];

            boolFilters[ventende.Index] = ventende.Value
                ? new FacetBoolCountsDto { Key = gjeldende.Key, WhenTrue = total, WhenFalse = gjeldende.WhenFalse }
                : new FacetBoolCountsDto { Key = gjeldende.Key, WhenTrue = gjeldende.WhenTrue, WhenFalse = total };
        }

        if (totalPending)
            filterTotal = aggregated.Totals[filterTotalIndex];

        var areas = (await areaCounting)
            .OrderBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => new FacetAreaCountDto { Fid = c.Key, Count = c.Value })
            .ToList();

        return new FacetCountsResponseDto
        {
            Dimensions = dimensions,
            BoolFilters = boolFilters,
            Areas = areas,
            Total = filterTotal,
        };
    }

    /// <summary>
    /// Bøtter uten treff utelates — klienten viser 0 for det som mangler. Sortert på
    /// bøtte-id, så svaret er stabilt mellom kall.
    /// </summary>
    private static FacetCountsDto ToDto(string key, Dictionary<int, int> counts, string source) =>
        new()
        {
            Key = key,
            Source = source,
            Buckets = counts
                .Where(b => b.Value > 0)
                .OrderBy(b => b.Key)
                .Select(b => new FacetBucketDto { Id = b.Key, Count = b.Value })
                .ToList(),
        };

    /// <summary>Nøkkelen kommer fra query-strengen. Uten linjeskift kan den ikke lage falske logglinjer.</summary>
    private static string ForLog(string key) => key.Replace("\r", "").Replace("\n", "");
}
