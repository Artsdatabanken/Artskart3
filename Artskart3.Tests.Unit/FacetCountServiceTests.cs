using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Tester for kildevalget i fasett-tjenesten: bufferen først, aggregering som
/// fall-through, og at et ukjent navn koster ett tall og ikke hele svaret.
///
/// Aggregeringene går gjennom <see cref="IFacetAggregationRunner"/>, som kjører dem
/// samtidig på hver sin tilkobling. Tjenestens ansvar er å samle opp hvilke som trengs,
/// sende dem i én runde, og sette svarene tilbake på rett plass — det er det som testes
/// her, ikke selve parallelliteten.
/// </summary>
public class FacetCountServiceTests
{
    private readonly Mock<IFacetCountCacheService> _cache = new();
    private readonly Mock<ISearchRepository> _repository = new();
    private readonly Mock<IFacetAggregationRunner> _runner = new();

    private readonly FacetQueryLimiter _limiter =
        new(Options.Create(new FacetCountOptions { MaxTotalConcurrency = 1 }));

    private FacetCountService Sut() =>
        new(_cache.Object, _repository.Object, _runner.Object, _limiter, NullLogger<FacetCountService>.Instance);

    private static ObservationSearchFilterDto Filter() => new();

    /// <summary>Bufferen svarer på alt, med de oppgitte tallene.</summary>
    private void CacheAnswers(Dictionary<int, int> counts)
    {
        _cache.Setup(c => c.TryGetDimensionCountsAsync(
                It.IsAny<FacetDimension>(), It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(counts);
    }

    /// <summary>Bufferen dekker ikke filteret.</summary>
    private void CacheMisses()
    {
        _cache.Setup(c => c.TryGetDimensionCountsAsync(
                It.IsAny<FacetDimension>(), It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Dictionary<int, int>?)null);

        _cache.Setup(c => c.TryGetMaskCountAsync(
                It.IsAny<FacetMaskOption>(), It.IsAny<bool>(), It.IsAny<IObservationFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((int?)null);

        _cache.Setup(c => c.TryGetTotalAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int?)null);
    }

    private sealed record Sent(
        ResolvedFacetFilter Filter, IReadOnlyList<FacetDimension> Facets, IReadOnlyList<FilterMask.Selection> Totals);

    /// <summary>Kjøreren svarer med de oppgitte tallene. Kallene havner i lista.</summary>
    private List<Sent> RunnerAnswers(Dictionary<int, int>[] dimensions, params int[] totals)
    {
        var sent = new List<Sent>();
        _runner.Setup(r => r.AggregateAsync(
                It.IsAny<ResolvedFacetFilter>(), It.IsAny<IReadOnlyList<FacetDimension>>(),
                It.IsAny<IReadOnlyList<FilterMask.Selection>>(), It.IsAny<FilterMask.Selection>(),
                It.IsAny<CancellationToken>()))
            .Callback<ResolvedFacetFilter, IReadOnlyList<FacetDimension>, IReadOnlyList<FilterMask.Selection>,
                FilterMask.Selection, CancellationToken>((filter, facets, masks, _, _) => sent.Add(new(filter, facets, masks)))
            .ReturnsAsync(new FacetAggregationResult(dimensions, totals));
        return sent;
    }

    // -----------------------------------------------------------------------
    // Kildevalget
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Bufferen_brukes_naar_den_svarer_og_aggregeringen_roeres_ikke()
    {
        CacheAnswers(new Dictionary<int, int> { [8] = 42 });

        var svar = await Sut().GetFacetCountsAsync(Filter(), ["taxonGroup"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions.Should().ContainSingle();
        svar.Dimensions[0].Key.Should().Be("taxonGroup");
        svar.Dimensions[0].Source.Should().Be("cache");
        svar.Dimensions[0].Buckets.Should().ContainSingle(b => b.Id == 8 && b.Count == 42);

        _runner.VerifyNoOtherCalls();

        // Lokasjonsoppslagene kan gå mot Kartverket. De skal ikke skje når ingenting
        // skal aggregeres.
        _repository.Verify(r => r.ResolveFacetFilterAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Null_fra_bufferen_faller_gjennom_til_aggregering()
    {
        CacheMisses();

        RunnerAnswers([new Dictionary<int, int> { [5] = 7 }]);

        var svar = await Sut().GetFacetCountsAsync(Filter(), ["category"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions[0].Source.Should().Be("aggregated");
        svar.Dimensions[0].Buckets.Should().ContainSingle(b => b.Id == 5 && b.Count == 7);
    }

    /// <summary>
    /// En TOM ordbok fra bufferen betyr «filteret treffer ingenting», ikke «vet ikke».
    /// Faller den gjennom til aggregering her, gjør vi et dyrt kall for å få det samme
    /// svaret — på et filter bufferen nettopp har sagt gir null treff.
    /// </summary>
    [Fact]
    public async Task Tom_ordbok_fra_bufferen_er_et_svar_og_aggregeres_ikke()
    {
        CacheAnswers([]);

        var svar = await Sut().GetFacetCountsAsync(Filter(), ["category"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions[0].Source.Should().Be("cache");
        svar.Dimensions[0].Buckets.Should().BeEmpty();

        _runner.VerifyNoOtherCalls();
    }

    // -----------------------------------------------------------------------
    // Samling av aggregeringene
    // -----------------------------------------------------------------------

    /// <summary>
    /// Alle bommene skal sendes i ÉN runde, både gruppene og bool-tallene. Ellers kan ikke
    /// kjøreren slå dem sammen.
    /// </summary>
    [Fact]
    public async Task Alle_bommene_sendes_i_en_runde()
    {
        CacheMisses();

        var sent = RunnerAnswers([new Dictionary<int, int> { [1] = 1 }, new Dictionary<int, int> { [2] = 2 }], 3, 4);

        var svar = await Sut().GetFacetCountsAsync(
            Filter(), ["taxonGroup", "category"], ["withImages"], cancellationToken: CancellationToken.None);

        sent.Should().ContainSingle();
        sent[0].Facets.Select(f => f.Key).Should().Equal("taxonGroup", "category");
        sent[0].Totals.Should().HaveCount(2);
        svar.Dimensions[1].Buckets.Should().ContainSingle(b => b.Id == 2 && b.Count == 2);
        svar.BoolFilters[0].WhenTrue.Should().Be(3);
        svar.BoolFilters[0].WhenFalse.Should().Be(4);
    }

    /// <summary>
    /// Svaret skal beholde rekkefølgen klienten ba om, også når noen grupper kom fra
    /// bufferen og andre ble aggregert.
    /// </summary>
    [Fact]
    public async Task Rekkefoelgen_beholdes_naar_kildene_blandes()
    {
        // taksongruppe fra bufferen, kategori aggregert.
        _cache.Setup(c => c.TryGetDimensionCountsAsync(
                It.Is<FacetDimension>(f => f.Key == "taxonGroup"), It.IsAny<IObservationFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [8] = 42 });

        _cache.Setup(c => c.TryGetDimensionCountsAsync(
                It.Is<FacetDimension>(f => f.Key == "category"), It.IsAny<IObservationFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Dictionary<int, int>?)null);

        RunnerAnswers([new Dictionary<int, int> { [9] = 7 }]);

        var svar = await Sut().GetFacetCountsAsync(
            Filter(), ["taxonGroup", "category"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions.Select(d => d.Key).Should().Equal("taxonGroup", "category");
        svar.Dimensions[0].Source.Should().Be("cache");
        svar.Dimensions[1].Source.Should().Be("aggregated");
        svar.Dimensions[1].Buckets.Should().ContainSingle(b => b.Id == 9 && b.Count == 7);
    }

    /// <summary>
    /// Lokasjonsoppslagene deler forespørselens DbContext. De skal gjøres ÉN gang, og
    /// aggregeringene skal få svaret.
    /// </summary>
    [Fact]
    public async Task Lokasjonsoppslagene_gjoeres_en_gang_og_deles()
    {
        CacheMisses();

        var resolved = new ResolvedFacetFilter(Filter(), ListedLocationIds: [101, 102]);
        _repository.Setup(r => r.ResolveFacetFilterAsync(
                It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(resolved);

        var sent = RunnerAnswers([[], []], 1, 2);

        await Sut().GetFacetCountsAsync(
            Filter(), ["taxonGroup", "category"], ["withImages"], cancellationToken: CancellationToken.None);

        _repository.Verify(r => r.ResolveFacetFilterAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Once);

        sent.Should().ContainSingle().Which.Filter.Should().BeSameAs(resolved);
    }

    /// <summary>
    /// Områdetallene skal ikke vente på aggregeringene. De bruker forespørselens DbContext,
    /// så de kan først starte når lokasjonsoppslagene er ferdige.
    /// </summary>
    [Fact]
    public async Task Omraadetallene_telles_samtidig_med_aggregeringene()
    {
        CacheMisses();
        var resolving = new TaskCompletionSource<ResolvedFacetFilter>();
        var aggregating = new TaskCompletionSource<FacetAggregationResult>();
        _repository.Setup(r => r.ResolveFacetFilterAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .Returns(resolving.Task);
        _repository.Setup(r => r.GetAreaFacetCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, int> { ["50"] = 3 });
        _runner.Setup(r => r.AggregateAsync(
                It.IsAny<ResolvedFacetFilter>(), It.IsAny<IReadOnlyList<FacetDimension>>(),
                It.IsAny<IReadOnlyList<FilterMask.Selection>>(), It.IsAny<FilterMask.Selection>(),
                It.IsAny<CancellationToken>()))
            .Returns(aggregating.Task);

        var counting = Sut().GetFacetCountsAsync(Filter(), ["category"], [], includeAreas: true);
        _repository.Verify(r => r.GetAreaFacetCountsAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);

        resolving.SetResult(new ResolvedFacetFilter(Filter()));
        _repository.Verify(r => r.GetAreaFacetCountsAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Once);
        counting.IsCompleted.Should().BeFalse();

        aggregating.SetResult(new FacetAggregationResult([new Dictionary<int, int> { [5] = 7 }], []));
        var svar = await counting;
        svar.Areas.Should().ContainSingle(a => a.Fid == "50" && a.Count == 3);
        svar.Dimensions[0].Buckets.Should().ContainSingle(b => b.Id == 5 && b.Count == 7);
    }

    [Fact]
    public async Task Feiler_aggregeringen_ventes_det_likevel_paa_omraadetallene()
    {
        CacheMisses();
        var areas = new TaskCompletionSource<Dictionary<string, int>>();
        _repository.Setup(r => r.GetAreaFacetCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .Returns(areas.Task);
        _runner.Setup(r => r.AggregateAsync(
                It.IsAny<ResolvedFacetFilter>(), It.IsAny<IReadOnlyList<FacetDimension>>(),
                It.IsAny<IReadOnlyList<FilterMask.Selection>>(), It.IsAny<FilterMask.Selection>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());

        var counting = Sut().GetFacetCountsAsync(Filter(), ["category"], [], includeAreas: true);
        counting.IsCompleted.Should().BeFalse();

        areas.SetResult([]);
        await counting.Invoking(c => c).Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task Omraadetallene_venter_paa_det_felles_taket()
    {
        _repository.Setup(r => r.GetAreaFacetCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, int> { ["50"] = 3 });
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = _limiter.RunAsync(_ => release.Task, CancellationToken.None);

        var counting = Sut().GetFacetCountsAsync(Filter(), [], [], includeAreas: true);

        counting.IsCompleted.Should().BeFalse();
        _repository.Verify(r => r.GetAreaFacetCountsAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);

        release.SetResult(1);
        await other;
        (await counting).Areas.Should().ContainSingle(a => a.Fid == "50" && a.Count == 3);
    }

    // -----------------------------------------------------------------------
    // Formen på svaret
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Boetter_uten_treff_utelates_og_resten_sorteres()
    {
        CacheAnswers(new Dictionary<int, int> { [12] = 3, [4] = 0, [9] = 11 });

        var svar = await Sut().GetFacetCountsAsync(Filter(), ["category"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions[0].Buckets.Select(b => b.Id).Should().Equal(9, 12);
    }

    [Fact]
    public async Task Gjentatte_navn_gir_ett_innslag()
    {
        CacheAnswers(new Dictionary<int, int> { [8] = 1 });

        var svar = await Sut().GetFacetCountsAsync(
            Filter(), ["taxonGroup", "taxonGroup"], [], cancellationToken: CancellationToken.None);

        svar.Dimensions.Should().ContainSingle();
    }

    [Fact]
    public async Task Ukjent_navn_hoppes_over_framfor_aa_velte_svaret()
    {
        // Klient og server kan være i utakt over en deploy. Da skal det koste ett
        // manglende tall, ikke en feilmelding for hele panelet.
        CacheAnswers(new Dictionary<int, int> { [8] = 1 });

        var svar = await Sut().GetFacetCountsAsync(
            Filter(), ["fins-ikke", "taxonGroup"], ["heller-ikke"], cancellationToken: CancellationToken.None);

        svar.Dimensions.Should().ContainSingle(d => d.Key == "taxonGroup");
        svar.BoolFilters.Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // Bool-fasettene
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Bool_fasetten_spoer_om_baade_paa_og_av()
    {
        _cache.Setup(c => c.TryGetMaskCountAsync(
                It.IsAny<FacetMaskOption>(), true, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(30);

        _cache.Setup(c => c.TryGetMaskCountAsync(
                It.IsAny<FacetMaskOption>(), false, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(70);

        var svar = await Sut().GetFacetCountsAsync(Filter(), [], ["withImages"], cancellationToken: CancellationToken.None);

        svar.BoolFilters.Should().ContainSingle();
        svar.BoolFilters[0].Key.Should().Be("withImages");
        svar.BoolFilters[0].WhenTrue.Should().Be(30);
        svar.BoolFilters[0].WhenFalse.Should().Be(70);
    }

    /// <summary>
    /// Fall-through for en bool-fasett må sende maskeutvalget med biten satt til
    /// alternativets verdi — ikke brukerens eget valg. Ellers ville «uten bilde» svart
    /// med brukerens «med bilde» og gitt null.
    /// </summary>
    [Fact]
    public async Task Bool_fall_through_overstyrer_brukerens_eget_valg_paa_samme_bit()
    {
        CacheMisses();

        var sent = RunnerAnswers([], 11, 22);

        // Brukeren har valgt «med bilde».
        var filter = new ObservationSearchFilterDto { WithImages = true };

        var svar = await Sut().GetFacetCountsAsync(filter, [], ["withImages"], cancellationToken: CancellationToken.None);

        // HiddenByAnnotation er alltid i Care: standardfilteret ekskluderer skjulte
        // observasjoner, så den biten har en påkrevd verdi selv uten at testen setter den.
        const byte medSkjult = FilterMask.HasMediaFiles | FilterMask.HiddenByAnnotation;

        var sendteMasker = sent.Single().Totals;
        sendteMasker.Should().HaveCount(2);
        sendteMasker[0].Care.Should().Be(medSkjult);
        sendteMasker[0].Want.Should().Be(FilterMask.HasMediaFiles);   // alternativet «med bilde»
        sendteMasker[1].Care.Should().Be(medSkjult);
        sendteMasker[1].Want.Should().Be(0);                          // alternativet «uten bilde»

        // Og svarene skal havne på rett alternativ.
        svar.BoolFilters[0].WhenTrue.Should().Be(11);
        svar.BoolFilters[0].WhenFalse.Should().Be(22);
    }

    /// <summary>
    /// Panelet har ikke noe valg for «ikke annotert», så det skal ikke telles. Tallet for
    /// «annotert» skal utelate skjulte funn, også når brukeren viser bare dem.
    /// </summary>
    [Fact]
    public async Task Annotert_teller_bare_ja_og_utelater_skjulte_funn()
    {
        CacheMisses();

        var sent = RunnerAnswers([], 11);

        var filter = new ObservationSearchFilterDto { HiddenObservations = HiddenObservationFilter.Only };
        var svar = await Sut().GetFacetCountsAsync(filter, [], ["changedByAnnotation"]);

        sent.Single().Totals.Should().ContainSingle().Which.Should().Be(
            FilterMask.Select(new ObservationSearchFilterDto { ChangedByAnnotation = true }));
        svar.BoolFilters[0].WhenTrue.Should().Be(11);
        svar.BoolFilters[0].WhenFalse.Should().BeNull();
        _cache.Verify(c => c.TryGetMaskCountAsync(
            It.IsAny<FacetMaskOption>(), false, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Bufferen kan dekke det ene alternativet og ikke det andre — «med bilde» er en
    /// maske bufferen har, «uten bilde» like så, men dekningen avhenger av resten av
    /// filteret. Da skal bare bommen aggregeres.
    /// </summary>
    [Fact]
    public async Task Bare_alternativet_bufferen_bommer_paa_aggregeres()
    {
        _cache.Setup(c => c.TryGetMaskCountAsync(
                It.IsAny<FacetMaskOption>(), true, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(30);

        _cache.Setup(c => c.TryGetMaskCountAsync(
                It.IsAny<FacetMaskOption>(), false, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int?)null);

        RunnerAnswers([], 70);

        var svar = await Sut().GetFacetCountsAsync(Filter(), [], ["withImages"], cancellationToken: CancellationToken.None);

        svar.BoolFilters[0].WhenTrue.Should().Be(30);
        svar.BoolFilters[0].WhenFalse.Should().Be(70);
    }

    // -----------------------------------------------------------------------
    // Totalen for hele filteret
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Totalen_telles_bare_naar_den_er_etterspurt()
    {
        CacheAnswers(new Dictionary<int, int> { [8] = 1 });

        var svar = await Sut().GetFacetCountsAsync(Filter(), ["taxonGroup"], []);

        svar.Total.Should().BeNull();
        _cache.Verify(c => c.TryGetTotalAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Totalen_fra_bufferen_aggregeres_ikke()
    {
        _cache.Setup(c => c.TryGetTotalAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(123);

        var svar = await Sut().GetFacetCountsAsync(Filter(), [], [], includeTotal: true);

        svar.Total.Should().Be(123);
        _runner.VerifyNoOtherCalls();
        _repository.Verify(r => r.ResolveFacetFilterAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Totalen_aggregeres_med_hele_filteret_naar_bufferen_bommer()
    {
        CacheMisses();

        var sent = RunnerAnswers([], 11, 22, 33);
        var filter = new ObservationSearchFilterDto { WithImages = true };

        var svar = await Sut().GetFacetCountsAsync(filter, [], ["withImages"], includeTotal: true);

        sent.Single().Totals.Should().HaveCount(3).And.HaveElementAt(2, FilterMask.Select(filter));
        svar.BoolFilters[0].WhenTrue.Should().Be(11);
        svar.BoolFilters[0].WhenFalse.Should().Be(22);
        svar.Total.Should().Be(33);
    }
}
