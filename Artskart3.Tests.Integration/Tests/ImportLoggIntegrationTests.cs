using System.Text.Json;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Kjøringsloggen mot ekte SQL Server. Fase 9.
///
/// HVORFOR INTEGRASJONSTEST. Ni av kolonnene i <c>ImportLog</c> er <c>NOT NULL</c>, og
/// <c>SerializedObject</c> er en av dem — raden settes inn med tom streng og oppdateres
/// når Id-en er kjent, så rekkefølgen må virke mot en base som håndhever det.
/// In-memory-provideren gjør ikke det, slik avvisningsloggen viste.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class ImportLoggIntegrationTests
{
    private readonly DatabaseFixture _db;

    public ImportLoggIntegrationTests(DatabaseFixture db) => _db = db;

    private static ImportNodeResult Node(int nodeId, int lest, int importert, int avvist, int slettet) =>
        new(
            NodeId: nodeId,
            Read: lest,
            Imported: importert,
            Rejected: avvist,
            Deleted: slettet,
            DeletedWithoutIdentity: 0,
            Malformed: 0,
            Unchanged: 0,
            Rounds: 1,
            Locations: 0,
            Elapsed: TimeSpan.FromMinutes(1));

    private ArtskartDbContext Kontekst()
    {
        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        return new ArtskartDbContext(valg);
    }

    /// <summary>
    /// Kjører lagringen i en transaksjon som rulles tilbake, og gir raden slik den sto
    /// i basen.
    /// </summary>
    private async Task<ImportLog> Lagre(ImportRunLog kjøring)
    {
        await using var context = Kontekst();
        await using var transaksjon = await context.Database.BeginTransactionAsync();

        var lager = new EfImportLogStore(context, NullLogger<EfImportLogStore>.Instance);

        await lager.LagreAsync(kjøring, CancellationToken.None);

        var rad = await context.Set<ImportLog>().AsNoTracking()
            .OrderByDescending(x => x.Id).FirstAsync();

        await transaksjon.RollbackAsync();

        return rad;
    }

    /// <summary>
    /// Runtime er MINUTTER. Feilen er usynlig i små tall, så testen bruker et spenn der
    /// sekunder og minutter ikke kan forveksles: to timer er 120, ikke 7 200.
    /// </summary>
    [Fact]
    public async Task Runtime_er_minutter()
    {
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var rad = await Lagre(new ImportRunLog(
            start, start.AddHours(2), [43], [Node(43, 10, 10, 0, 0)], []));

        rad.Runtime.Should().BeApproximately(120d, 0.01);
    }

    [Fact]
    public async Task Summerer_over_nodene()
    {
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var rad = await Lagre(new ImportRunLog(
            start,
            start.AddMinutes(30),
            [43, 68],
            [Node(43, 100, 90, 7, 3), Node(68, 50, 45, 4, 1)],
            []));

        rad.SumRecordsProcessed.Should().Be(150);
        rad.SumNewRecordsImported.Should().Be(135);
        rad.SumRecordsRejected.Should().Be(11);
        rad.SumRecordsDeleted.Should().Be(4);

        // Artskart 2 fyller den aldri: 0 i alle 615 rader i gullbasen.
        rad.SumUpdatedRecords.Should().Be(0);
    }

    /// <summary>
    /// Konstantene er ikke valgt av oss — de er målt i gullbasen, der de står likt i hver
    /// eneste av de 615 radene.
    /// </summary>
    [Fact]
    public async Task Modusfeltene_speiler_artskart_2()
    {
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var rad = await Lagre(new ImportRunLog(
            start, start.AddMinutes(1), [43], [Node(43, 1, 1, 0, 0)], []));

        rad.ModeCommand.Should().Be(1);

        // ImportServiceProcessMode.Normal. Riggens rader staar paa 2, ReprocessNoHash,
        // men det er en maalemodus og ikke driftsmodusen var.
        rad.ModeProcessMode.Should().Be(0);
        rad.ModePartitionYear.Should().Be(2008);
        rad.ModeSensitiveRecords.Should().BeFalse();
        rad.ModeFilePath.Should().BeNull();
        rad.ModeDataset.Should().BeNull();
    }

    /// <summary>
    /// <c>SerializedObject</c> bærer Id-en sin i Artskart 2, så raden må settes inn før
    /// den serialiseres. Her feiler testen hvis rekkefølgen snus.
    /// </summary>
    [Fact]
    public async Task Serialisert_objekt_barer_sin_egen_id()
    {
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var rad = await Lagre(new ImportRunLog(
            start, start.AddMinutes(5), [43], [Node(43, 20, 20, 0, 0)], []));

        using var dokument = JsonDocument.Parse(rad.SerializedObject);

        dokument.RootElement.GetProperty("Id").GetInt32().Should().Be(rad.Id);
        dokument.RootElement.GetProperty("ProcessedSourceDatabaseCount").GetInt32().Should().Be(1);
        dokument.RootElement.GetProperty("Runtime").GetDouble().Should().BeApproximately(5d, 0.01);
        dokument.RootElement.GetProperty("Mode").GetProperty("Ids")
            .EnumerateArray().Select(x => x.GetInt32()).Should().Equal(43);
    }

    /// <summary>
    /// En node som feiler returneres ikke i resultatlista, så uten dette ville sporet
    /// etter den bare ligget i loggfilen. Artskart 2 legger den i
    /// <c>ProcessDataSourceErrors</c> med <c>ImportResult</c> 3 — slik i alle 68 rader
    /// som har feltet.
    /// </summary>
    [Fact]
    public async Task Noder_som_feiler_havner_i_det_serialiserte_objektet()
    {
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var rad = await Lagre(new ImportRunLog(
            start,
            start.AddMinutes(10),
            [43, 1010],
            [Node(43, 10, 10, 0, 0)],
            [new ImportNodeFailure(1010, "Artsobservasjoner 2", "The underlying provider failed on Open.", start.AddMinutes(9))]));

        using var dokument = JsonDocument.Parse(rad.SerializedObject);

        var feil = dokument.RootElement.GetProperty("ProcessDataSourceErrors").EnumerateArray().Single();

        feil.GetProperty("DataSourceId").GetInt32().Should().Be(1010);
        feil.GetProperty("DataSourceName").GetString().Should().Be("Artsobservasjoner 2");
        feil.GetProperty("ErrorMessage").GetString().Should().Contain("failed on Open");
        feil.GetProperty("ImportResult").GetInt32().Should().Be(3);

        // Noden som feilet skal ikke telles som behandlet, men den skal være i Mode.Ids.
        dokument.RootElement.GetProperty("ProcessedSourceDatabaseCount").GetInt32().Should().Be(1);
        dokument.RootElement.GetProperty("Mode").GetProperty("Ids")
            .EnumerateArray().Select(x => x.GetInt32()).Should().Equal(43, 1010);
    }

    /// <summary>
    /// Loggen er en logg. En kjøring som gikk bra skal ikke rapporteres som feilet fordi
    /// sporet ikke kunne skrives — postene er allerede committet.
    /// </summary>
    [Fact]
    public async Task Kaster_ikke_nar_skrivingen_feiler()
    {
        await using var context = Kontekst();
        await context.DisposeAsync();

        var lager = new EfImportLogStore(context, NullLogger<EfImportLogStore>.Instance);
        var start = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);

        var handling = async () => await lager.LagreAsync(
            new ImportRunLog(start, start.AddMinutes(1), [43], [Node(43, 1, 1, 0, 0)], []),
            CancellationToken.None);

        await handling.Should().NotThrowAsync();
    }
}
