using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Oppslaget hopp-over-uendret bygger på. Fase 9.
///
/// HVORFOR INTEGRASJONSTEST. De to tingene som kan gå galt her er egenskaper ved
/// spørringen, ikke ved koden rundt: at dubletter på <c>OccurrenceId</c> utelates, og at
/// oppslaget er avgrenset til noden. Begge gir feil i retning «hopp over» — altså en rad
/// som stille blir stående som den var — og ingen av dem kan måles uten en base med
/// faktiske rader.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class ProcessedRecordIndexIntegrationTests
{
    private const int Node = 9045;
    private const int AnnenNode = 9046;

    private readonly DatabaseFixture _db;

    public ProcessedRecordIndexIntegrationTests(DatabaseFixture db) => _db = db;

    /// <summary>
    /// Seeder observasjoner i en transaksjon, kjører oppslaget, og ruller tilbake.
    /// Konteksten deler tilkoblingen med transaksjonen, så EF ser de useedede radene.
    /// </summary>
    private async Task<T> Med<T>(
        string seedSql,
        Func<EfProcessedRecordIndex, Task<T>> handling)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        await using (var kommando = new SqlCommand(seedSql, tilkobling, transaksjon))
        {
            await kommando.ExecuteNonQueryAsync();
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var svar = await handling(new EfProcessedRecordIndex(context));

        await transaksjon.RollbackAsync();

        return svar;
    }

    /// <summary>
    /// Fire rader: én entydig i noden, to med samme <c>OccurrenceId</c> i noden, og én i
    /// en annen node som deler id med den entydige.
    /// </summary>
    private static string Såkorn => $"""
        SET XACT_ABORT ON;

        DECLARE @taxon int = (SELECT TOP 1 Id FROM dbo.Taxon ORDER BY Id);
        DECLARE @navn int = (SELECT TOP 1 Id FROM dbo.TaxonName ORDER BY Id);
        DECLARE @basis int = (SELECT TOP 1 Id FROM dbo.BasisOfRecord ORDER BY Id);
        DECLARE @gruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup ORDER BY Id);
        DECLARE @lok int = (SELECT TOP 1 Id FROM dbo.Location ORDER BY Id);

        INSERT INTO dbo.Observation
            (ProxyId, OccurrenceId, NodeId, LocationId, HashCode, ProcessEngineId,
             DateLastModified, DateTimeRecordImported, DateTimeRecordProcessed,
             BasisOfRecordId, TaxonId, MatchedScientificNameId, TaxonGroupId,
             Latitude, Longitude, East, North, RegistrationStatusId,
             HasErrors, HasAnnotations, HasMediaFiles, ChangedByAnnotation, Sensitive,
             Introduced, UncertainIdentification, HiddenByAnnotation,
             CreatedAt, UpdatedAt, IsDeleted)
        SELECT v.ProxyId, v.OccurrenceId, v.NodeId, @lok, v.HashCode, v.Motor,
               SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(),
               @basis, @taxon, @navn, @gruppe,
               59.5, 10.5, 600000, 6600000, 1,
               0, 0, 0, 0, 0,
               0, 0, 0,
               SYSUTCDATETIME(), SYSUTCDATETIME(), 0
        FROM (VALUES
            ('p/entydig',  'urn:entydig',  {Node},      111, 7),
            ('p/dublett1', 'urn:dublett',  {Node},      222, 7),
            ('p/dublett2', 'urn:dublett',  {Node},      333, 7),
            ('p/annennode','urn:entydig',  {AnnenNode}, 444, 9)
        ) AS v(ProxyId, OccurrenceId, NodeId, HashCode, Motor);
        """;

    [Fact]
    public async Task Finner_den_entydige_posten_med_hash_og_motor()
    {
        var treff = await Med(Såkorn, async indeks =>
        {
            var oppslag = await indeks.HentAsync(Node, ["urn:entydig"]);
            return oppslag.Finn("urn:entydig");
        });

        treff.Should().NotBeNull();
        treff!.HashCode.Should().Be(111);
        treff.ProcessEngineId.Should().Be(7);
        treff.ProxyId.Should().Be("p/entydig");
    }

    /// <summary>
    /// Artskart 2 kaller dem «kun enkeltposter». Med to rader på samme id er det ikke
    /// mulig å si hvilken posten svarer til, og å hoppe over den ville frosset nettopp de
    /// radene som er feil.
    /// </summary>
    [Fact]
    public async Task Utelater_dubletter_pa_occurrenceid()
    {
        var treff = await Med(Såkorn, async indeks =>
        {
            var oppslag = await indeks.HentAsync(Node, ["urn:dublett"]);
            return oppslag.Finn("urn:dublett");
        });

        treff.Should().BeNull("to rader med samme id kan ikke matches entydig");
    }

    /// <summary>
    /// <c>OccurrenceId</c> er bare unik innenfor en kilde. Lakk en annen nodes rad inn,
    /// ville posten blitt sammenlignet med et helt annet funn.
    /// </summary>
    [Fact]
    public async Task Avgrenser_til_noden()
    {
        var treff = await Med(Såkorn, async indeks =>
        {
            var oppslag = await indeks.HentAsync(AnnenNode, ["urn:entydig"]);
            return oppslag.Finn("urn:entydig");
        });

        // Samme id finnes i begge noder, men med ulik hash og motor.
        treff.Should().NotBeNull();
        treff!.HashCode.Should().Be(444);
        treff.ProcessEngineId.Should().Be(9);
    }

    [Fact]
    public async Task Tom_id_liste_gir_tomt_oppslag()
    {
        var antall = await Med(Såkorn, async indeks =>
        {
            var oppslag = await indeks.HentAsync(Node, []);
            return oppslag.Count;
        });

        antall.Should().Be(0);
    }

    [Fact]
    public async Task Ukjent_id_gir_ingen_treff()
    {
        var treff = await Med(Såkorn, async indeks =>
        {
            var oppslag = await indeks.HentAsync(Node, ["urn:finnes-ikke"]);
            return oppslag.Finn("urn:finnes-ikke");
        });

        treff.Should().BeNull();
    }
}
