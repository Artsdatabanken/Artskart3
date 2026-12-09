extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;
using OrganizationMirrorOptions = workers::Artskart3.Workers.Organizations.OrganizationMirrorOptions;
using OrganizationRefreshService = workers::Artskart3.Workers.Organizations.OrganizationRefreshService;
using SqlOrganizationSource = workers::Artskart3.Workers.Organizations.SqlOrganizationSource;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Organisasjonsspeilingen fra ende til ende: <see cref="SqlOrganizationSource"/> mot en
/// ekte kildebase, gjennom <see cref="OrganizationRefreshService"/>, inn i en ekte
/// målbase.
///
/// HVORFOR DEN MÅ FINNES. <c>OrganisasjonsspeilingIntegrationTests</c> bruker en
/// ATTRAPP-kilde og dekker bare skrivestien. Lesestien — SQL-en, kolonne-ordinalene,
/// buntingen på Id — var ikke dekket av noe. Det var nøyaktig det hullet som skjulte
/// <c>Centroid</c>-feilen i områdespeilingen til en ekte base avslørte den.
///
/// OPT-IN. Den krever to ekte baser og kjører ikke i en vanlig suite:
///
///     $env:ORG_SOURCE_CONNECTION = "Server=localhost;Database=...;Integrated Security=true;TrustServerCertificate=True"
///     $env:ORG_TARGET_CONNECTION = "Server=localhost;Database=...;Integrated Security=true;TrustServerCertificate=True"
///
/// MÅLBASEN SKRIVES TIL, og det er med vilje: 25 943 rader i en transaksjon som rulles
/// tilbake ville målt noe annet enn det speilingen faktisk gjør per bunt. Pek den på en
/// skrapbase.
/// </summary>
public class OrganisasjonsspeilingEndeTilEndeTests(ITestOutputHelper output)
{
    private const string Kilde = "ORG_SOURCE_CONNECTION";
    private const string Mal = "ORG_TARGET_CONNECTION";

    [Fact]
    public async Task Speiler_hele_registeret_fra_en_ekte_kildebase()
    {
        var kilde = Environment.GetEnvironmentVariable(Kilde);
        var mål = Environment.GetEnvironmentVariable(Mal);

        if (string.IsNullOrWhiteSpace(kilde) || string.IsNullOrWhiteSpace(mål))
        {
            output.WriteLine($"{Kilde} og/eller {Mal} er ikke satt - testen gjør ingenting.");

            return;
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(mål, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);

        var tjeneste = new OrganizationRefreshService(
            new SqlOrganizationSource(kilde, NullLogger<SqlOrganizationSource>.Instance),
            context,
            new OrganizationMirrorOptions(),
            NullLogger<OrganizationRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        output.WriteLine(
            $"Lest {utfall.Read}, nye {utfall.Added}, endret {utfall.Changed}, "
            + $"typer {utfall.Types}, foreldre {utfall.ParentsSet}");

        // --- Alt i kilden kom over ----------------------------------------
        var iKilden = await Tall(kilde, "SELECT COUNT(*) FROM dbo.Organization;");

        utfall.Read.Should().Be((int)iKilden, "buntingen på Id skal dekke hele registeret");

        var iMalet = await context.Set<Organization>().CountAsync();

        iMalet.Should().Be((int)iKilden);

        // --- Id-ene er bevart ---------------------------------------------
        //
        // Observation.InstitutionOrgId peker paa dem. Nye identity-verdier ville koblet
        // observasjonene til feil utgiver.
        var idSumKilde = await Tall(kilde, "SELECT SUM(CAST(Id AS bigint)) FROM dbo.Organization;");
        var idSumMal = await Tall(mål, "SELECT SUM(CAST(Id AS bigint)) FROM dbo.Organization;");

        idSumMal.Should().Be(idSumKilde, "id-ene skal være de samme, ikke nye");

        // --- Hierarkiet er satt, og peker samme vei -----------------------
        var foreldreKilde = await Tall(kilde,
            "SELECT COUNT(*) FROM dbo.Organization WHERE ParentId IS NOT NULL;");
        var foreldreMal = await Tall(mål,
            "SELECT COUNT(*) FROM dbo.Organization WHERE ParentId IS NOT NULL;");

        foreldreMal.Should().Be(foreldreKilde, "topasset skal ha satt alle foreldrekoblingene");

        var feilForeldre = await Tall(mål, """
            SELECT COUNT(*) FROM dbo.Organization o
            WHERE o.ParentId IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM dbo.Organization p WHERE p.Id = o.ParentId);
            """);

        feilForeldre.Should().Be(0, "ingen forelder skal mangle");

        // --- Utgiveroppslaget importen gjør, virker -----------------------
        //
        // DETTE ER HELE POENGET. ImportRecordIdStep slaar opp paa Code, og fant den ingen
        // utgiver ble hver post avvist med InstitutionCodeNotKnown.
        var medKode = await Tall(mål,
            "SELECT COUNT(*) FROM dbo.Organization WHERE Code IS NOT NULL AND Code <> '';");

        medKode.Should().BeGreaterThan(0, "uten koder kan importen ikke slå opp en utgiver");

        // --- Og en ny kjøring skal ikke rapportere nye rader --------------
        var andre = await tjeneste.RefreshAsync(CancellationToken.None);

        output.WriteLine(
            $"Andre kjøring: nye {andre.Added}, endret {andre.Changed}, "
            + $"foreldre {andre.ParentsSet}");

        andre.Added.Should().Be(0, "ingenting er nytt andre gang");
        andre.ParentsSet.Should().Be(0, "foreldrekoblingene står allerede riktig");
    }

    private static async Task<long> Tall(string connectionString, string sql)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync();

        await using var kommando = new SqlCommand(sql, tilkobling);

        return Convert.ToInt64(await kommando.ExecuteScalarAsync());
    }
}
