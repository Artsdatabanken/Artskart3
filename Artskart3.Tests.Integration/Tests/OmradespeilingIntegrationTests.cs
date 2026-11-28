extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import.Writing;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using AreaDocument = workers::Artskart3.Workers.Areas.AreaDocument;
using AreaMirrorOptions = workers::Artskart3.Workers.Areas.AreaMirrorOptions;
using AreaRefreshService = workers::Artskart3.Workers.Areas.AreaRefreshService;
using IAreaSource = workers::Artskart3.Workers.Areas.IAreaSource;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Speilingen av områderegisteret inn i <c>dbo.Area</c>.
///
/// HVORFOR DEN TRENGS. Artskart 3 har ingen importsti for grunnregisteret, og uten
/// områder blir <c>LocationAreas</c> tomt — da virker verken områdefilteret,
/// fasettallene eller <c>Area.ObservationCount</c>.
///
/// HVORFOR INTEGRASJONSTEST. Geometri gjennom EF mot en ekte <c>geometry</c>-kolonne er
/// hele poenget: SRID-en må bli 25833, og NetTopologySuite-geometrien må kunne skrives.
/// Ingen in-memory-provider sier noe om det.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class OmradespeilingIntegrationTests
{
    private const int NyttOmrade = 99071;
    private const int FinnesAlt = 99072;

    private readonly DatabaseFixture _db;

    public OmradespeilingIntegrationTests(DatabaseFixture db) => _db = db;

    private sealed class Kilde(params AreaDocument[] områder) : IAreaSource
    {
        public string Describe() => "attrapp";

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(områder.Length);

        public Task<IReadOnlyList<AreaDocument>> ReadBatchAsync(
            int etterId, int antall, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AreaDocument>>(
                [.. områder.Where(x => x.Id > etterId).OrderBy(x => x.Id).Take(antall)]);
    }

    private static Geometry Flate(double x, double y)
    {
        var fabrikk = NetTopologySuite.NtsGeometryServices.Instance
            .CreateGeometryFactory(ImportStagingSchema.Srid);

        return fabrikk.ToGeometry(new Envelope(x, x + 1000, y, y + 1000));
    }

    private static AreaDocument Omrade(int id, string navn, Geometry geometri, bool gjeldende = true) =>
        new()
        {
            Id = id,
            Name = navn,
            Fid = $"fid-{id}",
            DocumentId = $"doc-{id}",
            ParentFid = string.Empty,
            AreaTypeId = 1,
            SyncDateTime = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            TimeStamp = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            Bbox = "0,0,1,1",
            IsCurrent = gjeldende,
            ZoomLevel = 5,
            WktPolygon = geometri,

        };

    /// <summary>
    /// Kjører speilingen i en transaksjon som rulles tilbake. Én node finnes alt i basen
    /// med en annen geometri, så oppdateringsveien måles.
    /// </summary>
    private async Task<(Dictionary<int, Area> Rader, int Nye, int Endrede, int GeometriEndret)>
        Speil(params AreaDocument[] områder)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        await using (var kommando = new SqlCommand($"""
            SET IDENTITY_INSERT dbo.Area ON;

            INSERT INTO dbo.Area
                (Id, DocumentId, Fid, Name, AreaTypeId, ParentFid, SyncDateTime, Bbox,
                 TimeStamp, IsCurrent, ZoomLevel, WktPolygon, CreatedAt, UpdatedAt, IsDeleted)
            VALUES ({FinnesAlt}, N'doc-gammel', N'fid-{FinnesAlt}', N'Gammelt navn', 1, N'',
                    SYSUTCDATETIME(), N'0,0,1,1', SYSUTCDATETIME(), 1, 5,
                    geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', {ImportStagingSchema.Srid}),
                    SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

            SET IDENTITY_INSERT dbo.Area OFF;
            """, tilkobling, transaksjon))
        {
            await kommando.ExecuteNonQueryAsync();
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var tjeneste = new AreaRefreshService(
            new Kilde(områder), context, new AreaMirrorOptions { BatchSize = 2 },
            NullLogger<AreaRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        var ider = områder.Select(x => x.Id).ToArray();

        var rader = await context.Set<Area>()
            .AsNoTracking()
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id);

        await transaksjon.RollbackAsync();

        return (rader, utfall.Added, utfall.Changed, utfall.GeometryChanged);
    }

    [Fact]
    public async Task Setter_inn_et_nytt_omrade_med_geometri()
    {
        var (rader, nye, _, _) = await Speil(Omrade(NyttOmrade, "Nytt", Flate(600000, 6600000)));

        nye.Should().Be(1);
        rader[NyttOmrade].Name.Should().Be("Nytt");
        rader[NyttOmrade].WktPolygon.Should().NotBeNull();
    }

    /// <summary>
    /// SRID-EN MÅ BLI VÅR. Kilden kan stå på 32633 der vi bruker 25833, og
    /// <c>STAsBinary()</c> bærer ikke SRID. Blir den feil, svarer alle romlige
    /// operasjoner NULL — ikke «nei» — og områdetilknytningen blir stille tom.
    /// </summary>
    [Fact]
    public async Task Geometrien_far_var_srid()
    {
        var (rader, _, _, _) = await Speil(Omrade(NyttOmrade, "Nytt", Flate(600000, 6600000)));

        rader[NyttOmrade].WktPolygon!.SRID.Should().Be(ImportStagingSchema.Srid);
    }

    [Fact]
    public async Task Oppdaterer_et_omrade_som_alt_fantes()
    {
        var (rader, nye, endrede, _) = await Speil(
            Omrade(FinnesAlt, "Nytt navn", Flate(600000, 6600000)));

        nye.Should().Be(0);
        endrede.Should().Be(1);
        rader[FinnesAlt].Name.Should().Be("Nytt navn");
    }

    /// <summary>
    /// ENDRET GEOMETRI MÅ TELLES. <c>LocationAreas</c> skrives av publiseringen per node,
    /// så en ny områdegeometri gjør koblingene til alt importerte lokaliteter foreldet —
    /// og ingenting oppdager det av seg selv. Svalbard-omleggingen sto for 99 460 av
    /// 99 473 LocationAreas-avvik i riggen.
    /// </summary>
    [Fact]
    public async Task Teller_omrader_som_har_endret_geometri()
    {
        var (_, _, _, geometriEndret) = await Speil(
            Omrade(FinnesAlt, "Gammelt navn", Flate(700000, 6700000)));

        geometriEndret.Should().Be(1);
    }

    [Fact]
    public async Task Teller_ikke_et_omrade_med_uendret_geometri()
    {
        // Samme geometri som såkornet skrev.
        var fabrikk = NetTopologySuite.NtsGeometryServices.Instance
            .CreateGeometryFactory(ImportStagingSchema.Srid);

        var uendret = fabrikk.ToGeometry(new Envelope(0, 10, 0, 10));

        var (_, _, _, geometriEndret) = await Speil(Omrade(FinnesAlt, "Gammelt navn", uendret));

        geometriEndret.Should().Be(0);
    }

    /// <summary>
    /// SAMME KONVOLUTT, ULIK FLATE. Konvolutt-sjekken er bare en hurtigvei, og de andre
    /// testene stopper der — de har ulike konvolutter. Her er den blind, så det er
    /// <c>EqualsTopologically</c> som må svare.
    ///
    /// Såkornet skriver kvadratet 0–10. Denne L-formen har samme omsluttende rektangel,
    /// men er en annen flate.
    /// </summary>
    [Fact]
    public async Task Teller_endring_nar_konvolutten_er_den_samme()
    {
        var fabrikk = NetTopologySuite.NtsGeometryServices.Instance
            .CreateGeometryFactory(ImportStagingSchema.Srid);

        var lForm = fabrikk.CreatePolygon(
        [
            new Coordinate(0, 0), new Coordinate(10, 0), new Coordinate(10, 4),
            new Coordinate(4, 4), new Coordinate(4, 10), new Coordinate(0, 10),
            new Coordinate(0, 0)
        ]);

        lForm.EnvelopeInternal.Should().Be(
            new Envelope(0, 10, 0, 10), "testen måler nettopp at konvolutten er lik");

        var (_, _, _, geometriEndret) = await Speil(Omrade(FinnesAlt, "Gammelt navn", lForm));

        geometriEndret.Should().Be(1);
    }

    /// <summary>
    /// Tom kilde er en feil, ikke et tomt register — et tomt områderegister ville gjort
    /// hele områdefilteret stille virkningsløst.
    /// </summary>
    [Fact]
    public async Task Tom_kilde_kaster()
    {
        var handling = async () => await Speil();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("tomt");
    }
}
