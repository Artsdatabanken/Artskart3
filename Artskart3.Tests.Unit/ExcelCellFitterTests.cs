using Artskart3.Core.Application.Services;
using FluentAssertions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Tester at for lange verdier faktisk kommer ned i en Excel-celle, og at
/// geometrier forenkles i stedet for å avkortes.
/// </summary>
public class ExcelCellFitterTests
{
    private const int Grense = ExportColumnRegistry.ExcelMaxCellLength;

    private static readonly GeometryFactory GeometryFactory = new(new PrecisionModel(), 25833);

    [Fact]
    public void KortGeometri_RoresIkke()
    {
        var geometry = GeometryFactory.CreatePoint(new Coordinate(500000, 7000000));
        var wkt = geometry.AsText();

        var (resultat, merknad) = ExcelCellFitter.FitGeometry(geometry, wkt);

        resultat.Should().Be(wkt);
        merknad.Should().BeNull("en geometri som får plass skal ikke merkes som forenklet");
    }

    [Fact]
    public void LangLinje_ForenklesTilDenFarPlass()
    {
        var geometry = Elv(punkter: 30000);
        var wkt = geometry.AsText();

        wkt.Length.Should().BeGreaterThan(Grense, "testen sier ingenting hvis geometrien alt får plass");

        var (resultat, merknad) = ExcelCellFitter.FitGeometry(geometry, wkt);

        resultat.Length.Should().BeLessThanOrEqualTo(Grense);
        resultat.Should().StartWith("LINESTRING");
        merknad.Should().Contain("Forenklet").And.Contain("CSV-filen");
    }

    [Fact]
    public void ForenkletPolygon_ErFortsattGyldig()
    {
        // Eksporten finnes for at folk skal kunne åpne geometrien i et kartprogram.
        // En ugyldig geometri er verre enn en grov.
        var geometry = Sirkel(punkter: 40000, radius: 50000);
        var wkt = geometry.AsText();

        wkt.Length.Should().BeGreaterThan(Grense);

        var (resultat, _) = ExcelCellFitter.FitGeometry(geometry, wkt);

        resultat.Length.Should().BeLessThanOrEqualTo(Grense);

        var lest = new NetTopologySuite.IO.WKTReader(GeometryFactory.GeometryServices).Read(resultat);
        lest.IsValid.Should().BeTrue();
        lest.OgcGeometryType.Should().Be(OgcGeometryType.Polygon);
    }

    [Fact]
    public void GeometriUtenObjekt_GirTomCelleOgForklaring()
    {
        var (resultat, merknad) = ExcelCellFitter.FitGeometry(null, new string('x', Grense + 1));

        resultat.Should().BeEmpty();
        merknad.Should().Contain("Bruk CSV-filen");
    }

    [Fact]
    public void KortTekst_RoresIkke()
    {
        ExcelCellFitter.Truncate("kort").Should().Be("kort");
    }

    [Fact]
    public void TekstPaGrensen_RoresIkke()
    {
        var tekst = new string('x', Grense);

        ExcelCellFitter.Truncate(tekst).Should().Be(tekst);
    }

    [Fact]
    public void ForLangTekst_AvkortesTilGrensenOgPekerPaCsv()
    {
        var resultat = ExcelCellFitter.Truncate(new string('x', Grense + 5000));

        resultat.Length.Should().Be(Grense);
        resultat.Should().EndWith("[avkortet, se CSV-filen]");
    }

    [Fact]
    public void Avkorting_DelerIkkeSurrogatpar()
    {
        var kuttpunkt = Grense - "… [avkortet, se CSV-filen]".Length;
        // Emojien starter på siste tegn før kuttet, så et naivt kutt ville tatt bare det høye surrogatet.
        var tekst = new string('x', kuttpunkt - 1) + "🐟" + new string('x', 5000);

        var resultat = ExcelCellFitter.Truncate(tekst);

        resultat.Length.Should().BeLessThanOrEqualTo(Grense);
        resultat.Should().NotContain("\uD83D", "et ensomt høyt surrogat er ugyldig tekst");
        resultat.Should().EndWith("[avkortet, se CSV-filen]");
    }

    [Fact]
    public void Lokalitet_GirFullWktTilCsvOgForenkletTilExcel()
    {
        var geometry = Elv(punkter: 30000);

        var lokalitet = ExportLocationData.Create(null, null, null, geometry);

        lokalitet.GeometryWkt.Should().Be(geometry.AsText(), "CSV-en skal alltid få den fulle geometrien");
        lokalitet.ExcelGeometryWkt!.Length.Should().BeLessThanOrEqualTo(Grense);
        lokalitet.ExcelGeometryNote.Should().Contain("Forenklet");
    }

    [Fact]
    public void LokalitetSomFarPlass_HarIngenMerknad()
    {
        var geometry = GeometryFactory.CreatePoint(new Coordinate(500000, 7000000));

        var lokalitet = ExportLocationData.Create(null, null, null, geometry);

        lokalitet.ExcelGeometryWkt.Should().Be(lokalitet.GeometryWkt);
        lokalitet.ExcelGeometryNote.Should().BeNull();
    }

    [Fact]
    public void LokalitetUtenGeometri_HarTommeGeometrifelt()
    {
        var lokalitet = ExportLocationData.Create("Bodø", null, null, null);

        lokalitet.GeometryWkt.Should().BeNull();
        lokalitet.ExcelGeometryWkt.Should().BeNull();
        lokalitet.ExcelGeometryNote.Should().BeNull();
    }

    /// <summary>Lang, buktende linje — en elvestrekning i miniatyr.</summary>
    private static Geometry Elv(int punkter)
    {
        var koordinater = new Coordinate[punkter];
        for (var i = 0; i < punkter; i++)
        {
            koordinater[i] = new Coordinate(500000 + i * 1.7, 7000000 + Math.Sin(i / 50.0) * 300);
        }

        return GeometryFactory.CreateLineString(koordinater);
    }

    private static Geometry Sirkel(int punkter, double radius)
    {
        var koordinater = new Coordinate[punkter + 1];
        for (var i = 0; i < punkter; i++)
        {
            var vinkel = 2 * Math.PI * i / punkter;
            koordinater[i] = new Coordinate(
                500000 + Math.Cos(vinkel) * radius,
                7000000 + Math.Sin(vinkel) * radius);
        }

        koordinater[punkter] = koordinater[0];

        return GeometryFactory.CreatePolygon(koordinater);
    }
}
