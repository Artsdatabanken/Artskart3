using Artskart3.Core.Application.Import;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Markeringen av noder for taksonomiomkjøring.
///
/// HVORFOR DEN TRENGS. Redigeringen av taksonomien lever i Artskart 2, som skriver til
/// RavenDB, så endringer kommer underveis. En slik endring rører verken cachens hash
/// eller prosessmotor-id-en — og dermed ville hopp-over-uendret hoppet over nøyaktig de
/// postene som nettopp fikk foreldet taksonkobling. <c>RetryTaxons</c> er modusen som
/// leser noden helt og tolker alt om.
///
/// HVORFOR INTEGRASJONSTEST. Oppslaget går fra endrede taksoner til berørte noder over
/// <c>Observation</c>, altså en spørring mot ekte data og ekte indekser. Og
/// <c>ImportState</c> har kolonner med sine egne krav.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class TaksonomiomkjoringIntegrationTests
{
    private const int NodeMedEndring = 9051;
    private const int NodeUtenEndring = 9052;
    private const int NodeDeaktivert = 9053;
    private const int NodeReindeks = 9054;

    private readonly DatabaseFixture _db;

    public TaksonomiomkjoringIntegrationTests(DatabaseFixture db) => _db = db;

    /// <summary>
    /// Fire noder med én observasjon hver. Tre av dem har posten på taksonet som
    /// «endres»; den fjerde ligger på et urørt takson.
    /// </summary>
    private static string Såkorn => $"""
        SET XACT_ABORT ON;

        DECLARE @endret int = (SELECT TOP 1 Id FROM dbo.Taxon ORDER BY Id);
        DECLARE @urort int = (SELECT TOP 1 Id FROM dbo.Taxon WHERE Id <> @endret ORDER BY Id);
        DECLARE @navn int = (SELECT TOP 1 Id FROM dbo.TaxonName ORDER BY Id);
        DECLARE @basis int = (SELECT TOP 1 Id FROM dbo.BasisOfRecord ORDER BY Id);
        DECLARE @gruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup ORDER BY Id);
        DECLARE @lok int = (SELECT TOP 1 Id FROM dbo.Location ORDER BY Id);

        INSERT INTO dbo.Observation
            (ProxyId, NodeId, LocationId, TaxonId, MatchedScientificNameId, TaxonGroupId,
             DateLastModified, DateTimeRecordImported, DateTimeRecordProcessed,
             BasisOfRecordId, Latitude, Longitude, East, North, HashCode, ProcessEngineId,
             RegistrationStatusId, HasErrors, HasAnnotations, HasMediaFiles,
             ChangedByAnnotation, Sensitive, Introduced, UncertainIdentification,
             HiddenByAnnotation, CreatedAt, UpdatedAt, IsDeleted)
        SELECT v.ProxyId, v.NodeId, @lok, v.TaxonId, @navn, @gruppe,
               SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(),
               @basis, 59.5, 10.5, 600000, 6600000, 0, 1,
               1, 0, 0, 0, 0, 0, 0, 0, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
        FROM (VALUES
            ('p/{NodeMedEndring}', {NodeMedEndring}, @endret),
            ('p/{NodeUtenEndring}', {NodeUtenEndring}, @urort),
            ('p/{NodeDeaktivert}', {NodeDeaktivert}, @endret),
            ('p/{NodeReindeks}', {NodeReindeks}, @endret)
        ) AS v(ProxyId, NodeId, TaxonId);

        -- Femten kolonner er NOT NULL i Artskart 2s skjema, inkludert tellerne og
        -- de fem datoene. In-memory-provideren håndhever ingen av dem.
        INSERT INTO dbo.ImportState
            (Id, UpdateMode, TrackDateOfLastRecordProcessed, DateLastProcessed,
             DateLastProcessedFinished, DateLastProcessedWithChangeInRecords,
             ReportedLastTrackDateInCache, ReportedTotalNumberOfRecordsInCache,
             ImportedNumberOfRecords, RejectedNumberOfRecords, LastRecordDateLastModified,
             GbifDataSetId, CreatedAt, UpdatedAt, IsDeleted)
        SELECT v.Id, v.UpdateMode, SYSUTCDATETIME(), SYSUTCDATETIME(),
               SYSUTCDATETIME(), SYSUTCDATETIME(),
               SYSUTCDATETIME(), 0,
               0, 0, SYSUTCDATETIME(),
               '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME(), SYSUTCDATETIME(), 0
        FROM (VALUES
            ({NodeMedEndring}, 0),
            ({NodeUtenEndring}, 0),
            ({NodeDeaktivert}, 3),
            ({NodeReindeks}, 1)
        ) AS v(Id, UpdateMode);

        SELECT @endret AS Endret;
        """;

    /// <summary>
    /// Kjører markeringen i en transaksjon som rulles tilbake, og gir både nodene som ble
    /// markert og modusene som står igjen.
    /// </summary>
    private async Task<(IReadOnlyList<int> Markerte, Dictionary<int, int> Modi)> Marker()
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        int endretTakson;

        await using (var kommando = new SqlCommand(Såkorn, tilkobling, transaksjon))
        {
            endretTakson = (int)(await kommando.ExecuteScalarAsync())!;
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var lager = new EfImportStateStore(
            context, TimeProvider.System);

        var markerte = await lager.MarkerForTaksonomiomkjøringAsync([endretTakson]);

        var modi = new Dictionary<int, int>();

        await using (var les = new SqlCommand(
            $"SELECT Id, UpdateMode FROM dbo.ImportState WHERE Id IN ({NodeMedEndring}, {NodeUtenEndring}, {NodeDeaktivert}, {NodeReindeks});",
            tilkobling, transaksjon))
        await using (var leser = await les.ExecuteReaderAsync())
        {
            while (await leser.ReadAsync()) modi[leser.GetInt32(0)] = leser.GetInt32(1);
        }

        await transaksjon.RollbackAsync();

        return (markerte, modi);
    }

    [Fact]
    public async Task Markerer_noden_som_har_poster_pa_det_endrede_taksonet()
    {
        var (markerte, modi) = await Marker();

        markerte.Should().Contain(NodeMedEndring);
        modi[NodeMedEndring].Should().Be((int)ImportUpdateMode.RetryTaxons);
    }

    /// <summary>
    /// Vakten mot å markere alt. Markeres noder uten berørte poster, blir hver
    /// taksonomiendring en full omtolkning av hele basen.
    /// </summary>
    [Fact]
    public async Task Rorer_ikke_en_node_uten_poster_pa_taksonet()
    {
        var (markerte, modi) = await Marker();

        markerte.Should().NotContain(NodeUtenEndring);
        modi[NodeUtenEndring].Should().Be((int)ImportUpdateMode.Ordinary);
    }

    /// <summary>
    /// En deaktivert kilde er satt av et menneske eller av feiltelleren. En
    /// taksonomiendring skal ikke vekke den.
    /// </summary>
    [Fact]
    public async Task Vekker_ikke_en_deaktivert_node()
    {
        var (markerte, modi) = await Marker();

        markerte.Should().NotContain(NodeDeaktivert);
        modi[NodeDeaktivert].Should().Be((int)ImportUpdateMode.Disabled);
    }

    /// <summary>
    /// <c>ReIndex</c> er allerede en full omtolkning av hele noden. Å skrive
    /// <c>RetryTaxons</c> over den ville gjort en bredere kjøring smalere.
    /// </summary>
    [Fact]
    public async Task Gjor_ikke_en_reindeksering_smalere()
    {
        var (markerte, modi) = await Marker();

        markerte.Should().NotContain(NodeReindeks);
        modi[NodeReindeks].Should().Be((int)ImportUpdateMode.ReIndex);
    }

    [Fact]
    public async Task Tomt_sett_gjor_ingenting()
    {
        await using var context = Kontekst();

        var lager = new EfImportStateStore(
            context, TimeProvider.System);

        (await lager.MarkerForTaksonomiomkjøringAsync([])).Should().BeEmpty();
    }

    private ArtskartDbContext Kontekst()
    {
        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        return new ArtskartDbContext(valg);
    }
}
