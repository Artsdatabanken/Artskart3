extern alias workers;

using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using DatabaseUtfallssamler = workers::Artskart3.Workers.Import.DatabaseUtfallssamler;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Avvisningsloggen mot ekte SQL Server.
///
/// HVORFOR DEN MÅ VÆRE EN INTEGRASJONSTEST. Enhetstestene bruker
/// in-memory-provideren, og den håndhever verken <c>NOT NULL</c> eller
/// kolonnelengder. Alle de åtte kolonnene i <c>RejectedRecord</c> er <c>NOT NULL</c>,
/// og lengdene er oppgitt i BYTE i <c>sys.columns</c> — 800 der betyr 400 tegn.
/// Grensene i samleren sto først med byteverdiene, altså dobbelt så romslige som
/// kolonnene, og in-memory-testene gikk grønne på det. Bare en ekte base sier fra.
///
/// Og det er nettopp loggen som ikke har lov til å feile: en avvisning som ikke kan
/// lagres er et stille datatap med ett ekstra lag.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class AvvisningsloggIntegrationTests : IAsyncLifetime
{
    private const int NodeId = 9043;

    private readonly DatabaseFixture _db;
    private ArtskartDbContext _context = null!;

    public AvvisningsloggIntegrationTests(DatabaseFixture db) => _db = db;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        _context = new ArtskartDbContext(options);

        // Egen nodeid så testen ikke ser rader andre tester la igjen.
        //
        // BARNA FØRST. ProcessRecordResult peker på RejectedRecord med en
        // fremmednøkkel uten kaskade, så motsatt rekkefølge gir «The DELETE statement
        // conflicted with the REFERENCE constraint».
        await _context.Set<ProcessRecordResult>()
            .Where(x => x.RejectedRecord != null && x.RejectedRecord.SourceDataId == NodeId)
            .ExecuteDeleteAsync();
        await _context.Set<RejectedRecord>()
            .Where(x => x.SourceDataId == NodeId).ExecuteDeleteAsync();
        await _context.Set<DeletedItem>()
            .Where(x => x.ReplicationId == NodeId).ExecuteDeleteAsync();
    }

    public async Task DisposeAsync() => await _context.DisposeAsync();

    private DatabaseUtfallssamler Samler() =>
        new(_context, NodeId, TimeProvider.System, NullLogger.Instance);

    /// <summary>
    /// DEN AVGJØRENDE TESTEN. Verdier som er lengre enn hver kolonne, på alle feltene
    /// samtidig. Går den gjennom, holder grensene mot det faktiske skjemaet; er én av
    /// dem for romslig, feiler <c>SaveChanges</c> med «String or binary data would be
    /// truncated».
    /// </summary>
    [Fact]
    public async Task Lagrer_en_avvisning_der_hvert_felt_er_for_langt()
    {
        var samler = Samler();

        var post = CacheReadItem.Ok(1, new string('p', 900), new CacheRecord
        {
            NodeDatabaseID = NodeId,
            InstitutionCode = new string('i', 500),
            CollectionCode = new string('c', 500),
            CatalogNumber = new string('k', 500),
            OccurrenceID = new string('o', 500)
        });

        var utfall = new ImportRecordOutcome
        {
            Status = ImportRecordStatus.Rejected,
            Observation = new ImportedObservation { ProxyId = new string('x', 900) }
        };

        utfall.Errors.Add(ImportRecordResult.Rejected(
            RecordValidationCode.NoTaxonomicMatch,
            RecordNotificationCode.NotAbleToMatchTaxonomy,
            new string('f', 3000)));

        samler.RecordRejected(post, utfall);

        await samler.FlushAsync(CancellationToken.None);

        var rad = await _context.Set<RejectedRecord>().AsNoTracking()
            .Include(x => x.ProcessRecordResults)
            .SingleAsync(x => x.SourceDataId == NodeId);

        rad.ProcessRecordResults.Should().ContainSingle();
    }

    /// <summary>
    /// En ulesbar cache-rad har ingen observasjon og ingen kildefelt, så alle de
    /// <c>NOT NULL</c>-kolonnene må fylles av samleren selv. Den stien er lett å glemme
    /// fordi den sjelden treffes.
    /// </summary>
    [Fact]
    public async Task Lagrer_en_ulesbar_rad_uten_kildefelt()
    {
        var samler = Samler();

        samler.RecordMalformed(CacheReadItem.Malformed(7, "urn:ugyldig", "JSON-en kunne ikke tolkes"));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await _context.Set<RejectedRecord>().AsNoTracking()
            .Include(x => x.ProcessRecordResults)
            .SingleAsync(x => x.SourceDataId == NodeId);

        rad.InstitutionCode.Should().BeEmpty("kolonnen er NOT NULL, og kilden ga ingenting");
        rad.CollectionCode.Should().BeEmpty();
        rad.TentativId.Should().StartWith("novalid:");
        rad.ProcessRecordResults.Single().ErrorContext.Should().Be("JSON-en kunne ikke tolkes");
    }

    [Fact]
    public async Task Lagrer_en_slettet_post()
    {
        var samler = Samler();

        samler.RecordDeleted(
            CacheReadItem.Ok(1, "urn:slettet", new CacheRecord { NodeDatabaseID = NodeId }),
            "urn:slettet");

        await samler.FlushAsync(CancellationToken.None);

        var rad = await _context.Set<DeletedItem>().AsNoTracking()
            .SingleAsync(x => x.ReplicationId == NodeId);

        rad.RecordId.Should().Be("urn:slettet");
    }

    /// <summary>
    /// FLERE RUNDER SKRIVER HVER RAD ÉN GANG. <c>FlushAsync</c> kalles per publisert
    /// runde, og en full node har mange — skrev den om igjen, ville loggen vokst
    /// kvadratisk.
    /// </summary>
    [Fact]
    public async Task To_runder_gir_to_rader()
    {
        var samler = Samler();

        for (var i = 0; i < 2; i++)
        {
            var utfall = new ImportRecordOutcome
            {
                Status = ImportRecordStatus.Rejected,
                Observation = new ImportedObservation { ProxyId = $"urn:{i}" }
            };

            utfall.Errors.Add(ImportRecordResult.Rejected(
                RecordValidationCode.CoordinateOutOfBounds, RecordNotificationCode.Ok, $"runde {i}"));

            samler.RecordRejected(
                CacheReadItem.Ok(i, $"urn:{i}", new CacheRecord { NodeDatabaseID = NodeId }), utfall);

            await samler.FlushAsync(CancellationToken.None);
        }

        var rader = await _context.Set<RejectedRecord>().AsNoTracking()
            .Where(x => x.SourceDataId == NodeId).ToListAsync();

        rader.Should().HaveCount(2);
        rader.Select(x => x.RecordId).Should().BeEquivalentTo(["urn:0", "urn:1"]);
    }
}
