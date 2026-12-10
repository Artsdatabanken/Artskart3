using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Sensitivity;
using FluentAssertions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Maskeringsrutenettet. Tallene er målt mot Artskart 2s data og kode: origo
/// (-216000, 6326000), og alle 118 128 ruter i <c>Maskeringsruter_*</c> ligger på det
/// gitteret.
/// </summary>
public class MaskingGridServiceTests
{
    private static readonly GeometryFactory Fabrikk =
        new(new PrecisionModel(PrecisionModels.Floating), CoordinateSystems.Etrs89UtmZone33N);

    private sealed class TomtRutenett : IMaskingGridSource
    {
        public IReadOnlyList<Geometry> LoadCells(int cellSizeKm) => [];
    }

    private sealed class FastRutenett(params Geometry[] ruter) : IMaskingGridSource
    {
        public int Kall { get; private set; }

        public IReadOnlyList<Geometry> LoadCells(int cellSizeKm)
        {
            Kall++;

            return ruter;
        }
    }

    /// <summary>En rute med nedre venstre hjørne i (øst, nord).</summary>
    private static Geometry Rute(int øst, int nord, int km)
    {
        var s = km * 1000;

        return Fabrikk.CreatePolygon(Fabrikk.CreateLinearRing(
        [
            new Coordinate(øst, nord), new Coordinate(øst + s, nord),
            new Coordinate(øst + s, nord + s), new Coordinate(øst, nord + s),
            new Coordinate(øst, nord)
        ]));
    }

    /// <summary>
    /// Punktet fra importloggen, der jeg målte rutenettet i basen:
    /// 717 046 / 7 707 047 ligger i ruten 716 000–720 000 / 7 706 000–7 710 000, med
    /// senter 718 000 / 7 708 000.
    /// </summary>
    [Fact]
    public void Beregnet_rute_treffer_den_maalte()
    {
        var celle = new MaskingGridService(new TomtRutenett()).GetCell(717046, 7707047, 4);

        celle.CentreEast.Should().Be(718000);
        celle.CentreNorth.Should().Be(7708000);
        celle.FromGridTable.Should().BeFalse("rutenettet var tomt");
        celle.Polygon.EnvelopeInternal.MinX.Should().Be(716000);
        celle.Polygon.EnvelopeInternal.MaxY.Should().Be(7710000);
    }

    /// <summary>
    /// Presisjonen er halve diagonalen, avkortet. 2 828 for 4 km og 35 355 for 50 km er
    /// målt i Artskart 2s data.
    /// </summary>
    [Theory]
    [InlineData(4, 2828)]
    [InlineData(8, 5656)]
    [InlineData(16, 11313)]
    [InlineData(50, 35355)]
    public void Presisjonen_er_halve_diagonalen(int km, int forventet)
    {
        MaskingGridService.HalveDiagonalen(km).Should().Be(forventet);
        new MaskingGridService(new TomtRutenett()).GetCell(500000, 7000000, km)
            .PrecisionInMeters.Should().Be(forventet);
    }

    /// <summary>Et punkt på gitteret skal havne i ruten som starter der, ikke den før.</summary>
    [Fact]
    public void Punkt_paa_gitterlinjen_hoerer_til_ruten_som_starter_der()
    {
        var celle = new MaskingGridService(new TomtRutenett()).GetCell(-216000, 6326000, 4);

        celle.Polygon.EnvelopeInternal.MinX.Should().Be(-216000);
        celle.Polygon.EnvelopeInternal.MinY.Should().Be(6326000);
        celle.CentreEast.Should().Be(-214000);
    }

    [Fact]
    public void Rutenettet_brukes_naar_det_dekker_punktet()
    {
        var kilde = new FastRutenett(Rute(716000, 7706000, 4));
        var celle = new MaskingGridService(kilde).GetCell(717046, 7707047, 4);

        celle.FromGridTable.Should().BeTrue();
        celle.CentreEast.Should().Be(718000);
        celle.CentreNorth.Should().Be(7708000);
    }

    /// <summary>
    /// Dekker ikke rutenettet punktet, beregnes ruten. Artskart 2 gjør det samme, men
    /// stille — her er <see cref="MaskingCell.FromGridTable"/> der for å kunne logge det.
    /// </summary>
    [Fact]
    public void Faller_tilbake_paa_beregnet_rute_utenfor_dekning()
    {
        var kilde = new FastRutenett(Rute(0, 6400000, 4));
        var celle = new MaskingGridService(kilde).GetCell(717046, 7707047, 4);

        celle.FromGridTable.Should().BeFalse();
        celle.CentreEast.Should().Be(718000);
    }

    /// <summary>
    /// Over 16 km finnes ingen tabell, så ruten beregnes uten at kilden spørres.
    /// </summary>
    [Fact]
    public void Stoerrelser_over_16_km_slaar_ikke_opp_i_tabellen()
    {
        var kilde = new FastRutenett(Rute(716000, 7706000, 4));

        var celle = new MaskingGridService(kilde).GetCell(717046, 7707047, 50);

        celle.FromGridTable.Should().BeFalse();
        kilde.Kall.Should().Be(0, "ingen tabell finnes for 50 km");
    }

    /// <summary>Rutene lastes én gang per størrelse, ikke per oppslag.</summary>
    [Fact]
    public void Rutene_lastes_en_gang()
    {
        var kilde = new FastRutenett(Rute(716000, 7706000, 4));
        var tjeneste = new MaskingGridService(kilde);

        for (var i = 0; i < 50; i++) tjeneste.GetCell(717046, 7707047, 4);

        kilde.Kall.Should().Be(1);
    }

    /// <summary>
    /// Rutestørrelse 0 betyr skjul, og da skal det ikke slås opp en rute i det hele tatt.
    /// Et oppslag her er en programmeringsfeil, ikke en datafeil.
    /// </summary>
    [Fact]
    public void Rutestorrelse_null_er_en_feil()
    {
        var kall = () => new MaskingGridService(new TomtRutenett()).GetCell(500000, 7000000, 0);

        kall.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Nabopunkter på hver side av en rutegrense havner i ulike ruter, med sentre 4 km
    /// fra hverandre. Det er en iboende egenskap ved rutenettsnapping, og den er
    /// kontraintuitiv nok til å stå som en test.
    /// </summary>
    [Fact]
    public void Naboer_over_en_rutegrense_havner_i_ulike_ruter()
    {
        var tjeneste = new MaskingGridService(new TomtRutenett());

        var vest = tjeneste.GetCell(719999, 7707047, 4);
        var øst = tjeneste.GetCell(720000, 7707047, 4);

        vest.CentreEast.Should().Be(718000);
        øst.CentreEast.Should().Be(722000);
    }
}
