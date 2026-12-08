using Artskart3.Core.Application.Import;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Den målrettede oppdateringen etter en taksonomiendring
/// (<see cref="TaxonomyObservationUpdater"/>).
///
/// Et navn har flyttet fra det gamle til det nye taksonet, og det nye taksonet har fått
/// en ny artsgruppe og rødlistekategorier for fastlandet og Svalbard. Fem poster:
///
/// <list type="bullet">
/// <item><c>p/flytt</c>: står på det gamle taksonet med det flyttede navnet</item>
/// <item><c>p/norge</c>: på det nye taksonet, med gammel artsgruppe og uten kategori</item>
/// <item><c>p/svalbard</c>: som over, på en lokalitet på Svalbard</item>
/// <item><c>p/riktig</c>: på det nye taksonet, alt stemmer allerede</item>
/// <item><c>p/urort</c>: på et takson som ikke er endret</item>
/// </list>
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class TaksonomiOppdateringIntegrationTests
{
    private const int GammeltTakson = 990001;
    private const int NyttTakson = 990002;
    private const int FlyttetNavn = 990101;
    private const int NavnPaNytt = 990102;
    private const string Forfedre = "68107,83739,191566,221019,481,455,1";

    private readonly DatabaseFixture _db;

    public TaksonomiOppdateringIntegrationTests(DatabaseFixture db) => _db = db;

    private static string Såkorn => $"""
        SET XACT_ABORT ON;

        -- Standardverdiene på indeksen kommer fra migrasjonen, ikke fra modellen, så
        -- EnsureCreated gir dem ikke. Importens indekssetning forutsetter dem.
        DECLARE @kolonne sysname;
        DECLARE kolonner CURSOR LOCAL FAST_FORWARD FOR
            SELECT v.Navn FROM (VALUES ('ChangedByAnnotation'), ('Sensitive'), ('UncertainIdentification'),
                                       ('Introduced'), ('HiddenByAnnotation')) v(Navn)
            WHERE NOT EXISTS (SELECT 1 FROM sys.default_constraints d
                              WHERE d.parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex')
                                AND d.parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), v.Navn, 'ColumnId'));
        OPEN kolonner;
        FETCH NEXT FROM kolonner INTO @kolonne;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            EXEC (N'ALTER TABLE dbo.ObservationEntityIndex ADD DEFAULT (0) FOR ' + @kolonne);
            FETCH NEXT FROM kolonner INTO @kolonne;
        END;
        CLOSE kolonner;

        DECLARE @gammelGruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup ORDER BY Id);
        DECLARE @nyGruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup WHERE Id <> @gammelGruppe ORDER BY Id);
        DECLARE @urortTakson int = (SELECT TOP 1 Id FROM dbo.Taxon WHERE IsDeleted = 0 ORDER BY Id);
        DECLARE @urortNavn int = (SELECT TOP 1 Id FROM dbo.TaxonName WHERE TaxonId = @urortTakson ORDER BY Id);
        DECLARE @basis int = (SELECT TOP 1 Id FROM dbo.BasisOfRecord ORDER BY Id);
        DECLARE @svalbardOmrade int = (SELECT TOP 1 Id FROM dbo.Area WHERE Fid = '2101');
        DECLARE @norge int = (SELECT TOP 1 l.Id FROM dbo.Location l
                              WHERE EXISTS (SELECT 1 FROM dbo.LocationAreas la JOIN dbo.Area a ON a.Id = la.AreaId
                                            WHERE la.LocationId = l.Id AND a.IsCurrent = 1)
                                AND NOT EXISTS (SELECT 1 FROM dbo.LocationAreas la JOIN dbo.Area a ON a.Id = la.AreaId
                                                WHERE la.LocationId = l.Id AND a.Fid IN ('2101','2102','2103','2104','2105'))
                              ORDER BY l.Id);
        DECLARE @svalbard int = (SELECT TOP 1 Id FROM dbo.Location WHERE Id <> @norge ORDER BY Id);

        IF NOT EXISTS (SELECT 1 FROM dbo.LocationAreas WHERE LocationId = @svalbard AND AreaId = @svalbardOmrade)
            INSERT INTO dbo.LocationAreas (LocationId, AreaId) VALUES (@svalbard, @svalbardOmrade);

        INSERT INTO dbo.Taxon
            (Id, ExternalTaxonId, TaxonRankId, ParentTaxonId, ValidScientificNameId, ValidScientificName,
             TaxonGroupId, ExistsInCountry, ScientificNameIdHiarchy, TaxonIdHiarchy,
             CreatedAt, UpdatedAt, IsDeleted)
        VALUES
            ({GammeltTakson}, 0, 22, 68107, {FlyttetNavn}, 'Gammel', @gammelGruppe, 1, '', '{GammeltTakson},{Forfedre}',
             SYSUTCDATETIME(), SYSUTCDATETIME(), 1),
            ({NyttTakson}, 0, 22, 68107, {NavnPaNytt}, 'Ny', @nyGruppe, 1, '', '{NyttTakson},{Forfedre}',
             SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

        INSERT INTO dbo.TaxonName (Id, ScientificName, ScientificNameAuthorship, TaxonId, Accepted, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ({FlyttetNavn}, 'Flyttet', '', {NyttTakson}, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), 0),
               ({NavnPaNytt}, 'Ny', '', {NyttTakson}, 1, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

        INSERT INTO dbo.TaxonProperty (TagGroup, Prefix, Context, Tag, Url, TaxonId, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('Rødliste', 'RL2021', 'N', 'VU', '', {NyttTakson}, SYSUTCDATETIME(), SYSUTCDATETIME(), 0),
               ('Rødliste', 'RL2021', 'S', 'EN', '', {NyttTakson}, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

        DECLARE @vu int = (SELECT Id FROM dbo.Category WHERE Code = 'VU');

        INSERT INTO dbo.Observation
            (ProxyId, NodeId, LocationId, TaxonId, MatchedScientificNameId, TaxonGroupId, CategoryId,
             DateLastModified, DateTimeRecordImported, DateTimeRecordProcessed,
             BasisOfRecordId, Latitude, Longitude, East, North, HashCode, ProcessEngineId,
             RegistrationStatusId, HasErrors, HasAnnotations, HasMediaFiles,
             ChangedByAnnotation, Sensitive, Introduced, UncertainIdentification,
             HiddenByAnnotation, CreatedAt, UpdatedAt, IsDeleted)
        SELECT v.ProxyId, 9061, v.LocationId, v.TaxonId, v.NavnId, v.Gruppe, v.Kategori,
               SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(),
               @basis, 59.5, 10.5, 600000, 6600000, 0, 1,
               1, 0, 0, 0, 0, 0, 0, 0, 0, '2000-01-01', '2000-01-01', 0
        FROM (VALUES
            ('p/flytt', @norge, {GammeltTakson}, {FlyttetNavn}, @gammelGruppe, NULL),
            ('p/norge', @norge, {NyttTakson}, {NavnPaNytt}, @gammelGruppe, NULL),
            ('p/svalbard', @svalbard, {NyttTakson}, {NavnPaNytt}, @gammelGruppe, NULL),
            ('p/riktig', @norge, {NyttTakson}, {NavnPaNytt}, @nyGruppe, @vu),
            ('p/urort', @norge, @urortTakson, @urortNavn, @gammelGruppe, NULL)
        ) AS v(ProxyId, LocationId, TaxonId, NavnId, Gruppe, Kategori);

        -- Flaggene skal følge med inn i indeksen.
        UPDATE dbo.Observation SET Introduced = 1 WHERE ProxyId = 'p/flytt';

        -- Hierarkiet til p/riktig stemmer allerede.
        INSERT INTO dbo.ObservationTaxons (ObservationId, TaxonId)
        SELECT o.Id, t.Id
        FROM dbo.Observation o
        CROSS APPLY STRING_SPLIT('{NyttTakson},{Forfedre}', ',') d
        INNER JOIN dbo.Taxon t ON t.Id = TRY_CAST(d.value AS INT)
        WHERE o.ProxyId = 'p/riktig';

        SELECT @nyGruppe;
        """;

    private sealed record Post(int TaxonId, int TaxonGroupId, string? Kategori, DateTime UpdatedAt, string Hierarki, int Indeksrader, bool HarRangrad, int IndeksraderUtenFlagg);

    private async Task<(int Rettet, int NyGruppe, Dictionary<string, Post> Poster)> Kjør()
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        int nyGruppe;
        await using (var kommando = new SqlCommand(Såkorn, tilkobling, transaksjon))
        {
            nyGruppe = (int)(await kommando.ExecuteScalarAsync())!;
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var kategorier = await context.Categories.AsNoTracking()
            .ToDictionaryAsync(x => x.Code, x => new CategoryRef(x.Id, x.Code));

        var oppdatering = new TaxonomyObservationUpdater(
            context, new Kategorioppslag(kategorier), NullLogger<TaxonomyObservationUpdater>.Instance);

        var rettet = await oppdatering.OppdaterAsync([GammeltTakson, NyttTakson], CancellationToken.None);

        var poster = new Dictionary<string, Post>();

        await using (var les = new SqlCommand("""
            SELECT o.ProxyId, o.TaxonId, o.TaxonGroupId, c.Code, o.UpdatedAt,
                   ISNULL((SELECT STRING_AGG(CAST(ot.TaxonId AS varchar(20)), ',') WITHIN GROUP (ORDER BY ot.TaxonId)
                           FROM dbo.ObservationTaxons ot WHERE ot.ObservationId = o.Id), ''),
                   (SELECT COUNT(*) FROM dbo.ObservationEntityIndex i
                    WHERE i.ObservationId = o.Id AND i.TaxonGroupId = o.TaxonGroupId),
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.ObservationTaxonHierarchy h WHERE h.ObservationId = o.Id) THEN 1 ELSE 0 END,
                   (SELECT COUNT(*) FROM dbo.ObservationEntityIndex i
                    WHERE i.ObservationId = o.Id AND i.Introduced <> o.Introduced)
            FROM dbo.Observation o
            LEFT JOIN dbo.Category c ON c.Id = o.CategoryId
            WHERE o.NodeId = 9061;
            """, tilkobling, transaksjon))
        await using (var leser = await les.ExecuteReaderAsync())
        {
            while (await leser.ReadAsync())
            {
                poster[leser.GetString(0)] = new Post(
                    leser.GetInt32(1), leser.GetInt32(2), leser.IsDBNull(3) ? null : leser.GetString(3),
                    leser.GetDateTime(4), leser.GetString(5), leser.GetInt32(6), leser.GetInt32(7) == 1, leser.GetInt32(8));
            }
        }

        await transaksjon.RollbackAsync();

        return (rettet, nyGruppe, poster);
    }

    [Fact]
    public async Task Posten_med_flyttet_navn_flyttes_til_det_nye_taksonet()
    {
        var (_, nyGruppe, poster) = await Kjør();

        var post = poster["p/flytt"];
        post.TaxonId.Should().Be(NyttTakson);
        post.TaxonGroupId.Should().Be(nyGruppe);
        post.Kategori.Should().Be("VU");
        post.Hierarki.Should().NotBeEmpty().And.Be(poster["p/riktig"].Hierarki);
        post.HarRangrad.Should().BeTrue();
        post.Indeksrader.Should().BeGreaterThan(0, "indeksen skal bygges om med den nye artsgruppen");
        post.IndeksraderUtenFlagg.Should().Be(0, "Introduced skal kopieres fra posten til indeksen");
    }

    [Fact]
    public async Task Artsgruppe_og_kategori_rettes_for_fastland_og_Svalbard()
    {
        var (_, nyGruppe, poster) = await Kjør();

        poster["p/norge"].Should().Match<Post>(x => x.TaxonGroupId == nyGruppe && x.Kategori == "VU");
        poster["p/svalbard"].Should().Match<Post>(x => x.TaxonGroupId == nyGruppe && x.Kategori == "EN");
        poster["p/norge"].Hierarki.Should().Be(poster["p/riktig"].Hierarki);
    }

    /// <summary>Vakten mot å skrive om alt: bare poster med feil verdi røres.</summary>
    [Fact]
    public async Task Poster_som_alt_stemmer_rores_ikke()
    {
        var (rettet, _, poster) = await Kjør();

        rettet.Should().Be(3);
        poster["p/riktig"].UpdatedAt.Should().Be(new DateTime(2000, 1, 1));
        poster["p/urort"].UpdatedAt.Should().Be(new DateTime(2000, 1, 1));
        poster["p/urort"].Hierarki.Should().BeEmpty();
    }

    [Fact]
    public async Task Tomt_sett_gjor_ingenting()
    {
        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);

        var oppdatering = new TaxonomyObservationUpdater(
            context, new Kategorioppslag([]), NullLogger<TaxonomyObservationUpdater>.Instance);

        (await oppdatering.OppdaterAsync([], CancellationToken.None)).Should().Be(0);
    }

    /// <summary>
    /// Avviste navn som treffer nå, legges i køen etter en speiling: én rad per post selv
    /// om den er avvist flere ganger, ikke navn som fortsatt ikke treffer, ikke andre
    /// avvisningsgrunner, og ikke poster som alt står der.
    /// </summary>
    [Fact]
    public async Task Poster_avvist_uten_navnetreff_legges_i_koen()
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        static Core.Domain.Entities.RejectedRecord Avvist(
            string proxyId, RecordValidationCode kode, string navn = "nytt navn") => new()
        {
            Gid = proxyId,
            RecordId = proxyId,
            TentativId = proxyId,
            SourceDataId = 9062,
            InstitutionCode = "I",
            CollectionCode = "C",
            DatetimeRecordProsessed = new DateTime(2026, 12, 1),
            ProcessRecordResults =
            [
                new Core.Domain.Entities.ProcessRecordResult
                {
                    ValidationCode = (int)kode,
                    NotificationCode = (int)RecordNotificationCode.NotAbleToMatchTaxonomy,
                    ErrorContext = navn + " - diagnostikk"
                }
            ]
        };

        context.Set<Core.Domain.Entities.RejectedRecord>().AddRange(
            Avvist("r/navn", RecordValidationCode.NoTaxonomicMatch),
            Avvist("r/navn", RecordValidationCode.NoTaxonomicMatch),
            Avvist("r/ukjent", RecordValidationCode.NoTaxonomicMatch, navn: "fortsatt ukjent"),
            Avvist("r/annen", RecordValidationCode.CoordinateOutOfBounds),
            Avvist("r/ko", RecordValidationCode.NoTaxonomicMatch));

        context.Set<Core.Domain.Entities.ReprocessQueueItem>().Add(new Core.Domain.Entities.ReprocessQueueItem
        {
            NodeId = 9062, ProxyId = "r/ko", Reason = "annet", QueuedAt = new DateTime(2026, 12, 1)
        });

        await context.SaveChangesAsync();

        var oppdatering = new TaxonomyObservationUpdater(
            context, new Kategorioppslag([]), NullLogger<TaxonomyObservationUpdater>.Instance);

        var (_, treff, lagt) = await oppdatering.LeggAvvisteNavnIKøAsync(
            x => x == "nytt navn", CancellationToken.None);

        var køen = await context.Set<Core.Domain.Entities.ReprocessQueueItem>().AsNoTracking()
            .Where(x => x.NodeId == 9062)
            .Select(x => new { x.ProxyId, x.Reason })
            .ToListAsync();

        await transaksjon.RollbackAsync();

        treff.Should().Be(1);
        lagt.Should().Be(1);
        køen.Should().BeEquivalentTo(new[]
        {
            new { ProxyId = "r/navn", Reason = "RetryTaxons" },
            new { ProxyId = "r/ko", Reason = "annet" }
        });
    }

    private sealed class Kategorioppslag(Dictionary<string, CategoryRef> kategorier) : ICategoryLookup
    {
        public CategoryRef? ByCode(string code) => kategorier.GetValueOrDefault(code);
    }
}
