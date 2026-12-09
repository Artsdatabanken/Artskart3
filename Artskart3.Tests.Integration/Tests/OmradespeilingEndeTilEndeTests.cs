extern alias workers;

using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import.Writing;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;
using AreaMirrorOptions = workers::Artskart3.Workers.Areas.AreaMirrorOptions;
using AreaRefreshService = workers::Artskart3.Workers.Areas.AreaRefreshService;
using SqlAreaSource = workers::Artskart3.Workers.Areas.SqlAreaSource;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Områdespeilingen fra ende til ende: <see cref="SqlAreaSource"/> mot en ekte kildebase,
/// gjennom <see cref="AreaRefreshService"/>, inn i en ekte målbase.
///
/// HVORFOR DEN MÅ FINNES. <c>OmradespeilingIntegrationTests</c> bruker en ATTRAPP-kilde
/// og dekker bare skrivestien. Lesestien — SQL-en i <c>SqlAreaSource</c>,
/// kolonne-ordinalene, <c>STAsBinary()</c>, buntingen på Id — var ikke dekket av noe,
/// og det er den som møter 4 224 områder og 82 MB geometri først.
///
/// OPT-IN, SOM SKRIVETESTENE. Den krever to ekte baser og kjører ikke i en vanlig suite:
///
///     $env:AREA_SOURCE_CONNECTION = "Server=localhost;Database=...;Integrated Security=true;TrustServerCertificate=True"
///     $env:AREA_TARGET_CONNECTION = "Server=localhost;Database=...;Integrated Security=true;TrustServerCertificate=True"
///
/// MÅLBASEN SKRIVES TIL, og det er med vilje: 4 224 områder med geometri i en
/// transaksjon som rulles tilbake ville målt noe annet enn det speilingen faktisk gjør
/// per bunt. Pek den på en skrapbase.
/// </summary>
public class OmradespeilingEndeTilEndeTests(ITestOutputHelper output)
{
    private const string Kilde = "AREA_SOURCE_CONNECTION";
    private const string Mal = "AREA_TARGET_CONNECTION";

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

        var tjeneste = new AreaRefreshService(
            new SqlAreaSource(kilde, ImportStagingSchema.Srid, NullLogger<SqlAreaSource>.Instance),
            context,
            new AreaMirrorOptions(),
            NullLogger<AreaRefreshService>.Instance);

        var utfall = await tjeneste.RefreshAsync(CancellationToken.None);

        output.WriteLine(
            $"Lest {utfall.Read}, nye {utfall.Added}, endret {utfall.Changed}, "
            + $"geometri/IsCurrent endret {utfall.GeometryChanged}");

        // --- Alt i kilden kom over ----------------------------------------
        var iKilden = await Tall(kilde, "SELECT COUNT(*) FROM dbo.Area;");

        utfall.Read.Should().Be((int)iKilden, "buntingen på Id skal dekke hele registeret");

        var iMalet = await context.Set<Area>().CountAsync();

        iMalet.Should().Be((int)iKilden);

        // --- Geometrien er lesbar, gyldig og har VÅR srid -----------------
        //
        // ULIK SRID ER DEN STILLE FEILEN: en romlig operasjon mellom to SRID-er gir NULL,
        // ikke «nei», så områdetilknytningen ville blitt tom uten en feilmelding.
        var srider = await Tall(mål,
            "SELECT COUNT(DISTINCT WktPolygon.STSrid) FROM dbo.Area WHERE WktPolygon IS NOT NULL;");

        srider.Should().Be(1, "hele registeret skal ha samme SRID");

        var vårSrid = await Tall(mål,
            $"SELECT COUNT(*) FROM dbo.Area WHERE WktPolygon IS NOT NULL AND WktPolygon.STSrid <> {ImportStagingSchema.Srid};");

        vårSrid.Should().Be(0, $"geometrien skal merkes {ImportStagingSchema.Srid}");

        var ugyldige = await Tall(mål,
            "SELECT COUNT(*) FROM dbo.Area WHERE WktPolygon IS NOT NULL AND WktPolygon.STIsValid() = 0;");

        ugyldige.Should().Be(0, "MakeValid() kjøres på innsetting");

        // --- Id-ene er bevart ---------------------------------------------
        //
        // LocationAreas, ObservationEntityIndex og frontendens områdefilter peker på dem.
        var idSumKilde = await Tall(kilde, "SELECT SUM(CAST(Id AS bigint)) FROM dbo.Area;");
        var idSumMal = await Tall(mål, "SELECT SUM(CAST(Id AS bigint)) FROM dbo.Area;");

        idSumMal.Should().Be(idSumKilde, "id-ene skal være de samme, ikke nye");

        // --- Centroid er beregnet av basen, ikke kopiert -------------------
        var utenSentroide = await Tall(mål,
            "SELECT COUNT(*) FROM dbo.Area WHERE WktPolygon IS NOT NULL AND Centroid IS NULL;");

        utenSentroide.Should().Be(0, "Centroid er [WktPolygon].[STCentroid]() og fylles av basen");

        // --- Og en ny kjøring skal ikke rapportere endringer ---------------
        //
        // DETTE ER DEN VIKTIGSTE PÅSTANDEN. Var geometrisammenligningen ustabil — som
        // byte-sammenligning på WKB var — ville andre kjøring meldt alle 4 224 som endret,
        // og advarselen om foreldet LocationAreas blitt støy ingen leser.
        var andre = await tjeneste.RefreshAsync(CancellationToken.None);

        output.WriteLine(
            $"Andre kjøring: nye {andre.Added}, endret {andre.Changed}, "
            + $"geometri/IsCurrent endret {andre.GeometryChanged}");

        andre.Added.Should().Be(0, "ingenting er nytt andre gang");
        andre.GeometryChanged.Should().Be(0, "geometrien er uendret mellom to kjøringer");
    }

    private static async Task<long> Tall(string connectionString, string sql)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync();

        await using var kommando = new SqlCommand(sql, tilkobling);

        return Convert.ToInt64(await kommando.ExecuteScalarAsync());
    }
}
