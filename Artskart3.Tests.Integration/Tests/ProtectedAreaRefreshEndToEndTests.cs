extern alias workers;

using Artskart3.Core.Application.Areas;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Persistence;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;
using ArcGisProtectedAreaSource = workers::Artskart3.Workers.Areas.ArcGisProtectedAreaSource;
using ProtectedAreaOptions = workers::Artskart3.Workers.Areas.ProtectedAreaOptions;
using ProtectedAreaRefreshService = workers::Artskart3.Workers.Areas.ProtectedAreaRefreshService;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Henter verneområdene fra Miljødirektoratet og skriver dem inn i en Artskart 3-base.
/// Se plan 4.12.10.
///
/// KREVER NETT og en merket gullbase:
///
///   $env:ARTSKART_GULLSETT_CONNECTION = "...initial catalog=Artskart3Index_GullsettMedium..."
///   dotnet test Artskart3.Tests.Integration --filter "FullyQualifiedName~ProtectedAreaRefreshEndToEnd"
///
/// SAMME GJERDE SOM TAKSONOMISPEILINGEN: markørtabellen <c>__Gullsett</c>. Hentingen
/// skriver til <c>Area</c>, og den skal ikke røres i en base som ikke er merket.
///
/// HENTINGEN TAR OMTRENT HALVANNET MINUTT — 37 sider, 124 MB.
/// </summary>
public class ProtectedAreaRefreshEndToEndTests
{
    private readonly ITestOutputHelper _output;

    public ProtectedAreaRefreshEndToEndTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task Henter_verneomraadene_fra_miljodirektoratet()
    {
        var gullbase = Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_CONNECTION");

        if (string.IsNullOrWhiteSpace(gullbase))
        {
            _output.WriteLine("ARTSKART_GULLSETT_CONNECTION må være satt - testen gjør ingenting.");
            return;
        }

        await KrevGullbase(gullbase);

        var oppsett = new ProtectedAreaOptions();
        var før = await LesTilstand(gullbase, oppsett.AreaTypeId);

        await using var leverandør = Bygg(gullbase, oppsett);
        using var scope = leverandør.CreateScope();

        var tjeneste = scope.ServiceProvider.GetRequiredService<ProtectedAreaRefreshService>();

        var klokke = System.Diagnostics.Stopwatch.StartNew();
        var resultat = await tjeneste.RefreshAsync(CancellationToken.None);
        klokke.Stop();

        var etter = await LesTilstand(gullbase, oppsett.AreaTypeId);

        _output.WriteLine("=== Henting av verneområder ===");
        _output.WriteLine($"Lest {resultat.Lest}, nye {resultat.Nye}, endret {resultat.Endret}, "
                          + $"merket historisk {resultat.Historiske}");
        _output.WriteLine($"Tid: {klokke.Elapsed.TotalSeconds:F1} s");
        _output.WriteLine(string.Empty);
        _output.WriteLine($"Rader i Area (type {oppsett.AreaTypeId}): {før.Antall} -> {etter.Antall}");
        _output.WriteLine($"Herav IsCurrent = 1:                    {før.Gjeldende} -> {etter.Gjeldende}");
        _output.WriteLine(string.Empty);

        // Alle naturvernId skal starte med VV. Står det noe annet i kilden, skal det
        // fram i loggen og ikke forbi i stillhet.
        var avvikende = await LesFiderSomIkkeStarterMedVv(gullbase, oppsett.AreaTypeId);

        if (avvikende.Count == 0)
        {
            _output.WriteLine("Alle Fid-er følger mønsteret «Naturbase VV...».");
        }
        else
        {
            _output.WriteLine($"FID-ER SOM IKKE STARTER MED «Naturbase VV» ({avvikende.Count}):");
            foreach (var fid in avvikende) _output.WriteLine($"  {fid}");
        }

        resultat.Lest.Should().BeGreaterThan(3000, "kilden hadde 3 514 områder 30. oktober 2026");
        etter.Antall.Should().BeGreaterThanOrEqualTo(før.Antall, "hentingen skal aldri slette rader");
    }

    private static async Task KrevGullbase(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.tables WHERE name = '__Gullsett';", connection);

        var markør = (int)(await command.ExecuteScalarAsync())!;

        markør.Should().Be(1, "hentingen skriver, og skal bare kjøre mot en merket gullbase");
    }

    private static ServiceProvider Bygg(string gullbase, ProtectedAreaOptions oppsett)
    {
        var services = new ServiceCollection();

        services.AddLogging(x => x.SetMinimumLevel(LogLevel.Information).AddSimpleConsole());

        services.AddSingleton(oppsett);
        services.AddSingleton<ICoordinateTransformer, ProjNetCoordinateTransformer>();

        services.AddHttpClient<IProtectedAreaSource, ArcGisProtectedAreaSource>((sp, klient) =>
        {
            klient.Timeout = sp.GetRequiredService<ProtectedAreaOptions>().RequestTimeout;
        });

        services.AddDbContext<ArtskartDbContext>(options =>
        {
            options.UseSqlServer(gullbase, sql =>
            {
                sql.UseNetTopologySuite();
                sql.CommandTimeout(1800);
            });

            options.ConfigureWarnings(w =>
                w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });

        services.AddScoped<IArtsKartDbContext>(sp => sp.GetRequiredService<ArtskartDbContext>());
        services.AddScoped<ProtectedAreaRefreshService>();

        return services.BuildServiceProvider();
    }

    private static async Task<(int Antall, int Gjeldende)> LesTilstand(string connectionString, int areaTypeId)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT COUNT(*), SUM(CASE WHEN IsCurrent = 1 THEN 1 ELSE 0 END) "
            + "FROM dbo.Area WHERE AreaTypeId = @type;", connection) { CommandTimeout = 600 };

        command.Parameters.AddWithValue("@type", areaTypeId);

        await using var leser = await command.ExecuteReaderAsync();
        await leser.ReadAsync();

        return (leser.GetInt32(0), leser.IsDBNull(1) ? 0 : leser.GetInt32(1));
    }

    private static async Task<List<string>> LesFiderSomIkkeStarterMedVv(string connectionString, int areaTypeId)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT Fid FROM dbo.Area "
            + "WHERE AreaTypeId = @type AND Fid NOT LIKE 'Naturbase VV%' "
            + "ORDER BY Fid;", connection) { CommandTimeout = 600 };

        command.Parameters.AddWithValue("@type", areaTypeId);

        var resultat = new List<string>();

        await using var leser = await command.ExecuteReaderAsync();

        while (await leser.ReadAsync()) resultat.Add(leser.GetString(0));

        return resultat;
    }
}
