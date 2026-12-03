using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Bare tellinger med samme filter kan dele spørring. Slås feil tellinger sammen, blir
/// tallene feil uten at noe feiler.
/// </summary>
public class FacetAggregationPlanTests
{
    private static FacetDimension Dimension(string key) => FacetCountCacheDimensions.FindDimension(key)!;

    private static FilterMask.Selection Total(string key, bool value, IObservationFilter filter) =>
        FacetCountCacheDimensions.SelectMask(FacetCountCacheDimensions.FindMaskFacet(key)!, value, filter);

    private static FacetAggregationPlan Plan(
        IObservationFilter filter, FacetDimension[] facets, params FilterMask.Selection[] totals) =>
        FacetAggregationPlan.Create(filter, facets, totals, FilterMask.Select(filter));

    /// <summary>Det frontend ber om når alle gruppene er åpne.</summary>
    private static FacetAggregationPlan AllGroups(IObservationFilter filter) =>
        Plan(filter, [.. FacetCountCacheDimensions.All],
            Total("changedByAnnotation", true, filter),
            Total("sensitive", true, filter), Total("sensitive", false, filter),
            Total("withImages", true, filter), Total("withImages", false, filter));

    [Fact]
    public void Uten_egne_valg_deler_alle_tellingene_en_spoerring()
    {
        var plan = AllGroups(new ObservationSearchFilterDto { HistoricalAreaIds = [1] });

        plan.SharedDimensions.Should().Equal(0, 1, 2, 3, 4, 5);
        plan.SharedTotals.Should().Equal(0, 1, 2, 3, 4);
        plan.SharedBits.Should().Be(
            FilterMask.ChangedByAnnotation | FilterMask.Sensitive | FilterMask.HasMediaFiles);
        plan.SeparateDimensions.Should().BeEmpty();
        plan.SeparateTotals.Should().BeEmpty();
    }

    public static TheoryData<string, ObservationSearchFilterDto> OwnSelections => new()
    {
        { "taxonGroup", new ObservationSearchFilterDto { TaxonGroupIds = [8] } },
        { "category", new ObservationSearchFilterDto { CategoryIds = [9] } },
        { "behavior", new ObservationSearchFilterDto { BehaviorIds = [1] } },
        { "basisOfRecord", new ObservationSearchFilterDto { BasisOfRecordIds = [2] } },
        { "institution", new ObservationSearchFilterDto { OrganizationIds = [3] } },
        { "registrationStatus", new ObservationSearchFilterDto { RegistrationStatusId = 1 } },
    };

    /// <summary>
    /// Gruppen telles uten sitt eget valg, og de andre med det. De kan derfor ikke dele filter.
    /// </summary>
    [Theory]
    [MemberData(nameof(OwnSelections))]
    public void En_gruppe_med_eget_valg_telles_for_seg(string key, ObservationSearchFilterDto filter)
    {
        var plan = AllGroups(filter);

        plan.SeparateDimensions.Select(i => FacetCountCacheDimensions.All[i].Key).Should().Equal(key);
        plan.SharedDimensions.Should().HaveCount(5);
        plan.SharedTotals.Should().HaveCount(5);
    }

    [Fact]
    public void Hver_dimensjon_har_en_test_for_eget_valg()
    {
        OwnSelections.Select(row => (string)row[0])
            .Should().BeEquivalentTo(FacetCountCacheDimensions.All.Select(f => f.Key));
    }

    /// <summary>
    /// Brukeren har valgt «med bilde». Tallet for det er totalen med filteret som det er, mens
    /// «uten bilde» trenger rader filteret utelater.
    /// </summary>
    [Fact]
    public void Det_motsatte_av_brukerens_bool_valg_telles_for_seg()
    {
        var filter = new ObservationSearchFilterDto { WithImages = true };
        var plan = Plan(filter, [Dimension("category")],
            Total("withImages", true, filter), Total("withImages", false, filter));

        plan.SharedTotals.Should().Equal(0);
        plan.SeparateTotals.Should().Equal(1);
        plan.SharedBits.Should().Be(0);
        plan.SumTotal(0, [new([1], 0, 5), new([2], 0, 7)]).Should().Be(12);
    }

    /// <summary>
    /// «Annotert» utelater alltid skjulte funn. Viser filteret dem, er det ikke samme filter.
    /// </summary>
    [Theory]
    [InlineData(HiddenObservationFilter.Exclude, true)]
    [InlineData(HiddenObservationFilter.Include, false)]
    [InlineData(HiddenObservationFilter.Only, false)]
    public void Annotert_deler_bare_naar_filteret_utelater_skjulte_funn(HiddenObservationFilter hidden, bool shared)
    {
        var plan = AllGroups(new ObservationSearchFilterDto { HiddenObservations = hidden });

        plan.SharedTotals.Contains(0).Should().Be(shared);
        plan.SeparateTotals.Contains(0).Should().Be(!shared);
        plan.SharedTotals.Should().Contain([1, 2, 3, 4]);
    }

    [Fact]
    public void En_telling_alene_har_ingenting_aa_dele()
    {
        var filter = new ObservationSearchFilterDto();

        var dimension = Plan(filter, [Dimension("behavior")]);
        dimension.HasShared.Should().BeFalse();
        dimension.SeparateDimensions.Should().Equal(0);

        var total = Plan(filter, [], Total("sensitive", true, filter));
        total.HasShared.Should().BeFalse();
        total.SeparateTotals.Should().Equal(0);
        total.SharedBits.Should().Be(0);
    }

    [Fact]
    public void To_like_totaler_uten_felt_aa_gruppere_paa_telles_for_seg()
    {
        var filter = new ObservationSearchFilterDto { WithImages = true, Sensitive = true };

        var plan = Plan(filter, [], Total("withImages", true, filter), Total("sensitive", true, filter));

        plan.HasShared.Should().BeFalse();
        plan.SeparateTotals.Should().Equal(0, 1);
    }

    [Fact]
    public void Kombinasjonene_summeres_til_tallene()
    {
        var filter = new ObservationSearchFilterDto();
        var plan = Plan(filter, [Dimension("taxonGroup"), Dimension("behavior")],
            Total("withImages", true, filter), Total("withImages", false, filter), Total("sensitive", true, filter));
        FacetCombination[] combinations =
        [
            new([8, 1], FilterMask.HasMediaFiles, 10),
            new([8, null], 0, 20),
            new([9, 1], FilterMask.HasMediaFiles | FilterMask.Sensitive, 5),
        ];

        FacetAggregationPlan.SumDimension(0, combinations)
            .Should().BeEquivalentTo(new Dictionary<int, int> { [8] = 30, [9] = 5 });
        // Funn uten atferd er med i de andre tallene, men ikke som en egen verdi.
        FacetAggregationPlan.SumDimension(1, combinations)
            .Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 15 });
        plan.SumTotal(0, combinations).Should().Be(15);
        plan.SumTotal(1, combinations).Should().Be(20);
        plan.SumTotal(2, combinations).Should().Be(5);
    }
}
