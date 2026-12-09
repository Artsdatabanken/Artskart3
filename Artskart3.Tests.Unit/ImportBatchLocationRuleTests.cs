using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using FluentAssertions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Hvilken kildepost som eier lokalitetsraden når flere deler nøkkel.
///
/// Nøkkelen er node, øst, nord og presisjon — hele meter — så poster centimetere fra
/// hverandre deler rad, mens `Locality`, `LocationId`, lat/lon og `Geometry` kan være
/// ulike. Regelen er «mest informasjon vinner», og rekkefølgen skal aldri avgjøre.
/// </summary>
public class ImportBatchLocationRuleTests
{
    private const string Nøkkel = "39_260821_6642812_257";

    private static readonly GeometryFactory Fabrikk =
        new(new PrecisionModel(PrecisionModels.Floating), 25833);

    /// <summary>Et polygon med <paramref name="hjørner"/> hjørner langs en sirkel.</summary>
    private static Geometry Omriss(int hjørner, double radius = 100)
    {
        var punkter = new Coordinate[hjørner];

        for (var i = 0; i < hjørner - 1; i++)
        {
            var vinkel = 2 * Math.PI * i / (hjørner - 1);
            punkter[i] = new Coordinate(
                260821 + radius * Math.Cos(vinkel), 6642812 + radius * Math.Sin(vinkel));
        }

        punkter[hjørner - 1] = punkter[0].Copy();

        return Fabrikk.CreatePolygon(Fabrikk.CreateLinearRing(punkter));
    }

    private static Geometry Punkt() => Fabrikk.CreatePoint(new Coordinate(260821, 6642812));

    private static ImportedObservation Post(
        string proxyId,
        Geometry? geometri = null,
        string? navn = null,
        string? locationId = null)
    {
        return new ImportedObservation
        {
            ProxyId = proxyId,
            Location = new ImportedLocation
            {
                LookupId = Nøkkel,
                NodeId = 39,
                East = 260821,
                North = 6642812,
                CoordinatePrecision = 257,
                Geometry = geometri,
                Locality = navn,
                LocationId = locationId
            }
        };
    }

    private static ImportedLocation Vinner(params ImportedObservation[] poster)
    {
        var bunt = new ImportBatch();

        foreach (var post in poster) bunt.Add(post);

        return bunt.Locations.Should().HaveCount(1).And.Subject.Single();
    }

    [Fact]
    public void En_enslig_post_eier_raden()
    {
        Vinner(Post("a", Punkt(), "Demma")).Locality.Should().Be("Demma");
    }

    /// <summary>Et omriss bærer utstrekning et punkt ikke har.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Omriss_slaar_punkt_uansett_rekkefolge(bool omrissFørst)
    {
        var medOmriss = Post("b", Omriss(20));
        var medPunkt = Post("a", Punkt());

        var vinner = omrissFørst
            ? Vinner(medOmriss, medPunkt)
            : Vinner(medPunkt, medOmriss);

        vinner.Geometry!.NumPoints.Should().Be(20, "omrisset skal eie raden");
    }

    /// <summary>
    /// Det MÅLTE tilfellet: kilden har to omriss på samme lokalitet, 32 og 471 hjørner,
    /// og det detaljerte dekker et *mindre* areal. En arealregel ville valgt den grove.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Flest_hjorner_vinner_selv_om_arealet_er_mindre(bool detaljertFørst)
    {
        var grov = Post("a", Omriss(32, radius: 110));
        var detaljert = Post("b", Omriss(471, radius: 100));

        grov.Location!.Geometry!.Area.Should()
            .BeGreaterThan(detaljert.Location!.Geometry!.Area, "forutsetningen i testen");

        var vinner = detaljertFørst
            ? Vinner(detaljert, grov)
            : Vinner(grov, detaljert);

        vinner.Geometry!.NumPoints.Should().Be(471);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Posten_med_navn_vinner_over_den_uten(bool navngittFørst)
    {
        var medNavn = Post("b", Punkt(), navn: "Demma");
        var utenNavn = Post("a", Punkt());

        var vinner = navngittFørst ? Vinner(medNavn, utenNavn) : Vinner(utenNavn, medNavn);

        vinner.Locality.Should().Be("Demma");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Posten_med_locationId_vinner_over_den_uten(bool medIdFørst)
    {
        var medId = Post("b", Punkt(), navn: "Samme", locationId: "BA00002337");
        var utenId = Post("a", Punkt(), navn: "Samme");

        var vinner = medIdFørst ? Vinner(medId, utenId) : Vinner(utenId, medId);

        vinner.LocationId.Should().Be("BA00002337");
    }

    /// <summary>
    /// «Store Heggsjøen» mot «Lille Heggsjøen» — to steder i samme meterrute. Kilden sier
    /// ikke hvilket raden skal hete, så kriteriet er bare at utfallet er forutsigbart.
    ///
    /// TIE-BREAKET ER PÅ VERDI, ikke på ProxyId: Artskart 2 avgjør det samme mot raden
    /// som står i basen, og den har ingen ProxyId. «Lille» kommer før «Store» ordinalt.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Navneverdien_bryter_naar_alt_annet_er_likt(bool storeFørst)
    {
        var store = Post("b", Punkt(), navn: "Store Heggsjøen");
        var lille = Post("a", Punkt(), navn: "Lille Heggsjøen");

        var vinner = storeFørst ? Vinner(store, lille) : Vinner(lille, store);

        vinner.Locality.Should().Be("Lille Heggsjøen");
    }

    /// <summary>Er navnene like, avgjør id-verdien. Deretter lat, så lon.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Id_verdien_bryter_naar_navnene_er_like(bool høyFørst)
    {
        var høy = Post("a", Punkt(), navn: "Samme", locationId: "BA00002365");
        var lav = Post("b", Punkt(), navn: "Samme", locationId: "BA00002337");

        var vinner = høyFørst ? Vinner(høy, lav) : Vinner(lav, høy);

        vinner.LocationId.Should().Be("BA00002337");
    }

    /// <summary>
    /// GEOMETRI SLÅR NAVN. Den ene posten har omriss men ikke navn, den andre omvendt —
    /// og kriteriene er ordnet, så omrisset avgjør. Dokumentert fordi avveiningen er
    /// reell: navnet går tapt.
    /// </summary>
    [Fact]
    public void Omriss_rangerer_over_navn()
    {
        var vinner = Vinner(
            Post("a", Punkt(), navn: "Har navn"),
            Post("b", Omriss(20)));

        vinner.Geometry!.NumPoints.Should().Be(20);
        vinner.Locality.Should().BeNull();
    }

    /// <summary>
    /// Feltene flettes ikke — én post vinner alt. Kildene er selvmotsigende, og en
    /// fletting ville kombinert motsetninger fra flere poster i samme rad.
    /// </summary>
    [Fact]
    public void Felter_flettes_ikke_fra_flere_poster()
    {
        var vinner = Vinner(
            Post("a", Punkt(), navn: "Fra punktposten", locationId: "BA1"),
            Post("b", Omriss(20), navn: "Fra omrissposten"));

        vinner.Locality.Should().Be("Fra omrissposten");
        vinner.LocationId.Should().BeNull("vinneren hadde ingen id, og den hentes ikke fra taperen");
    }

    /// <summary>
    /// Utfallet skal ikke avhenge av rekkefølgen postene kommer i — det var hele
    /// problemet. Alle seks permutasjoner av tre poster gir samme vinner.
    /// </summary>
    [Fact]
    public void Alle_permutasjoner_gir_samme_vinner()
    {
        ImportedObservation[][] rekkefølger =
        [
            [Post("a", Punkt(), "A"), Post("b", Omriss(5), "B"), Post("c", Omriss(9), "C")],
            [Post("a", Punkt(), "A"), Post("c", Omriss(9), "C"), Post("b", Omriss(5), "B")],
            [Post("b", Omriss(5), "B"), Post("a", Punkt(), "A"), Post("c", Omriss(9), "C")],
            [Post("b", Omriss(5), "B"), Post("c", Omriss(9), "C"), Post("a", Punkt(), "A")],
            [Post("c", Omriss(9), "C"), Post("a", Punkt(), "A"), Post("b", Omriss(5), "B")],
            [Post("c", Omriss(9), "C"), Post("b", Omriss(5), "B"), Post("a", Punkt(), "A")]
        ];

        foreach (var rekkefølge in rekkefølger)
        {
            Vinner(rekkefølge).Locality.Should().Be("C", "flest hjørner vinner");
        }
    }

    /// <summary>
    /// Alle observasjonene skal fortsatt ligge i bunten — regelen gjelder bare hvilken
    /// LOKALITETSRAD som skrives, ikke hvilke poster som importeres.
    /// </summary>
    [Fact]
    public void Alle_observasjoner_beholdes()
    {
        var bunt = new ImportBatch();

        bunt.Add(Post("a", Punkt(), "A"));
        bunt.Add(Post("b", Omriss(20), "B"));
        bunt.Add(Post("c", Punkt(), "C"));

        bunt.Count.Should().Be(3);
        bunt.Locations.Should().HaveCount(1);
    }
}
