using Artskart3.Core.Application.Import.Sensitivity;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Hekkevinduet sammenligner måned og dag uten år. Vinduer som krysser nyttår må snus,
/// ellers treffer de aldri — og det er en feil som ikke gir utslag før en art med
/// vintersesong dukker opp.
/// </summary>
public class BreedingWindowTests
{
    /// <summary>1. mars til 30. juni — et vanlig vindu innenfor året.</summary>
    [Theory]
    [InlineData(3, 1, true, "første dag")]
    [InlineData(6, 30, true, "siste dag")]
    [InlineData(4, 15, true, "midt i")]
    [InlineData(2, 28, false, "dagen før")]
    [InlineData(7, 1, false, "dagen etter")]
    [InlineData(12, 24, false, "langt utenfor")]
    public void Vindu_innenfor_aaret(int måned, int dag, bool forventet, string hvorfor)
    {
        new BreedingWindow(3, 1, 6, 30)
            .Contains(new DateTime(2024, måned, dag))
            .Should().Be(forventet, hvorfor);
    }

    /// <summary>1. november til 15. februar — krysser nyttår.</summary>
    [Theory]
    [InlineData(11, 1, true, "første dag")]
    [InlineData(12, 31, true, "siste dag i året")]
    [InlineData(1, 1, true, "første dag i nytt år")]
    [InlineData(2, 15, true, "siste dag")]
    [InlineData(2, 16, false, "dagen etter")]
    [InlineData(10, 31, false, "dagen før")]
    [InlineData(6, 15, false, "midtsommer")]
    public void Vindu_som_krysser_nyttaar(int måned, int dag, bool forventet, string hvorfor)
    {
        new BreedingWindow(11, 1, 2, 15)
            .Contains(new DateTime(2024, måned, dag))
            .Should().Be(forventet, hvorfor);
    }

    /// <summary>Ett døgn langt vindu.</summary>
    [Theory]
    [InlineData(5, 17, true)]
    [InlineData(5, 16, false)]
    [InlineData(5, 18, false)]
    public void Vindu_paa_en_dag(int måned, int dag, bool forventet)
    {
        new BreedingWindow(5, 17, 5, 17)
            .Contains(new DateTime(2024, måned, dag))
            .Should().Be(forventet);
    }

    /// <summary>Året skal ikke ha noe å si — bare måned og dag.</summary>
    [Theory]
    [InlineData(1993)]
    [InlineData(2024)]
    [InlineData(2026)]
    public void Aaret_er_uten_betydning(int år)
    {
        new BreedingWindow(3, 1, 6, 30)
            .Contains(new DateTime(år, 4, 15))
            .Should().BeTrue();
    }

    /// <summary>29. februar finnes bare i skuddår, men regelen er måned/dag.</summary>
    [Fact]
    public void Skuddaarsdagen_treffer_et_vindu_som_dekker_den()
    {
        new BreedingWindow(2, 1, 3, 31)
            .Contains(new DateTime(2024, 2, 29))
            .Should().BeTrue();
    }

    [Fact]
    public void Uten_dato_er_svaret_nei()
    {
        new BreedingWindow(1, 1, 12, 31).Contains(null).Should().BeFalse(
            "uten dato kan vi ikke vite om funnet er i hekketiden");
    }
}
