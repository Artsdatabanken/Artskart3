using System.Diagnostics;
using System.Reflection;
using Artskart3.Core.Application.Maintenance;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Maintenance;

/// <summary>
/// Kjører byggeskriptene for tellebufferne og <c>HistoricalAreaLocation</c>.
///
/// SAMME SKRIPT SOM MIGRASJONENE, lest som innebygde ressurser. Kopieres SQL-en inn
/// her i stedet, driver de to fra hverandre ved første rettelse — og da bygger
/// importen en buffer som ikke er den oppslaget forventer.
///
/// RÅ SQL OG EGEN TILKOBLING, ikke EF. Skriptene er mengdeoperasjoner over hele basen
/// og trenger en helt annen tidsgrense enn resten av løsningen. Samme valg som
/// <see cref="ObservationCountService"/>.
///
/// HVER OPERASJON FOR SEG, UTEN FELLES TRANSAKSJON. Byggeskriptene tømmer og bygger, og
/// en transaksjon rundt 24 minutter med TRUNCATE ville holdt låser gjennom hele
/// kjøringen. Feiler det andre skriptet, står det første bygget — og en halvbygget
/// buffer er ikke en ugyldig tilstand, bare en som ikke er <c>'Ready'</c>.
/// </summary>
public class CountCacheMaintenance : ICountCacheMaintenance
{
    private const string OmrådeSkript = "Artskart3.Infrastructure.Scripts.BuildAreaCountCache.sql";
    private const string LokasjonSkript = "Artskart3.Infrastructure.Scripts.BuildLocationCountCache.sql";
    private const string FasettSkript = "Artskart3.Infrastructure.Scripts.BuildFacetCountCache.sql";
    private const string HistoriskSkript = "Artskart3.Infrastructure.Scripts.BuildHistoricalAreaLocations.sql";

    /// <summary>
    /// Alle tre tilstandstabellene i én setning. Samme mønster som
    /// <c>20261021125247_AddFilterMaskToCountCaches</c> bruker.
    /// </summary>
    private const string SettStatus = """
        UPDATE dbo.AreaCountCacheState SET Status = @status;
        UPDATE dbo.LocationCountCacheState SET Status = @status;
        UPDATE dbo.FacetCountCacheState SET Status = @status;
        """;

    private readonly MaintenanceOptions _innstillinger;
    private readonly ILogger<CountCacheMaintenance> _logger;

    public CountCacheMaintenance(MaintenanceOptions innstillinger, ILogger<CountCacheMaintenance> logger)
    {
        if (string.IsNullOrWhiteSpace(innstillinger.ConnectionString))
        {
            throw new ArgumentException(
                "Buffervedlikeholdet trenger en tilkoblingsstreng.", nameof(innstillinger));
        }

        _innstillinger = innstillinger;
        _logger = logger;
    }

    public async Task UgyldiggjørAsync(CancellationToken cancellationToken)
    {
        await SettStatusAsync("Building", cancellationToken);

        _logger.LogInformation(
            "Tellebufferne er satt til Building. Omrade- og lokasjonskall aggregerer live "
            + "til de er bygget igjen: riktige svar, men tregere.");
    }

    public async Task GjenopprettAsync(CancellationToken cancellationToken)
    {
        await SettStatusAsync("Ready", cancellationToken);

        _logger.LogInformation(
            "Tellebufferne er satt tilbake til Ready uten ombygging. Importen skrev ingen "
            + "rader, saa innholdet er like gyldig som for.");
    }

    public async Task ByggOmAsync(CancellationToken cancellationToken)
    {
        // Områdebufferen FØRST — den eier AreaCountCacheBucketMember, som de andre
        // slår opp i. Feiler den, skal de andre ikke kjøre: de ville bygget på
        // foreldede bøtter, og et fylkesvalg ville stille gitt et tomt kart.
        await KjørSkriptAsync("omradebufferen", OmrådeSkript, cancellationToken);
        await KjørSkriptAsync("lokasjonsbufferen", LokasjonSkript, cancellationToken);
        await KjørSkriptAsync("fasettbufferen", FasettSkript, cancellationToken);
    }

    public Task ByggHistoriskeOmrådekoblingerAsync(CancellationToken cancellationToken) =>
        KjørSkriptAsync("historiske omradekoblinger", HistoriskSkript, cancellationToken);

    private async Task SettStatusAsync(string status, CancellationToken cancellationToken)
    {
        await using var tilkobling = new SqlConnection(_innstillinger.ConnectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(SettStatus, tilkobling) { CommandTimeout = 60 };
        kommando.Parameters.Add("@status", System.Data.SqlDbType.NVarChar, 20).Value = status;

        await kommando.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task KjørSkriptAsync(string navn, string ressurs, CancellationToken cancellationToken)
    {
        var sql = LesSkript(ressurs);
        var klokke = Stopwatch.StartNew();

        await using var tilkobling = new SqlConnection(_innstillinger.ConnectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(sql, tilkobling)
        {
            CommandTimeout = _innstillinger.CommandTimeoutSeconds
        };

        await kommando.ExecuteNonQueryAsync(cancellationToken);

        klokke.Stop();

        _logger.LogInformation(
            "{Navn} bygget pa {Sekunder} s", navn, Math.Round(klokke.Elapsed.TotalSeconds, 1));
    }

    private static string LesSkript(string ressurs)
    {
        var assembly = Assembly.GetExecutingAssembly();

        using var strøm = assembly.GetManifestResourceStream(ressurs)
            ?? throw new InvalidOperationException(
                $"Fant ikke den innebygde ressursen {ressurs}. "
                + "Er EmbeddedResource-oppforingen for skriptet fjernet fra csproj-en?");

        using var leser = new StreamReader(strøm);

        return leser.ReadToEnd();
    }
}
