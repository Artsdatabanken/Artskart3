extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using IOrganizationSource = workers::Artskart3.Workers.Organizations.IOrganizationSource;
using OrganizationDocument = workers::Artskart3.Workers.Organizations.OrganizationDocument;
using OrganizationMirrorOptions = workers::Artskart3.Workers.Organizations.OrganizationMirrorOptions;
using OrganizationRefreshService = workers::Artskart3.Workers.Organizations.OrganizationRefreshService;
using OrganizationTypeDocument = workers::Artskart3.Workers.Organizations.OrganizationTypeDocument;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Speilingen av organisasjonsregisteret inn i <c>dbo.Organization</c>.
///
/// HVORFOR DEN TRENGS. <c>ImportRecordIdStep</c> slår opp utgiveren på
/// institusjonskoden, og finner den ingen, avvises posten med
/// <c>InstitutionCodeNotKnown</c>. Importen kan ikke opprette en utgiver — målt på en tom
/// base ga node 387 0 importerte og 2 921 avviste poster, alle med kontekst «TROM».
///
/// HVORFOR INTEGRASJONSTEST. Tre ting kan bare måles mot en ekte base: at
/// <c>IDENTITY_INSERT</c> bevarer id-ene, at <c>Organization.ParentId</c> sin
/// selvrefererende fremmednøkkel holder, og at flerradsinnsettingen med parametere
/// faktisk kjører.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class OrganisasjonsspeilingIntegrationTests
{
    private const int Type = 90001;
    private const int Rot = 90010;
    private const int Barn = 90011;
    private const int FinnesAlt = 90012;

    private readonly DatabaseFixture _db;

    public OrganisasjonsspeilingIntegrationTests(DatabaseFixture db) => _db = db;

    private sealed class Kilde(
        OrganizationTypeDocument[] typer,
        params OrganizationDocument[] organisasjoner) : IOrganizationSource
    {
        public string Describe() => "attrapp";

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(organisasjoner.Length);

        public Task<IReadOnlyList<OrganizationTypeDocument>> ReadTypesAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationTypeDocument>>(typer);

        public Task<IReadOnlyList<OrganizationDocument>> ReadBatchAsync(
            int etterId, int antall, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDocument>>(
                [.. organisasjoner.Where(x => x.Id > etterId).OrderBy(x => x.Id).Take(antall)]);
    }

    private static OrganizationTypeDocument[] Typer() =>
        [new() { Id = Type, Name = "Museum", Description = "Testtype" }];

    private static OrganizationDocument Org(
        int id, string navn, string? kode = null, int? forelder = null) =>
        new()
        {
            Id = id,
            ParentId = forelder,
            Code = kode,
            Name = navn,
            ExternalId = $"ext-{id}",
            Description = $"beskrivelse {id}",
            OrganizationTypeId = Type,
            DateCreated = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateModified = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)
        };

    /// <summary>
    /// Kjører speilingen i en transaksjon som rulles tilbake. Én organisasjon finnes alt
    /// i basen med utdaterte verdier, så oppdateringsveien måles.
    /// </summary>
    private async Task<(Dictionary<int, Organization> Rader, int Nye, int Endrede, int Foreldre)>
        Speil(int buntstørrelse, params OrganizationDocument[] organisasjoner)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        await using (var kommando = new SqlCommand($"""
            INSERT INTO dbo.OrganizationType (Id, Name, Description, CreatedAt, UpdatedAt, IsDeleted)
            VALUES ({Type}, N'Gammel type', N'Gammel', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

            SET IDENTITY_INSERT dbo.Organization ON;

            INSERT INTO dbo.Organization
                (Id, ParentId, ExternalId, Code, Name, Description, OrganizationTypeId,
                 DateCreated, DateModified, ObservationCount, CreatedAt, UpdatedAt, IsDeleted)
            VALUES ({FinnesAlt}, NULL, N'gammel-ext', N'GAMMEL', N'Gammelt navn', N'Gammel',
                    {Type}, SYSUTCDATETIME(), SYSUTCDATETIME(), 4242,
                    SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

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

        var tjeneste = new OrganizationRefreshService(
            new Kilde(Typer(), organisasjoner),
            context,
            new OrganizationMirrorOptions { BatchSize = buntstørrelse },
            NullLogger<OrganizationRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        var ider = organisasjoner.Select(x => x.Id).Append(FinnesAlt).ToArray();

        var rader = await context.Set<Organization>()
            .AsNoTracking()
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id);

        await transaksjon.RollbackAsync();

        return (rader, utfall.Added, utfall.Changed, utfall.ParentsSet);
    }

    [Fact]
    public async Task Setter_inn_en_ny_organisasjon_med_id_fra_kilden()
    {
        var (rader, nye, _, _) = await Speil(1000, Org(Rot, "Tromsø museum", "TROM"));

        nye.Should().Be(1);
        rader[Rot].Name.Should().Be("Tromsø museum");
        rader[Rot].Code.Should().Be("TROM");
        rader[Rot].ExternalId.Should().Be($"ext-{Rot}");
    }

    /// <summary>
    /// ID-EN MÅ BEVARES. <c>observation.InstitutionOrgId = utgiver.Id</c> — en ny
    /// identity-verdi ville koblet observasjonene til feil utgiver. Samme krav som for
    /// områdene, og grunnen til at innsettingen går under <c>IDENTITY_INSERT</c>.
    /// </summary>
    [Fact]
    public async Task Bevarer_id_en_og_tildeler_ikke_en_ny()
    {
        var (rader, _, _, _) = await Speil(1000, Org(Rot, "Rot"));

        rader.Should().ContainKey(Rot);
        rader[Rot].Id.Should().Be(Rot);
    }

    /// <summary>
    /// FORELDREN HAR HØYERE Id ENN BARNET, og det er hele grunnen til topasset.
    /// <c>FK_dbo.Organization_dbo.Organization_ParentId</c> krever at foreldren finnes,
    /// og kilden leses i id-rekkefølge — så settes <c>ParentId</c> ved innsetting, bryter
    /// fremmednøkkelen her. Målt i kilden: 57 røtter mot 25 886 barn.
    /// </summary>
    [Fact]
    public async Task Setter_forelder_som_kommer_etter_barnet_i_id_rekkefolge()
    {
        var barnId = Rot - 5;

        var (rader, nye, _, foreldre) = await Speil(
            1000,
            Org(barnId, "Barn", forelder: Rot),
            Org(Rot, "Forelder"));

        nye.Should().Be(2);
        foreldre.Should().BeGreaterThan(0);
        rader[barnId].ParentId.Should().Be(Rot);
        rader[Rot].ParentId.Should().BeNull();
    }

    /// <summary>
    /// Og det må også holde når foreldren ligger i en SENERE bunt — buntstørrelsen her er
    /// 1, så barn og forelder skrives i hver sin runde.
    /// </summary>
    [Fact]
    public async Task Setter_forelder_pa_tvers_av_bunter()
    {
        var barnId = Rot - 5;

        var (rader, _, _, _) = await Speil(
            1,
            Org(barnId, "Barn", forelder: Rot),
            Org(Rot, "Forelder"));

        rader[barnId].ParentId.Should().Be(Rot);
    }

    [Fact]
    public async Task Oppdaterer_en_organisasjon_som_alt_fantes()
    {
        var (rader, nye, endrede, _) = await Speil(
            1000, Org(FinnesAlt, "Nytt navn", "NYKODE"));

        nye.Should().Be(0);
        endrede.Should().Be(1);
        rader[FinnesAlt].Name.Should().Be("Nytt navn");
        rader[FinnesAlt].Code.Should().Be("NYKODE");
    }

    /// <summary>
    /// <c>ObservationCount</c> ER VÅR, IKKE KILDENS. Den er et resultat av importen i vår
    /// base. Speilte vi den, ville tallet vært en løgn fra første natt — samme
    /// begrunnelse som for <c>Area.ObservationCount</c>.
    /// </summary>
    [Fact]
    public async Task Rorer_ikke_observasjonstellingen()
    {
        var (rader, _, _, _) = await Speil(1000, Org(FinnesAlt, "Nytt navn"));

        rader[FinnesAlt].ObservationCount.Should().Be(4242);
    }

    /// <summary>
    /// Organisasjonstypene må speiles FØR organisasjonene —
    /// <c>Organization.OrganizationTypeId</c> peker på dem.
    /// </summary>
    [Fact]
    public async Task Speiler_organisasjonstypene()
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

        var tjeneste = new OrganizationRefreshService(
            new Kilde(Typer(), Org(Rot, "Rot")),
            context,
            new OrganizationMirrorOptions(),
            NullLogger<OrganizationRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        utfall.Types.Should().Be(1);

        var type = await context.Set<OrganizationType>()
            .AsNoTracking()
            .FirstAsync(x => x.Id == Type);

        type.Name.Should().Be("Museum");

        await transaksjon.RollbackAsync();
    }

    /// <summary>
    /// TOM KILDE ER EN FEIL. Et tomt organisasjonsregister gjør at importen avviser
    /// absolutt alt med <c>InstitutionCodeNotKnown</c>, og kjøringen ser vellykket ut i
    /// Hangfire. Det skal ikke kunne skje stille.
    /// </summary>
    [Fact]
    public async Task Tom_kilde_kaster()
    {
        var handling = async () => await Speil(1000);

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("tomt");
    }
}
