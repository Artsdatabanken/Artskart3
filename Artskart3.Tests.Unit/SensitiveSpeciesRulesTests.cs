using Artskart3.Core.Application.Import.Sensitivity;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Porten av Miljødirektoratets liste. Tallene under er MÅLT i Artskart 2s
/// <c>SensitiveSpeciesRules.GetRules()</c>, så en feilskriving i porten gir rødt her —
/// uten at 27 regler må kontrolleres for hånd.
/// </summary>
public class SensitiveSpeciesRulesTests
{
    private readonly ISensitiveSpeciesRules _regler = new SensitiveSpeciesRules();

    [Fact]
    public void Lista_har_27_regler()
    {
        SensitiveSpeciesRules.Alle.Should().HaveCount(27,
            "Artskart 2 har noklene 1003-1030, der 1005 mangler");
    }

    /// <summary>
    /// To regler på samme takson ville gjort utfallet avhengig av listerekkefølgen.
    /// </summary>
    [Fact]
    public void Ingen_takson_har_to_regler()
    {
        SensitiveSpeciesRules.Alle.Select(x => x.ScientificNameId)
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Alle_har_navn_og_minst_en_innsynskategori()
    {
        SensitiveSpeciesRules.Alle.Should().AllSatisfy(regel =>
        {
            regel.ValidScientificName.Should().NotBeNullOrWhiteSpace();
            regel.AccessCategories.Should().NotBeEmpty();
            regel.ScientificNameId.Should().BePositive();
        });
    }

    /// <summary>Fordelingen av rutestørrelser, målt i Artskart 2.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(4, 14)]
    [InlineData(8, 3)]
    [InlineData(16, 8)]
    public void Rutestorrelsene_stemmer_med_artskart2(int cellSize, int forventet)
    {
        SensitiveSpeciesRules.Alle.Count(x => x.CellSize == cellSize)
            .Should().Be(forventet);
    }

    /// <summary>Fordelingen av innsynskategorier, målt i Artskart 2.</summary>
    [Fact]
    public void Innsynskategoriene_stemmer_med_artskart2()
    {
        var kombinasjoner = SensitiveSpeciesRules.Alle
            .GroupBy(x => string.Join("+", x.AccessCategories.OrderBy(k => k)))
            .ToDictionary(g => g.Key, g => g.Count());

        kombinasjoner.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["A"] = 1,
            ["A+B"] = 21,
            ["A+C"] = 3,
            ["C"] = 2
        });
    }

    /// <summary>
    /// To arter har hekkesesong: vierspurv (juni–juli) og hortulan (mai–juni). Begge er
    /// uten atferdsbetingelse — for dem er sesongen hele kriteriet.
    /// </summary>
    [Fact]
    public void To_regler_har_hekkevindu_og_ingen_atferd()
    {
        var medVindu = SensitiveSpeciesRules.Alle.Where(x => x.BreedingWindow is not null).ToList();

        medVindu.Should().HaveCount(2);
        medVindu.Should().AllSatisfy(x =>
            x.Behaviors.Should().BeNullOrEmpty("sesongen er hele kriteriet for disse"));

        medVindu.Single(x => x.ValidScientificName == "Emberiza rustica")
            .BreedingWindow.Should().Be(new BreedingWindow(6, 1, 7, 31));
        medVindu.Single(x => x.ValidScientificName == "Emberiza hortulana")
            .BreedingWindow.Should().Be(new BreedingWindow(5, 1, 6, 30));
    }

    /// <summary>
    /// 25 av 27 er betinget av hekking eller mulig hekking. De to unntakene er artene
    /// med hekkevindu og huldrestry, som ikke har atferdsbetingelse.
    /// </summary>
    [Fact]
    public void Atferdsbetingelsene_stemmer_med_artskart2()
    {
        var medAtferd = SensitiveSpeciesRules.Alle.Where(x => x.Behaviors is { Count: > 0 }).ToList();

        medAtferd.Should().HaveCount(24);
        medAtferd.Should().AllSatisfy(x => x.Behaviors.Should().BeEquivalentTo(
            new[] { SensitiveBehavior.Reproductive, SensitiveBehavior.PossibleReproductive }));

        SensitiveSpeciesRules.Alle.Where(x => x.Behaviors is null or { Count: 0 })
            .Select(x => x.ValidScientificName)
            .Should().BeEquivalentTo("Emberiza rustica", "Emberiza hortulana", "Erioderma pedicellatum");
    }

    /// <summary>De to artene som skjules helt — rutestørrelse 0 og kategori C.</summary>
    [Fact]
    public void Artene_som_skjules_helt()
    {
        SensitiveSpeciesRules.Alle.Where(x => x.CellSize == 0)
            .Should().AllSatisfy(x => x.AccessCategories.Should().Equal(AccessCategory.C))
            .And.HaveCount(2);

        SensitiveSpeciesRules.Alle.Where(x => x.CellSize == 0)
            .Select(x => x.ValidScientificName)
            .Should().BeEquivalentTo("Bubo scandiacus", "Anser erythropus");
    }

    [Fact]
    public void Match_finner_regelen_paa_artens_egen_navneid()
    {
        _regler.Match([4612]).Should().NotBeNull()
            .And.Subject.As<SpeciesSensitivity>().ValidScientificName.Should().Be("Bubo bubo");
    }

    /// <summary>
    /// Oppslaget tar HELE hierarkiet, så en regel treffer selv når artens egen id ikke
    /// er regelens — det er slik en regel på slekt fanger artene i den.
    /// </summary>
    [Fact]
    public void Match_finner_regelen_via_hierarkiet()
    {
        _regler.Match([999999, 48025, 888888]).Should().NotBeNull()
            .And.Subject.As<SpeciesSensitivity>().ValidScientificName.Should().Be("Canis lupus");
    }

    [Fact]
    public void Match_gir_null_naar_ingenting_treffer()
    {
        _regler.Match([1, 2, 3]).Should().BeNull();
        _regler.Match([]).Should().BeNull();
    }

    /// <summary>
    /// Første treff i listerekkefølge vinner, og rekkefølgen er eksplisitt. Artskart 2
    /// bruker `FirstOrDefault` over en `Dictionary`, der oppregningsrekkefølgen ikke er
    /// garantert — her er den definert.
    /// </summary>
    [Fact]
    public void Match_er_uavhengig_av_rekkefolgen_paa_navneidene()
    {
        var fram = _regler.Match([48025, 4612]);
        var bak = _regler.Match([4612, 48025]);

        fram.Should().Be(bak, "listerekkefolgen avgjor, ikke rekkefolgen paa id-ene");
        fram!.ValidScientificName.Should().Be("Canis lupus", "ulv star for hubro i lista");
    }
}
