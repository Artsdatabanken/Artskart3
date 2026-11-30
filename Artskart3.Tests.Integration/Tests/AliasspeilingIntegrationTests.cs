extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using IInstitutionAliasSource = workers::Artskart3.Workers.Organizations.IInstitutionAliasSource;
using InstitutionDocument = workers::Artskart3.Workers.Organizations.InstitutionDocument;
using OrganizationAliasRefreshService = workers::Artskart3.Workers.Organizations.OrganizationAliasRefreshService;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Speilingen av institusjonsaliasene inn i <c>dbo.OrganizationAlias</c>.
///
/// HVORFOR DEN ER KRITISK. <c>ImportRecordIdStep</c> slår opp
/// <c>PublisherByAlias(kode) ?? PublisherByCode(kode)</c>. Treffer ingen av de to,
/// avvises posten med <c>InstitutionCodeNotKnown</c> — postene blir ikke feilplassert,
/// de blir borte.
///
/// HVORFOR INTEGRASJONSTEST. To ting kan bare måles mot en ekte base: at aliaset havner
/// på UTGIVEREN og ikke på datasettet med samme kode, og at den unike indeksen
/// <c>IX_OrganizationAlias_Alias</c> håndteres framfor å velte kjøringen.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class AliasspeilingIntegrationTests
{
    private const int Utgiver = 91010;
    private const int Datasett = 91011;
    private const int AnnenUtgiver = 91012;

    private readonly DatabaseFixture _db;

    public AliasspeilingIntegrationTests(DatabaseFixture db) => _db = db;

    private sealed class Kilde(params InstitutionDocument[] institusjoner) : IInstitutionAliasSource
    {
        public List<string>? SpurteKoder { get; private set; }

        public string Describe() => "attrapp";

        public Task<IReadOnlyList<InstitutionDocument>> ReadAsync(
            IReadOnlyCollection<string> koder, CancellationToken cancellationToken = default)
        {
            SpurteKoder = [.. koder];

            return Task.FromResult<IReadOnlyList<InstitutionDocument>>(institusjoner);
        }
    }

    private static InstitutionDocument Institusjon(string kode, params string[] aliaser) =>
        new() { Code = kode, RId = 1, Aliases = [.. aliaser] };

    /// <summary>
    /// Seeder én utgiver (type 1, kode TROM), ett datasett under den med SAMME kode i
    /// små bokstaver (type 2 — slik kilden faktisk ser ut: Id 426 mot 15566), og én
    /// annen utgiver. Kjører så speilingen og ruller tilbake.
    /// </summary>
    private async Task<(List<OrganizationAlias> Aliaser, int Nye, int Konflikter, int Uten, Kilde K)>
        Speil(params InstitutionDocument[] institusjoner)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        await using (var kommando = new SqlCommand($"""
            -- TYPE 1 OG 2 MAA FINNES, ikke en egen testtype: tjenesten filtrerer paa
            -- OrganizationTypeId = 1, slik EfOrganizationRegistry definerer utgiver.
            -- Fixture-basen kan ha dem fra foer, derfor betinget innsetting.
            IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationType WHERE Id = 1)
                INSERT INTO dbo.OrganizationType
                    (Id, Name, Description, CreatedAt, UpdatedAt, IsDeleted)
                VALUES (1, N'Institusjon', N'Test', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

            IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationType WHERE Id = 2)
                INSERT INTO dbo.OrganizationType
                    (Id, Name, Description, CreatedAt, UpdatedAt, IsDeleted)
                VALUES (2, N'Datasett', N'Test', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

            SET IDENTITY_INSERT dbo.Organization ON;

            INSERT INTO dbo.Organization
                (Id, ParentId, Code, Name, OrganizationTypeId, DateCreated, DateModified,
                 CreatedAt, UpdatedAt, IsDeleted)
            VALUES
                ({Utgiver}, NULL, N'TROM', N'Tromso museum', 1,
                 SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 0),
                ({Datasett}, {Utgiver}, N'trom', N'trom hos Tromso museum', 2,
                 SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 0),
                ({AnnenUtgiver}, NULL, N'O', N'Oslo', 1,
                 SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

            SET IDENTITY_INSERT dbo.Organization OFF;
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

        var kilde = new Kilde(institusjoner);

        var tjeneste = new OrganizationAliasRefreshService(
            kilde, context, NullLogger<OrganizationAliasRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        var ider = new[] { Utgiver, Datasett, AnnenUtgiver };

        var aliaser = await context.Set<OrganizationAlias>()
            .AsNoTracking()
            .Where(x => ider.Contains(x.OrganizationId))
            .ToListAsync();

        await transaksjon.RollbackAsync();

        return (aliaser, utfall.Nye, utfall.Konflikter, utfall.UtenOrganisasjon, kilde);
    }

    [Fact]
    public async Task Skriver_aliasene_for_en_utgiver()
    {
        var (aliaser, nye, _, _, _) = await Speil(Institusjon("TROM", "TSZ", "TROMSO"));

        nye.Should().Be(2);
        aliaser.Select(x => x.Alias).Should().BeEquivalentTo(["TSZ", "TROMSO"]);
        aliaser.Should().OnlyContain(x => x.OrganizationId == Utgiver);
    }

    /// <summary>
    /// ALIASET SKAL PÅ UTGIVEREN, IKKE PÅ DATASETTET. Kilden har <c>TROM</c> to ganger:
    /// som utgiver (type 1) og som datasettet under den (type 2). Treffer oppslaget
    /// datasettet, ville <c>PublisherByAlias</c> aldri funnet aliaset — den slår bare opp
    /// blant utgivere.
    /// </summary>
    [Fact]
    public async Task Legger_aliaset_pa_utgiveren_og_ikke_pa_datasettet_med_samme_kode()
    {
        var (aliaser, _, _, _, _) = await Speil(Institusjon("TROM", "TSZ"));

        aliaser.Should().ContainSingle().Which.OrganizationId.Should().Be(Utgiver);
    }

    /// <summary>Bare utgiverkodene spørres om — datasettets kode hører ikke med.</summary>
    [Fact]
    public async Task Sporr_bare_om_utgiverkodene()
    {
        var (_, _, _, _, kilde) = await Speil(Institusjon("TROM", "TSZ"));

        kilde.SpurteKoder.Should().Contain("TROM").And.Contain("O");
        kilde.SpurteKoder.Should().HaveCount(2, "datasettet er ikke en utgiver");
    }

    /// <summary>
    /// <c>IX_OrganizationAlias_Alias</c> ER UNIK. Oppgir to institusjoner samme alias,
    /// ville en rå innsetting kastet en SqlException og veltet hele kjøringen. Den første
    /// beholdes, den andre logges og hoppes over.
    /// </summary>
    [Fact]
    public async Task Konflikt_pa_alias_hopper_over_framfor_a_kaste()
    {
        var (aliaser, nye, konflikter, _, _) = await Speil(
            Institusjon("TROM", "DELT"),
            Institusjon("O", "DELT"));

        nye.Should().Be(1);
        konflikter.Should().Be(1);
        aliaser.Should().ContainSingle().Which.OrganizationId.Should().Be(Utgiver);
    }

    /// <summary>En institusjon uten matchende utgiver telles, men stopper ingenting.</summary>
    [Fact]
    public async Task Institusjon_uten_organisasjon_telles()
    {
        var (aliaser, nye, _, uten, _) = await Speil(Institusjon("FINNESIKKE", "XYZ"));

        nye.Should().Be(0);
        uten.Should().Be(1);
        aliaser.Should().BeEmpty();
    }

    /// <summary><c>Alias</c> er <c>nvarchar(100)</c>; en lengre verdi hoppes over.</summary>
    [Fact]
    public async Task Hopper_over_for_langt_alias()
    {
        var (aliaser, nye, _, _, _) = await Speil(
            Institusjon("TROM", new string('x', 101), "KORT"));

        nye.Should().Be(1);
        aliaser.Should().ContainSingle().Which.Alias.Should().Be("KORT");
    }

    [Fact]
    public async Task Ingen_utgivere_kaster()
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

        // Ingen utgivere seedes. Fixture-basen deles med resten av suiten og kan ha rader
        // fra andre tester, saa de fjernes i transaksjonen som rulles tilbake etterpaa.
        //
        // REKKEFOELGEN FOELGER FREMMEDNOEKLENE. ObservationProject peker paa Organization
        // (FK_ObservationProject_Organization), og en bar DELETE paa Organization feilet i
        // full suite selv om den gikk isolert — andre tester hadde seedet prosjekter.
        await context.Database.ExecuteSqlRawAsync("""
            DELETE FROM dbo.ObservationProject;
            DELETE FROM dbo.OrganizationAlias;
            DELETE FROM dbo.Organization;
            """);

        var tjeneste = new OrganizationAliasRefreshService(
            new Kilde(), context, NullLogger<OrganizationAliasRefreshService>.Instance);

        var handling = async () => await tjeneste.RefreshAsync(CancellationToken.None);

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("utgivere");

        await transaksjon.RollbackAsync();
    }
}
