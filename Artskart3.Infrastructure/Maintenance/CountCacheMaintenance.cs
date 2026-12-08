using System.Diagnostics;
using System.Reflection;
using Artskart3.Core.Application.Maintenance;
using Artskart3.Core.Application.Services;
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

    private const string OmrådeTilstand = "dbo.AreaCountCacheState";
    private const string LokasjonTilstand = "dbo.LocationCountCacheState";
    private const string FasettTilstand = "dbo.FacetCountCacheState";

    /// <summary>
    /// Leser hvilke buffere som er klare og setter alle til 'Building' i samme batch.
    /// Lokasjonsbufferen bygges med områdebufferens skjemaversjon, som i helsesjekken.
    /// </summary>
    private const string LesOgUgyldiggjør = $"""
        SELECT
            CAST(CASE WHEN EXISTS (SELECT 1 FROM {OmrådeTilstand} WHERE Id = 1 AND Status = 'Ready' AND SchemaVersion = @omrade) THEN 1 ELSE 0 END AS bit),
            CAST(CASE WHEN EXISTS (SELECT 1 FROM {LokasjonTilstand} WHERE Id = 1 AND Status = 'Ready' AND SchemaVersion = @omrade) THEN 1 ELSE 0 END AS bit),
            CAST(CASE WHEN EXISTS (SELECT 1 FROM {FasettTilstand} WHERE Id = 1 AND Status = 'Ready' AND SchemaVersion = @fasett) THEN 1 ELSE 0 END AS bit);

        UPDATE {OmrådeTilstand} SET Status = 'Building';
        UPDATE {LokasjonTilstand} SET Status = 'Building';
        UPDATE {FasettTilstand} SET Status = 'Building';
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

    public async Task<CountCacheReadiness> UgyldiggjørAsync(CancellationToken cancellationToken)
    {
        await using var tilkobling = new SqlConnection(_innstillinger.ConnectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(LesOgUgyldiggjør, tilkobling) { CommandTimeout = 60 };
        kommando.Parameters.Add("@omrade", System.Data.SqlDbType.Int).Value = AreaCountCacheDimensions.SchemaVersion;
        kommando.Parameters.Add("@fasett", System.Data.SqlDbType.Int).Value = FacetCountCacheDimensions.SchemaVersion;

        var klare = CountCacheReadiness.None;

        await using (var leser = await kommando.ExecuteReaderAsync(cancellationToken))
        {
            if (await leser.ReadAsync(cancellationToken))
                klare = new CountCacheReadiness(leser.GetBoolean(0), leser.GetBoolean(1), leser.GetBoolean(2));
        }

        _logger.LogInformation(
            "Tellebufferne er satt til Building. Kallene aggregerer live til de er klare igjen: "
            + "riktige svar, men tregere. Klare for: omrade {Omrade}, lokasjon {Lokasjon}, fasett {Fasett}",
            klare.Area, klare.Location, klare.Facet);

        return klare;
    }

    public async Task GjenopprettAsync(CountCacheReadiness før, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(før);

        if (!før.Area)
        {
            _logger.LogInformation("Omradebufferen var ikke klar. Alle tre bygges.");
            await ByggOmAsync(cancellationToken);
            return;
        }

        // Områdebufferen må stå som Ready før de andre bygges: skriptene deres krever det.
        await SettReadyAsync(OmrådeTilstand, cancellationToken);

        if (før.Location) await SettReadyAsync(LokasjonTilstand, cancellationToken);
        else await KjørSkriptAsync("lokasjonsbufferen", LokasjonSkript, cancellationToken);

        if (før.Facet) await SettReadyAsync(FasettTilstand, cancellationToken);
        else await KjørSkriptAsync("fasettbufferen", FasettSkript, cancellationToken);

        _logger.LogInformation(
            "Tellebufferne er klare. Importen skrev ingen rader, saa bare de som ikke var klare ble bygget.");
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

    private async Task SettReadyAsync(string tilstandstabell, CancellationToken cancellationToken)
    {
        await using var tilkobling = new SqlConnection(_innstillinger.ConnectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(
            $"UPDATE {tilstandstabell} SET Status = 'Ready';", tilkobling) { CommandTimeout = 60 };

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
