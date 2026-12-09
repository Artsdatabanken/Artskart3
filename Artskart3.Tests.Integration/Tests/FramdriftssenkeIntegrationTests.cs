extern alias workers;

using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using DatabaseImportProgressSink = workers::Artskart3.Workers.Import.DatabaseImportProgressSink;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Skrivingen av resumemerket til <c>dbo.ImportProgress</c>.
///
/// HVORFOR DEN FINNES. Nulldagskjøringen 29. november fikk to samtidige importjobber, og
/// den gamle les-så-legg-til-veien i senken veltet: begge leste null, begge la til, den
/// andre <c>SaveChanges</c> brøt primærnøkkelen, og den tilføyde instansen ble hengende i
/// endringssporeren. Fra da av kastet hver runde «cannot be tracked because another
/// instance with the same key value for {'NodeId'} is already being tracked». 133 noder
/// feilet slik.
///
/// HVORFOR INTEGRASJONSTEST. Hele rettelsen ER SQL-en — en <c>UPDATE</c> som akkumulerer
/// i basen, og en <c>INSERT</c> bare når ingen rad ble truffet. Det kan ikke måles uten
/// en ekte database, og det var nettopp fraværet av en slik test som lot feilen leve.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class FramdriftssenkeIntegrationTests
{
    private const int Node = 97001;

    private readonly DatabaseFixture _db;

    public FramdriftssenkeIntegrationTests(DatabaseFixture db) => _db = db;

    private static ImportRoundSummary Runde(int runde, int poster, int cacheRad) =>
        new(runde, poster, 0, TimeSpan.Zero, cacheRad, null, null, null);

    private sealed record Rigg(
        DatabaseImportProgressSink Senke,
        ArtskartDbContext Context,
        SqlConnection Tilkobling,
        SqlTransaction Transaksjon) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Transaksjon.RollbackAsync();
            await Context.DisposeAsync();
            await Tilkobling.DisposeAsync();
        }
    }

    private async Task<Rigg> Lag()
    {
        var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var senke = new DatabaseImportProgressSink(
            context, Node, TimeProvider.System, NullLogger.Instance);

        return new Rigg(senke, context, tilkobling, transaksjon);
    }

    private static async Task<(int Runde, int Poster, int CacheRad)?> Les(
        ArtskartDbContext context, int node)
    {
        var rad = await context.Set<ImportProgress>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.NodeId == node);

        return rad is null ? null : (rad.Round, rad.Observations, rad.LastCacheRowId);
    }

    [Fact]
    public async Task Forste_runde_setter_inn_raden()
    {
        await using var rigg = await Lag();

        await rigg.Senke.RoundPublishedAsync(Runde(1, 250_000, 4242), CancellationToken.None);

        var rad = await Les(rigg.Context, Node);

        rad.Should().NotBeNull();
        rad!.Value.Runde.Should().Be(1);
        rad.Value.Poster.Should().Be(250_000);
        rad.Value.CacheRad.Should().Be(4242);
    }

    /// <summary>
    /// POSTENE AKKUMULERES, DE OVERSKRIVES IKKE. Summen skal gjelde hele noden, også over
    /// en gjenopptakelse — og etter rettelsen skjer tillegget i basen
    /// (<c>Observations = Observations + @antall</c>), ikke i minnet. Settes den i minnet,
    /// taper to skrivere den ene summen.
    /// </summary>
    [Fact]
    public async Task Andre_runde_legger_til_framfor_a_overskrive()
    {
        await using var rigg = await Lag();

        await rigg.Senke.RoundPublishedAsync(Runde(1, 250_000, 100), CancellationToken.None);
        await rigg.Senke.RoundPublishedAsync(Runde(2, 180_000, 200), CancellationToken.None);

        var rad = await Les(rigg.Context, Node);

        rad!.Value.Poster.Should().Be(430_000, "summen skal gjelde hele noden");
        rad.Value.Runde.Should().Be(2);
        rad.Value.CacheRad.Should().Be(200);
    }

    /// <summary>
    /// DETTE ER TESTEN SOM ENKODER LEKSJONEN.
    ///
    /// En annen kjøring flytter merket mellom to av våre runder. Før rettelsen delte de to
    /// kjøringene raden i stillhet, og et <c>LastCacheRowId</c> fra den andres posisjon
    /// ville fått neste kjøring til å hoppe over alt fram til det — uten at noe radtall
    /// avslørte det. Nå skal noden stoppe med en forståelig feil.
    /// </summary>
    [Fact]
    public async Task Kaster_nar_en_annen_kjoring_har_rort_merket()
    {
        await using var rigg = await Lag();

        await rigg.Senke.RoundPublishedAsync(Runde(1, 250_000, 100), CancellationToken.None);

        // En annen importkjoring skriver samme rad.
        await rigg.Context.Database.ExecuteSqlRawAsync(
            "UPDATE dbo.ImportProgress SET Round = 99, LastCacheRowId = 999 WHERE NodeId = {0};",
            Node);

        var handling = async () =>
            await rigg.Senke.RoundPublishedAsync(Runde(2, 180_000, 200), CancellationToken.None);

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should()
                .Contain("ImportProgress").And
                .Contain("annen importkjoring");
    }

    /// <summary>
    /// GJENOPPTAKELSE SKAL IKKE KASTE. En node med en rad fra en AVBRUTT kjøring
    /// adopteres ved første skriving — runden i basen er ikke vår, og å kreve den ville
    /// gjort hver gjenopptakelse til en feil. Kravet gjelder fra andre skriving og utover.
    /// </summary>
    [Fact]
    public async Task Adopterer_rad_fra_en_avbrutt_kjoring()
    {
        await using var rigg = await Lag();

        await rigg.Context.Database.ExecuteSqlRawAsync("""
            INSERT INTO dbo.ImportProgress (NodeId, LastCacheRowId, Round, Observations, UpdatedAt)
            VALUES ({0}, 5000, 7, 1750000, SYSUTCDATETIME());
            """, Node);

        var handling = async () =>
            await rigg.Senke.RoundPublishedAsync(Runde(8, 250_000, 6000), CancellationToken.None);

        await handling.Should().NotThrowAsync();

        var rad = await Les(rigg.Context, Node);

        rad!.Value.Runde.Should().Be(8);
        rad.Value.Poster.Should().Be(2_000_000, "summen fra den avbrutte kjoringen skal bli med");
        rad.Value.CacheRad.Should().Be(6000);
    }
}
