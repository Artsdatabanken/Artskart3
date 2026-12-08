using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.RepositoryInterfaces;

namespace Artskart3.Core.Application.Services.Interfaces;

/// <summary>
/// Kjører fasett-aggregeringer samtidig, hver på sin egen databasetilkobling.
///
/// HVORFOR DEN FINNES
/// Aggregeringene er fall-through-stien når bufferen ikke dekker filteret, og
/// sekvensielt blir de summen av seg selv. De som bruker samme filter, slås sammen til én
/// spørring, se <see cref="FacetAggregationPlan"/>.
///
/// En DbContext tåler bare én operasjon om gangen, så de kan ikke parallelliseres på
/// den som følger forespørselen. Her får hver jobb sin egen, laget fra de samme
/// registrerte innstillingene.
///
/// HVORFOR ET TAK
/// Arbeidet forsvinner ikke av å overlappes — det er fortsatt flere
/// COUNT(DISTINCT)-skanninger over titalls millioner rader, på en delt database. Taket
/// er grunnen til å gjøre dette serverside framfor å sende ett HTTP-kall per gruppe
/// fra klienten: samtidigheten blir noe vi styrer, ikke noe nettleseren bestemmer.
/// I tillegg deler alle forespørslene ett tak, se <c>FacetQueryLimiter</c>.
/// </summary>
public interface IFacetAggregationRunner
{
    /// <summary>
    /// Aggregerer tallene for dimensjonene i <paramref name="facets"/> og én total for
    /// hvert maskeutvalg i <paramref name="totals"/>. Svarene kommer i samme rekkefølge.
    /// </summary>
    Task<FacetAggregationResult> AggregateAsync(
        ResolvedFacetFilter filter,
        IReadOnlyList<FacetDimension> facets,
        IReadOnlyList<FilterMask.Selection> totals,
        FilterMask.Selection mask,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Kjører én telling på sin egen context, innenfor prosessens tak. For tellinger som skal
    /// gå samtidig med noe som bruker forespørselens context.
    /// </summary>
    Task<T> RunOnOwnContextAsync<T>(
        Func<ISearchRepository, CancellationToken, Task<T>> query,
        CancellationToken cancellationToken = default);
}

/// <summary>Svaret fra <see cref="IFacetAggregationRunner.AggregateAsync"/>.</summary>
public sealed record FacetAggregationResult(
    IReadOnlyList<Dictionary<int, int>> Dimensions, IReadOnlyList<int> Totals);
