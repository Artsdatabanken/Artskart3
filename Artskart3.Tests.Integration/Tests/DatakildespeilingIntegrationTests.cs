extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using DataSourceDocument = workers::Artskart3.Workers.DataSources.DataSourceDocument;
using DataSourceRefreshService = workers::Artskart3.Workers.DataSources.DataSourceRefreshService;
using IDataSourceDocumentSource = workers::Artskart3.Workers.DataSources.IDataSourceDocumentSource;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Speilingen av datakilderegisteret inn i <c>dbo.DataSource</c>.
///
/// HVORFOR DEN TRENGS. Uten rader i <c>DataSource</c> logger importen «Ingen noder å
/// importere» og gjør ingenting — det er den siste harde sperren for en nulldagskjøring.
/// Registeret finnes BARE i Artskart 2s RavenDB; deres indeksdatabase har ingen slik
/// tabell.
///
/// HVORFOR INTEGRASJONSTEST. Upserten er EF mot ekte kolonner, og <c>DataSource</c>
/// arver ikke <c>BaseEntity</c> — den har ingen <c>CreatedAt</c>/<c>UpdatedAt</c>, i
/// motsetning til nesten alle andre tabeller. Det oppdages ikke av en in-memory-test.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class DatakildespeilingIntegrationTests
{
    private const int NodeNy = 9061;
    private const int NodeFinnes = 9062;

    private readonly DatabaseFixture _db;

    public DatakildespeilingIntegrationTests(DatabaseFixture db) => _db = db;

    private sealed class Kilde(params DataSourceDocument[] dokumenter) : IDataSourceDocumentSource
    {
        public string Describe() => "attrapp";

        public Task<IReadOnlyList<DataSourceDocument>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DataSourceDocument>>(dokumenter);
    }

    private static DataSourceDocument Dokument(int id, string navn, bool sensitiv = false,
        string? overstyringer = null, bool slettet = false) =>
        new()
        {
            Id = id,
            Name = navn,
            IsSensitive = sensitiv,
            ImportPropertyOverrides = overstyringer,
            IsDeleted = slettet,
            RecordsBatchSize = 5000,
            UpdateFrequencyInDays = 1,
            RemoteDataSourceType = Artskart3.Core.Domain.Enums.RemoteDataSourceType.GbifIpt
        };

    /// <summary>
    /// Kjører speilingen i en transaksjon som rulles tilbake, med én node som alt finnes
    /// i basen med utdaterte verdier.
    /// </summary>
    private async Task<(Dictionary<int, DataSource> Rader, int Nye, int Endrede, int MedOverstyringer)>
        Speil(params DataSourceDocument[] dokumenter)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        // Den eksisterende raden: samme id som NodeFinnes, men gamle verdier.
        await using (var kommando = new SqlCommand($"""
            INSERT INTO dbo.DataSource
                (Id, Name, RemoteDataSourceType, RecordsBatchSize, RemoteDataSourceV,
                 IsDeleted, IsEditedNameOrNotes, NonValidOccuranceIds,
                 UpdateFrequencyInDays, GbifDataSetId, GbifPublisherId, IsSensitive)
            VALUES ({NodeFinnes}, N'Gammelt navn', 1, 100, 1, 0, 0, 0, 7,
                    '00000000-0000-0000-0000-000000000000',
                    '00000000-0000-0000-0000-000000000000', 0);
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

        var tjeneste = new DataSourceRefreshService(
            new Kilde(dokumenter), context, NullLogger<DataSourceRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        var ider = dokumenter.Select(x => x.Id).ToArray();

        var rader = await context.Set<DataSource>()
            .AsNoTracking()
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id);

        await transaksjon.RollbackAsync();

        return (rader, utfall.Added, utfall.Changed, utfall.WithOverrides);
    }

    [Fact]
    public async Task Setter_inn_en_node_som_ikke_fantes()
    {
        var (rader, nye, _, _) = await Speil(Dokument(NodeNy, "Helt ny node", sensitiv: true));

        nye.Should().Be(1);
        rader[NodeNy].Name.Should().Be("Helt ny node");
        rader[NodeNy].IsSensitive.Should().BeTrue();
    }

    /// <summary>
    /// Upsert, ikke sletting og ny innsetting: raden beholder sin Id, og feltene
    /// oppdateres. Det er dette som gjør at registeret kan speiles hver natt.
    /// </summary>
    [Fact]
    public async Task Oppdaterer_en_node_som_alt_fantes()
    {
        var (rader, nye, endrede, _) = await Speil(Dokument(NodeFinnes, "Nytt navn", sensitiv: true));

        nye.Should().Be(0);
        endrede.Should().Be(1);
        rader[NodeFinnes].Name.Should().Be("Nytt navn");
        rader[NodeFinnes].IsSensitive.Should().BeTrue();
        rader[NodeFinnes].UpdateFrequencyInDays.Should().Be(1, "også de andre feltene speiles");
    }

    /// <summary>
    /// <c>ImportPropertyOverrides</c> er feltet som MÅ bli riktig: tolker Artskart 2 en
    /// node med overstyringer annerledes enn oss, ser avviket ut som en portfeil.
    /// </summary>
    [Fact]
    public async Task Tar_med_importoverstyringene_og_teller_dem()
    {
        var (rader, _, _, medOverstyringer) = await Speil(
            Dokument(NodeNy, "Med overstyring", overstyringer: """{"CatalogNumber":"id"}"""),
            Dokument(NodeFinnes, "Uten"));

        medOverstyringer.Should().Be(1);
        rader[NodeNy].ImportPropertyOverrides.Should().Be("""{"CatalogNumber":"id"}""");
        rader[NodeFinnes].ImportPropertyOverrides.Should().BeNull();
    }

    /// <summary>
    /// <c>IsDeleted</c> følger kildens flagg — det er den <c>ActiveNodesAsync</c>
    /// filtrerer på. Raden slettes ikke; den blir stående og kjøres ikke.
    /// </summary>
    [Fact]
    public async Task Slettemerket_node_blir_staaende_men_merket()
    {
        var (rader, _, _, _) = await Speil(Dokument(NodeNy, "Fjernet", slettet: true));

        rader.Should().ContainKey(NodeNy);
        rader[NodeNy].IsDeleted.Should().BeTrue();
    }

    /// <summary>
    /// TOM KILDE ER EN FEIL, IKKE ET TOMT REGISTER. Svarte Raven med ingenting og vi
    /// godtok det, ville importen logget «Ingen noder å importere» og sett ut som en
    /// rolig natt — mens årsaken var en brutt tilkobling.
    /// </summary>
    [Fact]
    public async Task Tom_kilde_kaster()
    {
        var handling = async () => await Speil();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("tomt");
    }
}
