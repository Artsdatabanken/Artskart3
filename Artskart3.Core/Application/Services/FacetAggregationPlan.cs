using System.Numerics;
using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Services;

/// <summary>
/// Én kombinasjon av verdier fra den samlede fasett-tellingen, med antall observasjoner.
/// </summary>
/// <param name="Values">Verdien i hver dimensjon, i rekkefølgen tellingen ba om.</param>
/// <param name="Mask">Bool-verdiene som <see cref="FilterMask"/>. Bare bitene tellingen ba om, er satt.</param>
/// <param name="Count">Antall observasjoner.</param>
/// <param name="AlienSpeciesCategoryId">Den andre kategorien når kategorifasetten er med.</param>
public sealed record FacetCombination(int?[] Values, byte Mask, int Count, int? AlienSpeciesCategoryId = null);

/// <summary>
/// Fordeler fasett-tellingene på én samlet spørring og egne spørringer.
///
/// Tellinger som bruker samme filter, kan dele én spørring gruppert på alle feltene. Hver
/// observasjon har én verdi i hvert felt og er derfor med i nøyaktig én kombinasjon, så
/// kombinasjonene kan summeres til hvert av tallene.
///
/// En gruppe med eget valg telles uten det valget, og bruker derfor et annet filter.
/// </summary>
public sealed class FacetAggregationPlan
{
    private const byte GroupableBits =
        FilterMask.ChangedByAnnotation | FilterMask.Sensitive | FilterMask.UncertainIdentification
        | FilterMask.Introduced | FilterMask.HasMediaFiles;

    private readonly List<int> _sharedDimensions = [];
    private readonly List<(int Index, FilterMask.Selection Extra)> _sharedTotals = [];
    private readonly List<int> _separateDimensions = [];
    private readonly List<int> _separateTotals = [];

    private FacetAggregationPlan()
    {
    }

    /// <summary>Indeksene til dimensjonene i den samlede spørringen. Tom når ingenting slås sammen.</summary>
    public IReadOnlyList<int> SharedDimensions => _sharedDimensions;

    /// <summary>Indeksene til totalene som summeres fra den samlede spørringen.</summary>
    public IEnumerable<int> SharedTotals => _sharedTotals.Select(t => t.Index);

    /// <summary>Bool-feltene den samlede spørringen må gruppere på.</summary>
    public byte SharedBits { get; private set; }

    public IReadOnlyList<int> SeparateDimensions => _separateDimensions;
    public IReadOnlyList<int> SeparateTotals => _separateTotals;

    public bool HasShared => _sharedDimensions.Count + _sharedTotals.Count > 0;

    public static FacetAggregationPlan Create(
        IObservationFilter filter,
        IReadOnlyList<FacetDimension> facets,
        IReadOnlyList<FilterMask.Selection> totals,
        FilterMask.Selection mask)
    {
        var plan = new FacetAggregationPlan();

        for (var i = 0; i < facets.Count; i++)
        {
            var list = FacetCountCacheDimensions.HasOwnSelection(facets[i], filter)
                ? plan._separateDimensions
                : plan._sharedDimensions;
            list.Add(i);
        }

        for (var i = 0; i < totals.Count; i++)
        {
            if (TryGetExtra(totals[i], mask, out var extra))
            {
                plan._sharedTotals.Add((i, extra));
                plan.SharedBits |= extra.Care;
            }
            else
            {
                plan._separateTotals.Add(i);
            }
        }

        // Én telling har ingenting å dele. Uten noe felt å gruppere på er det bare totaler
        // med samme filter igjen, og de telles som før.
        var hasColumns = plan._sharedDimensions.Count > 0 || plan.SharedBits != 0;
        if (plan._sharedDimensions.Count + plan._sharedTotals.Count < 2 || !hasColumns)
            plan.SeparateAll();

        return plan;
    }

    /// <summary>Antall per verdi for én av <see cref="SharedDimensions"/>. Funn uten verdi utelates.</summary>
    /// <param name="position">Plassen i <see cref="SharedDimensions"/>, altså i <see cref="FacetCombination.Values"/>.</param>
    /// <param name="combinations">Svaret fra den samlede spørringen.</param>
    /// <param name="includeAlienSpeciesCategory">Tell også fremmedartskategorien i kategorifasetten.</param>
    public static Dictionary<int, int> SumDimension(
        int position, IEnumerable<FacetCombination> combinations, bool includeAlienSpeciesCategory = false)
    {
        var counts = new Dictionary<int, int>();
        foreach (var combination in combinations)
        {
            if (combination.Values[position] is { } value)
                counts[value] = counts.GetValueOrDefault(value) + combination.Count;
            if (includeAlienSpeciesCategory && combination.AlienSpeciesCategoryId is { } alienCategoryId)
                counts[alienCategoryId] = counts.GetValueOrDefault(alienCategoryId) + combination.Count;
        }

        return counts;
    }

    /// <summary>Totalen for én av <see cref="SharedTotals"/>.</summary>
    public int SumTotal(int index, IEnumerable<FacetCombination> combinations)
    {
        var extra = _sharedTotals.Single(t => t.Index == index).Extra;
        return combinations.Where(c => (c.Mask & extra.Care) == extra.Want).Sum(c => c.Count);
    }

    /// <summary>
    /// Om totalen bruker det felles filteret, med høyst ett ekstra krav til et bool-felt.
    /// Kravet finnes igjen i <paramref name="extra"/>, som er tomt når filtrene er like.
    /// </summary>
    private static bool TryGetExtra(
        FilterMask.Selection total, FilterMask.Selection mask, out FilterMask.Selection extra)
    {
        var bits = (byte)(total.Care & ~mask.Care);
        extra = new FilterMask.Selection(bits, (byte)(total.Want & bits));

        return BitOperations.PopCount(bits) <= 1
            && (bits & ~GroupableBits) == 0
            && (total.Care & ~bits) == mask.Care
            && (total.Want & ~bits) == mask.Want;
    }

    private void SeparateAll()
    {
        _separateDimensions.AddRange(_sharedDimensions);
        _separateDimensions.Sort();
        _separateTotals.AddRange(_sharedTotals.Select(t => t.Index));
        _separateTotals.Sort();
        _sharedDimensions.Clear();
        _sharedTotals.Clear();
        SharedBits = 0;
    }
}
