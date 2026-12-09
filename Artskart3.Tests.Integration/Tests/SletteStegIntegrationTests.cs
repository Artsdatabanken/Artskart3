using Artskart3.Infrastructure.Import.Writing;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Publiseringssteget «Slettet» mot ekte SQL Server.
///
/// HVORFOR DEN MÅ VÆRE EN INTEGRASJONSTEST. Enhetstestene leser SQL-teksten og kan
/// bare se at setningene står i den rekkefølgen vi mener er riktig. Om rekkefølgen
/// faktisk er lovlig er et spørsmål om fremmednøklene i basen: fem av dem kaskaderer
/// og fem gjør det ikke, og de fem siste gir «The DELETE statement conflicted with
/// the REFERENCE constraint» hvis barnet ikke er ryddet først. Ingen in-memory-provider
/// håndhever det.
///
/// To tabeller har ingen fremmednøkkel til <c>Observation</c> i det hele tatt —
/// <c>ObservationEntityIndex</c> og <c>ObservationTaxonHierarchy</c>. De blir ikke
/// ryddet av basen og må slettes av steget selv. Blir de glemt, står raden igjen som
/// foreldreløs i nettopp de tabellene søket slår opp i, og en slettet post blir
/// fortsatt funnet.
///
/// TESTEN RULLER TILBAKE. Fixture-basen deles med resten av integrasjonstestene, så
/// radene her skal ikke overleve testen — heller ikke når den feiler.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class SletteStegIntegrationTests
{
    private const int NodeId = 9044;

    private const string Slettes = "slettes/post/1";
    private const string Nabo = "nabo/post/2";
    private const string Nabo2 = "nabo/post/3";

    /// <summary>Tabellene som skal være tømt for den slettede posten.</summary>
    private static readonly (string Tabell, string Kolonne)[] Barnetabeller =
    [
        ("ObservationDetails", "Id"),
        ("ObservationTaxons", "ObservationId"),
        ("ObservationError", "ObservationId"),
        ("MediaFile", "Observation_Id"),
        ("SensitiveObservationData", "ObservationId"),
        ("ObservationEntityIndex", "ObservationId"),
        ("ObservationTaxonHierarchy", "ObservationId")
    ];

    private readonly DatabaseFixture _db;

    public SletteStegIntegrationTests(DatabaseFixture db) => _db = db;

    [Fact]
    public async Task Sletter_observasjonen_og_alle_barna()
    {
        await using var økt = await Økt.Start(_db.ConnectionString);

        var slettet = await økt.Såkorn(Slettes);

        await økt.KjørSletteSteget(Slettes);

        (await økt.Tall("SELECT COUNT(*) FROM dbo.Observation WHERE Id = @id", slettet))
            .Should().Be(0, "observasjonen er borte fra cachen og skal ut av index");

        foreach (var (tabell, kolonne) in Barnetabeller)
        {
            (await økt.Tall($"SELECT COUNT(*) FROM dbo.{tabell} WHERE {kolonne} = @id", slettet))
                .Should().Be(0, $"{tabell} skal ikke ha rader igjen for en slettet observasjon");
        }
    }

    /// <summary>
    /// Lenkene peker begge veier, og begge fremmednøklene er uten kaskade. En lenke
    /// INN til den slettede posten stopper slettingen like sikkert som en lenke ut.
    /// </summary>
    [Fact]
    public async Task Fjerner_lenker_i_begge_retninger_og_lar_naboene_sta()
    {
        await using var økt = await Økt.Start(_db.ConnectionString);

        var slettet = await økt.Såkorn(Slettes);
        var nabo = await økt.Såkorn(Nabo);
        var nabo2 = await økt.Såkorn(Nabo2);

        await økt.Lenke(slettet, nabo);
        await økt.Lenke(nabo, slettet);
        await økt.Lenke(nabo, nabo2);

        await økt.KjørSletteSteget(Slettes);

        (await økt.Tall(
                "SELECT COUNT(*) FROM dbo.ObservationLink WHERE ObservationId = @id OR LinkedObservationId = @id",
                slettet))
            .Should().Be(0, "begge retninger må ryddes før observasjonen kan slettes");

        (await økt.Tall(
                "SELECT COUNT(*) FROM dbo.ObservationLink WHERE ObservationId = @id", nabo))
            .Should().Be(1, "lenken mellom to naboer skal ikke rives med");

        (await økt.Tall("SELECT COUNT(*) FROM dbo.Observation WHERE Id IN (@id, @id2)", nabo, nabo2))
            .Should().Be(2, "bare identitetene i #stg_Slettet skal slettes");

        foreach (var (tabell, kolonne) in Barnetabeller)
        {
            (await økt.Tall($"SELECT COUNT(*) FROM dbo.{tabell} WHERE {kolonne} = @id", nabo))
                .Should().Be(1, $"naboen skal beholde raden sin i {tabell}");
        }
    }

    /// <summary>
    /// En økt som alltid rulles tilbake, med såkornet testene deler.
    /// </summary>
    private sealed class Økt : IAsyncDisposable
    {
        private const int MediaFileTypeId = 9941;

        private SqlConnection _tilkobling = null!;
        private SqlTransaction _transaksjon = null!;

        public static async Task<Økt> Start(string connectionString)
        {
            var økt = new Økt();
            økt._tilkobling = new SqlConnection(connectionString);
            await økt._tilkobling.OpenAsync();
            økt._transaksjon = (SqlTransaction)await økt._tilkobling.BeginTransactionAsync();

            await økt.Kjør($"""
                IF NOT EXISTS (SELECT 1 FROM dbo.MediaFileType WHERE Id = {MediaFileTypeId})
                    INSERT INTO dbo.MediaFileType (Id, CreatedAt, IsDeleted, UpdatedAt)
                    VALUES ({MediaFileTypeId}, SYSUTCDATETIME(), 0, SYSUTCDATETIME());
                """);

            return økt;
        }

        /// <summary>En observasjon med én rad i hver barnetabell.</summary>
        public async Task<int> Såkorn(string proxyId)
        {
            await using var kommando = Kommando("""
                -- Uten denne fortsetter bunten etter en feilet INSERT, og en manglende
                -- kolonne kommer tilbake som åtte «ObservationId er NULL» i stedet for én.
                SET XACT_ABORT ON;

                DECLARE @taxon int = (SELECT TOP 1 Id FROM dbo.Taxon ORDER BY Id);
                DECLARE @navn int = (SELECT TOP 1 Id FROM dbo.TaxonName ORDER BY Id);
                DECLARE @basis int = (SELECT TOP 1 Id FROM dbo.BasisOfRecord ORDER BY Id);
                DECLARE @gruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup ORDER BY Id);
                DECLARE @lok int = (SELECT TOP 1 Id FROM dbo.Location ORDER BY Id);

                INSERT INTO dbo.Observation
                    (ProxyId, NodeId, LocationId, DateLastModified, DateTimeRecordImported,
                     DateTimeRecordProcessed, BasisOfRecordId, TaxonId, MatchedScientificNameId,
                     TaxonGroupId, Latitude, Longitude, East, North, HashCode, ProcessEngineId,
                     RegistrationStatusId, HasErrors, HasAnnotations, HasMediaFiles,
                     ChangedByAnnotation, Sensitive, Introduced, UncertainIdentification,
                     HiddenByAnnotation, CreatedAt, UpdatedAt, IsDeleted)
                VALUES
                    (@proxyId, @node, @lok, SYSUTCDATETIME(), SYSUTCDATETIME(),
                     SYSUTCDATETIME(), @basis, @taxon, @navn,
                     @gruppe, 59.5, 10.5, 600000, 6600000, 0, 1,
                     1, 0, 0, 0,
                     0, 0, 0, 0,
                     0, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

                DECLARE @id int = SCOPE_IDENTITY();

                INSERT INTO dbo.ObservationDetails
                    (Id, AssociatedReferences, CreatedAt, UpdatedAt, IsDeleted)
                    VALUES (@id, '', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                INSERT INTO dbo.ObservationTaxons (ObservationId, TaxonId) VALUES (@id, @taxon);
                INSERT INTO dbo.ObservationError
                    (ObservationId, ValidationCode, DateTimeModified, CreatedAt, UpdatedAt, IsDeleted)
                    VALUES (@id, 11, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                INSERT INTO dbo.MediaFile
                    (Observation_Id, Origin, Size, Downloaded, InDownloadqueue, DownloadRetryCount,
                     MediaFileTypeId, CreatedAt, UpdatedAt, IsDeleted)
                    VALUES (@id, 'test', 0, 0, 0, 0,
                     @mediatype, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                INSERT INTO dbo.SensitiveObservationData (ObservationId, Latitude, Longitude, East, North)
                    VALUES (@id, 59.5, 10.5, 600000, 6600000);
                INSERT INTO dbo.ObservationEntityIndex
                    (ObservationId, EntityTypeId, EntityId, BasisOfRecordId, TaxonGroupId,
                     RegistrationStatusId, HasMediaFiles, ChangedByAnnotation, Sensitive,
                     Introduced, UncertainIdentification, HiddenByAnnotation)
                    VALUES (@id, 1, @taxon, @basis, @gruppe,
                     1, 0, 0, 0,
                     0, 0, 0);
                INSERT INTO dbo.ObservationTaxonHierarchy (ObservationId) VALUES (@id);

                SELECT @id;
                """);

            kommando.Parameters.AddWithValue("@proxyId", proxyId);
            kommando.Parameters.AddWithValue("@node", NodeId);
            kommando.Parameters.AddWithValue("@mediatype", MediaFileTypeId);

            return Convert.ToInt32(await kommando.ExecuteScalarAsync());
        }

        public async Task Lenke(int fra, int til)
        {
            await using var kommando = Kommando(
                """
                INSERT INTO dbo.ObservationLink
                    (ObservationId, LinkedObservationId, CreatedAt, UpdatedAt, IsDeleted)
                    VALUES (@fra, @til, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                """);
            kommando.Parameters.AddWithValue("@fra", fra);
            kommando.Parameters.AddWithValue("@til", til);
            await kommando.ExecuteNonQueryAsync();
        }

        /// <summary>Det ekte steget, hentet fra <see cref="PublishSql"/>.</summary>
        public async Task KjørSletteSteget(params string[] proxyIds)
        {
            await Kjør("CREATE TABLE #stg_Slettet ([ProxyId] nvarchar(255) NULL);");

            foreach (var proxyId in proxyIds)
            {
                await using var kommando = Kommando("INSERT INTO #stg_Slettet (ProxyId) VALUES (@proxyId);");
                kommando.Parameters.AddWithValue("@proxyId", proxyId);
                await kommando.ExecuteNonQueryAsync();
            }

            await Kjør(PublishSql.Steps.Single(x => x.Name == "Slettet").Sql);
        }

        public async Task<int> Tall(string sql, int id, int? id2 = null)
        {
            await using var kommando = Kommando(sql);
            kommando.Parameters.AddWithValue("@id", id);

            if (id2.HasValue)
            {
                kommando.Parameters.AddWithValue("@id2", id2.Value);
            }

            return Convert.ToInt32(await kommando.ExecuteScalarAsync());
        }

        public async ValueTask DisposeAsync()
        {
            await _transaksjon.RollbackAsync();
            await _transaksjon.DisposeAsync();
            await _tilkobling.DisposeAsync();
        }

        private SqlCommand Kommando(string sql) => new(sql, _tilkobling, _transaksjon);

        private async Task Kjør(string sql)
        {
            await using var kommando = Kommando(sql);
            await kommando.ExecuteNonQueryAsync();
        }
    }
}
