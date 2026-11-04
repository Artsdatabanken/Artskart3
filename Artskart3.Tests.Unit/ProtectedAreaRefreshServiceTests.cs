extern alias workers;

using System.Runtime.CompilerServices;
using Artskart3.Core.Application.Areas;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using ProtectedAreaOptions = workers::Artskart3.Workers.Areas.ProtectedAreaOptions;
using ProtectedAreaRefreshService = workers::Artskart3.Workers.Areas.ProtectedAreaRefreshService;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Oppdateringen av verneområder: hva som skrives, hva som ikke skrives, og hva som
/// merkes historisk.
/// </summary>
public class ProtectedAreaRefreshServiceTests
{
    private const int Verneområde = 3;
    private static readonly DateTime Gammelt = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed class FakeKilde : IProtectedAreaSource
    {
        private readonly IReadOnlyList<ProtectedArea> _områder;

        public FakeKilde(params ProtectedArea[] områder) => _områder = områder;

        public async IAsyncEnumerable<IReadOnlyList<ProtectedArea>> ReadAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;

            if (_områder.Count > 0) yield return _områder;
        }
    }

    private static ArtskartDbContext Base() =>
        new(new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static ProtectedAreaRefreshService Tjeneste(ArtskartDbContext db, IProtectedAreaSource kilde) =>
        new(kilde, db, new ProtectedAreaOptions(), NullLogger<ProtectedAreaRefreshService>.Instance);

    /// <summary>Et kvadrat, merket med oppgitt SRID.</summary>
    private static Geometry Kvadrat(int srid)
    {
        var fabrikk = new GeometryFactory(new PrecisionModel(PrecisionModels.Floating), srid);

        return fabrikk.CreatePolygon(fabrikk.CreateLinearRing(
        [
            new Coordinate(0, 0), new Coordinate(10, 0),
            new Coordinate(10, 10), new Coordinate(0, 10), new Coordinate(0, 0)
        ]));
    }

    private static ProtectedArea Område(string fid, string navn) =>
        new(fid, navn, Kvadrat(CoordinateSystems.Etrs89UtmZone33N), "0,0,10,10");

    private static Area Rad(string fid, string navn, int srid)
    {
        var omriss = Kvadrat(srid);

        return new Area
        {
            Fid = fid,
            Name = navn,
            AreaTypeId = Verneområde,
            ZoomLevel = 0,
            WktPolygon = omriss,
            Centroid = omriss.Centroid,
            Bbox = "0,0,10,10",
            IsCurrent = true,
            SyncDateTime = Gammelt,
            TimeStamp = Gammelt,
            DocumentId = "Areas/vern_" + fid,
            ParentFid = string.Empty
        };
    }

    [Fact]
    public async Task Legger_inn_et_nytt_omraade()
    {
        await using var db = Base();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Nytt"))).RefreshAsync();

        resultat.Nye.Should().Be(1);
        resultat.Lest.Should().Be(1);

        var rad = await db.Areas.SingleAsync();
        rad.Fid.Should().Be("Naturbase VV1");
        rad.AreaTypeId.Should().Be(Verneområde);
        rad.IsCurrent.Should().BeTrue();
        rad.WktPolygon!.SRID.Should().Be(CoordinateSystems.Etrs89UtmZone33N);
    }

    /// <summary>
    /// Uendret område skal ikke skrives. SyncDateTime forteller når området sist ENDRET
    /// seg, ikke når jobben sist kjørte.
    /// </summary>
    [Fact]
    public async Task Roerer_ikke_et_uendret_omraade()
    {
        await using var db = Base();
        db.Areas.Add(Rad("Naturbase VV1", "Uendret", CoordinateSystems.Etrs89UtmZone33N));
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Uendret"))).RefreshAsync();

        resultat.Endret.Should().Be(0);
        resultat.Nye.Should().Be(0);
        (await db.Areas.SingleAsync()).SyncDateTime.Should().Be(Gammelt);
    }

    /// <summary>Navnebytter er en av endringene jobben finnes for å plukke opp.</summary>
    [Fact]
    public async Task Plukker_opp_navnebytte()
    {
        await using var db = Base();
        db.Areas.Add(Rad("Naturbase VV1", "Gammelt navn", CoordinateSystems.Etrs89UtmZone33N));
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Nytt navn"))).RefreshAsync();

        resultat.Endret.Should().Be(1);

        var rad = await db.Areas.SingleAsync();
        rad.Name.Should().Be("Nytt navn");
        rad.SyncDateTime.Should().NotBe(Gammelt);
    }

    /// <summary>
    /// EN RAD MED RIKTIGE KOORDINATER, MEN GAMMEL SRID-MERKELAPP, SKAL SKRIVES OM.
    /// EqualsExact ser bare på koordinatene, så uten en egen SRID-sjekk ville raden
    /// ligget merket 32633 for alltid — og blandede SRID-er i samme tabell gjør romlige
    /// operasjoner til NULL.
    /// </summary>
    [Fact]
    public async Task Skriver_om_en_rad_som_bare_har_feil_srid()
    {
        await using var db = Base();
        db.Areas.Add(Rad("Naturbase VV1", "Samme navn", 32633));
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Samme navn"))).RefreshAsync();

        resultat.Endret.Should().Be(1);
        (await db.Areas.SingleAsync()).WktPolygon!.SRID
            .Should().Be(CoordinateSystems.Etrs89UtmZone33N);
    }

    /// <summary>
    /// Et område som er forsvunnet fra kilden slettes ikke. En observasjon kan peke på et
    /// område som er opphevet.
    /// </summary>
    [Fact]
    public async Task Merker_et_forsvunnet_omraade_historisk_uten_aa_slette()
    {
        await using var db = Base();
        db.Areas.Add(Rad("Naturbase VV1", "Beholdes", CoordinateSystems.Etrs89UtmZone33N));
        db.Areas.Add(Rad("Naturbase VV2", "Opphevet", CoordinateSystems.Etrs89UtmZone33N));
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Beholdes"))).RefreshAsync();

        resultat.Historiske.Should().Be(1);

        (await db.Areas.CountAsync()).Should().Be(2, "historiske områder beholdes");
        (await db.Areas.SingleAsync(x => x.Fid == "Naturbase VV2")).IsCurrent.Should().BeFalse();
        (await db.Areas.SingleAsync(x => x.Fid == "Naturbase VV1")).IsCurrent.Should().BeTrue();
    }

    /// <summary>
    /// SIKRING MOT Å TØMME TABELLEN. Svarer tjenesten med null områder, er det en feil
    /// hos den og ikke et vedtak om å oppheve alt vern i Norge.
    /// </summary>
    [Fact]
    public async Task Merker_ingenting_historisk_naar_kilden_er_tom()
    {
        await using var db = Base();
        db.Areas.Add(Rad("Naturbase VV1", "Beholdes", CoordinateSystems.Etrs89UtmZone33N));
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde()).RefreshAsync();

        resultat.Lest.Should().Be(0);
        resultat.Historiske.Should().Be(0);
        (await db.Areas.SingleAsync()).IsCurrent.Should().BeTrue();
    }

    /// <summary>Et område som er kommet tilbake i kilden skal bli gjeldende igjen.</summary>
    [Fact]
    public async Task Gjenoppliver_et_omraade_som_er_kommet_tilbake()
    {
        await using var db = Base();
        var rad = Rad("Naturbase VV1", "Tilbake", CoordinateSystems.Etrs89UtmZone33N);
        rad.IsCurrent = false;
        db.Areas.Add(rad);
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Tilbake"))).RefreshAsync();

        resultat.Endret.Should().Be(1);
        (await db.Areas.SingleAsync()).IsCurrent.Should().BeTrue();
    }

    /// <summary>Andre områdetyper har en annen kilde og skal ikke røres.</summary>
    [Fact]
    public async Task Roerer_ikke_andre_omraadetyper()
    {
        await using var db = Base();
        var kommune = Rad("3301", "En kommune", CoordinateSystems.Etrs89UtmZone33N);
        kommune.AreaTypeId = 1;
        db.Areas.Add(kommune);
        await db.SaveChangesAsync();

        var resultat = await Tjeneste(db, new FakeKilde(Område("Naturbase VV1", "Vern"))).RefreshAsync();

        resultat.Historiske.Should().Be(0, "kommunen er ikke et verneområde som er forsvunnet");
        (await db.Areas.SingleAsync(x => x.Fid == "3301")).IsCurrent.Should().BeTrue();
    }
}
