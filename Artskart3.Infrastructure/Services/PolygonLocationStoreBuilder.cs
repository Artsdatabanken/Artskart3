using Artskart3.Core.Application.Services.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Services;

/// <summary>
/// Bygger polygondatasettet i bakgrunnen ved oppstart. ÉN gang.
///
/// IKKE BLOKKERENDE MED VILJE
/// Byggingen leser noen millioner rader og tar titalls sekunder. Gjøres den
/// synkront, serverer ikke API-et trafikk før den er ferdig. I stedet svarer
/// <see cref="IPolygonLocationStore.TryQuery"/> null til datasettet står klart,
/// og polygonkallene går mot databasen som før i mellomtiden.
///
/// Feiler byggingen, logges det og API-et fortsetter på databasestien. Et
/// minnelager som ikke kom opp skal ikke ta ned tjenesten.
///
/// PERIODISK OMBYGGING, HVER TIME
/// Datasettet bygges ved oppstart og deretter på en timer, samme intervall som
/// <c>AreaHierarchyService</c> og <c>TaxonHierarchyService</c>. Det er nødvendig fordi
/// <c>ImportJob</c> nå kjører nattlig og skriver til både <c>Observation</c> og
/// <c>Location</c>: uten ombygging ville polygonlaget stått frosset på det
/// prosessoppstarten så, og bare en omstart fått det à jour.
///
/// DET ER TRYGT FORDI DATASETTET PUBLISERES SOM ETT SNAPSHOT
/// <c>PolygonLocationStore</c> samler arrayene, oppslagsordbøkene og tellerne i én
/// <c>Datasett</c>-instans, bygger en ny i lokale variabler, og publiserer den med én
/// volatile referanseskriving. <c>TryQuery</c> fanger referansen én gang i en lokal
/// variabel og leser alt derfra.
///
/// Det løser det som gjorde ombygging umulig før: lastemetodene skrev rett inn i de
/// parallelle arrayene, og en leser som alt var inne i en skanning kunne få rad i fra
/// det nye datasettet og rad j fra det gamle — eller indeksere et nytt array med gamle
/// forskyvninger, som gir gale antall eller en IndexOutOfRangeException. Å nekte NYE
/// lesere adgang hjalp ikke: en leser forbi sjekken leser videre.
///
/// NÅ SERVERER DET GAMLE DATASETTET MENS DET NYE BYGGES, en mislykket ombygging
/// publiserer ingenting, og leserne ser aldri en blanding.
///
/// KOSTNADEN ER TOPPMINNET: begge datasettene finnes samtidig under ombyggingen, altså
/// omtrent det dobbelte av de ~360 MB pluss byggeoverhead. Det må det være takhøyde for
/// i minnegrensen.
/// </summary>
public sealed class PolygonLocationStoreBuilder : BackgroundService
{
    private readonly IPolygonLocationStore _store;
    private readonly ILogger<PolygonLocationStoreBuilder> _logger;

    public PolygonLocationStoreBuilder(
        IPolygonLocationStore store, ILogger<PolygonLocationStoreBuilder> logger)
    {
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Hvor ofte datasettet bygges om. Samme intervall som
    /// <c>AreaHierarchyService</c> og <c>TaxonHierarchyService</c> bruker, og av samme
    /// grunn: importen kjører nattlig, og en times forsinkelse på nye polygoner er
    /// usynlig for brukeren.
    /// </summary>
    private static readonly TimeSpan Ombyggingsintervall = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Slipper oppstarten fram først. Uten dette konkurrerer byggingen med
        // alt annet som initialiseres.
        await Task.Yield();

        await ByggAsync("Bygger polygondatasettet i minnet", stoppingToken);

        using var timer = new PeriodicTimer(Ombyggingsintervall);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await ByggAsync("Bygger polygondatasettet om", stoppingToken);
        }
    }

    /// <summary>
    /// KASTER IKKE. En mislykket ombygging skal ikke ta ned verten, og den skal ikke
    /// stoppe løkken: det forrige datasettet står urørt, så utfallet er «like gammelt
    /// som før», ikke «borte». Neste time prøver igjen.
    /// </summary>
    private async Task ByggAsync(string melding, CancellationToken stoppingToken)
    {
        try
        {
            _logger.LogInformation("{Melding}...", melding);
            await _store.BuildAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Bygging av polygondatasettet avbrutt ved nedstenging.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Bygging av polygondatasettet feilet. Polygonsoket bruker det forrige "
                + "datasettet, eller databasen hvis ingen finnes.");
        }
    }
}
