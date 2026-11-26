extern alias workers;

using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.DependencyInjection;
using Artskart3.Infrastructure.Import.Writing;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;
using ImportJob = workers::Artskart3.Workers.Import.ImportJob;
using ImportService = workers::Artskart3.Workers.Import.ImportService;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Kjører et gullsett inn i gullbasen, slik paritetsriggen skal gjøre det (plan 4.8.3).
///
/// FORSKJELLEN FRA <see cref="ImportNodeEndToEndTests"/> er at denne kjører FLERE noder
/// inn i SAMME base og <b>tømmer den ikke</b>. Et gullsett er summen av nodene sine, og
/// Artskart 2s fasit er bygget på samme vis — én base, alle nodene i settet. Rundturs-
/// testene tømmer med vilje, og det er riktig for dem; her ville det slettet settet.
///
/// KREVER:
///
///   $env:ARTSKART_CACHE_CONNECTION    = "...initial catalog=Artskart2Cache-2026-9-22-14-36..."
///   $env:ARTSKART_GULLSETT_CONNECTION = "...initial catalog=Artskart3Index_GullsettMedium..."
///   $env:ARTSKART_GULLSETT_NODES      = "135,194,43,39,59,23,101"
///   $env:ARTSKART_ANNOTASJONER        = "C:\AnnotasjonsFikstur"   (valgfri, fase 10)
///   dotnet test Artskart3.Tests.Integration --filter "FullyQualifiedName~ImportGullsett"
///
/// MINSTE NODE FØRST er verdt å holde på: en konfigurasjonsfeil viser seg da på sekunder
/// i stedet for etter at node 101 har brukt åtte minutter på å lese 1,85 millioner poster.
///
/// NODE 23 ER DEDUPLISERINGSTESTEN. «Vascular Plants, Field notes, Oslo (O) UiO» har
/// 1 490 967 cacheposter fordelt på 11 160 lokaliteter — 133 poster per lokalitetsrad,
/// mot 62 for node 101 og 4 for node 59. Feltnotater har fritekst stedsnavn per post, så
/// det er 133 sjanser per rad for at <c>Locality</c>, <c>LocationId</c> eller lat/lon er
/// ulike på postene som deler nøkkelen. Det er nettopp avgjørelsen
/// <c>ImportBatch.Foretrekkes</c> tar, og ingen annen node i settet presser den like
/// hardt. Noden har 0 rader i <c>_ScrubTargets</c> — ingen funn av de 27 sensitive
/// artene — så den krever ingen skrubbing.
///
/// EGET GJERDE: markørtabellen <c>__Gullsett</c>. Gullbasen skal med vilje <i>ikke</i>
/// ha <c>__ImportWriteTest</c> — da kan ingen rundturstest tømme den, og denne testen
/// kan ikke treffe skrivetestbasen.
///
/// NODENE MÅ FINNES I <c>DataSource</c>, og basen må ha referansedata (områder,
/// taksonomi, organisasjoner, kategorier) og minst én rad i
/// <c>ProsessEngineHistory</c>. Registeret fylles ellers av speilingen fra Artskart 2
/// (plan 4.9.2, åpent spørsmål 2e).
///
/// NODE 39 OG 59 HAR DE SENSITIVE FUNNENE, 750 til sammen. Begge løsningene maskerer dem
/// nå (fase 8 er portert), så maskeringsmålene i riggen skal gi 0 — se områdene
/// <c>Maskering</c>, <c>Maskering felt</c>, <c>Maskering detaljer</c>,
/// <c>Maskering medier</c> og <c>SensitiveObservationData</c> i
/// <c>04-SammenlignGullsett.sql</c>. Cache-kopien er dessuten skrubbet, så det er falske
/// koordinater som maskeres — riktig mekanisme, feil sted, som er hele poenget med
/// riggen.
///
/// LITE-SETTET ER FIRE NODER: <c>135,194,43,39</c>, 161 586 cacheposter. Begge sider er
/// bygget med alle fire — A2 85 413 observasjoner, A3 85 411 — og node 39 bærer settets
/// eneste maskeringsdekning: 742 maskerte poster, samme antall i begge.
/// </summary>
public class ImportGullsettTests
{
    private readonly ITestOutputHelper _output;

    public ImportGullsettTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task Importerer_gullsettet()
    {
        var cache = Environment.GetEnvironmentVariable("ARTSKART_CACHE_CONNECTION");
        var gullbase = Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_CONNECTION");
        var noder = LesNoder(Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_NODES"));

        if (string.IsNullOrWhiteSpace(cache) || string.IsNullOrWhiteSpace(gullbase) || noder.Length == 0)
        {
            _output.WriteLine("ARTSKART_CACHE_CONNECTION, ARTSKART_GULLSETT_CONNECTION og "
                              + "ARTSKART_GULLSETT_NODES må være satt - testen gjør ingenting.");
            return;
        }

        await KrevGullbase(gullbase);

        // Tømming er opt-in. En kjøring uten den oppdaterer postene den ser igjen
        // (MERGE på ProxyId), men den fjerner ikke rader fra en tidligere kjøring som
        // nå blir avvist. Skal målingen være ren etter en kodeendring, sett flagget.
        if (Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_RYDD") == "1")
        {
            await Rydd(gullbase);
            _output.WriteLine("Gullbasen er tømt før kjøringen.");
        }

        // RADTALLENE LESES FØR OG ETTER, og påstandene gjelder DIFFERANSEN.
        //
        // `LesAntall` filtrerer bare `Observation` og `Location` på node; de tolv
        // andre tabellene telles ufiltrert, fordi de ikke har en NodeId-kolonne.
        // Det går bra når hele settet importeres i én kjøring inn i en tom base —
        // men paritetsriggens driver kjører ÉN node per kjøring inn i en base som
        // akkumulerer, og da sammenligner påstandene et nodefiltrert tall mot et
        // tall for hele tabellen.
        //
        // MÅLT 5. november 2026: node 350 skrev 5 observasjoner, men
        // `ObservationTaxonHierarchy` sto på 6 — node 16s ene rad fra en tidligere
        // kjøring lå fortsatt der. Påstanden «én rad per observasjon» feilet på noe
        // som var helt riktig.
        var før = await LesAntall(gullbase, noder);

        await using var leverandør = Bygg(cache, gullbase, noder);
        using var scope = leverandør.CreateScope();

        var tjeneste = scope.ServiceProvider.GetRequiredService<ImportService>();
        var resultater = await tjeneste.ImportActiveNodesAsync(CancellationToken.None);

        _output.WriteLine($"=== Gullsett: node {string.Join(", ", noder)} ===");
        _output.WriteLine("Node   Lest  Importert  Avvist  Slettet  Ulesbare  Lokaliteter  Runder   Sek");

        foreach (var r in resultater)
        {
            _output.WriteLine(
                $"{r.NodeId,4} {r.Read,6} {r.Imported,10} {r.Rejected,7} {r.Deleted,8} "
                + $"{r.Malformed,9} {r.Locations,12} {r.Rounds,7} {r.Elapsed.TotalSeconds,5:F1}");
        }

        _output.WriteLine(
            $"Sum  {resultater.Sum(x => x.Read),6} {resultater.Sum(x => x.Imported),10} "
            + $"{resultater.Sum(x => x.Rejected),7}");

        // DRIVEREN LESER DENNE LINJEN. En stoppet node er hverken ferdig eller feilet,
        // og uten et eget merke i utdata ville den sett ut som en vellykket node med
        // mistenkelig faa poster — og blitt maalt mot Artskart 2 i den tilstanden.
        var stoppede = resultater.Where(x => x.Stopped).Select(x => x.NodeId).ToList();

        if (stoppede.Count > 0)
        {
            _output.WriteLine(
                $"STOPPET: node {string.Join(", ", stoppede)} stanset mellom to runder og er "
                + "ikke ferdig lest. Vannmerket staar, saa en ny kjoring fortsetter der.");
        }

        var etter = await LesAntall(gullbase, noder);
        var skrevet = etter.ToDictionary(x => x.Key, x => x.Value - før.GetValueOrDefault(x.Key));

        foreach (var (tabell, antall) in etter)
        {
            var delta = skrevet[tabell];
            _output.WriteLine($"{tabell,-28} {antall,9}"
                              + (før.GetValueOrDefault(tabell) > 0 ? $"   (+{delta} denne kjøringen)" : string.Empty));
        }

        resultater.Should().HaveCount(noder.Length,
            "en node som feiler blir logget og hoppet over, og da er settet ikke komplett");

        skrevet["Observation"].Should().Be(resultater.Sum(x => x.Imported));

        // LOKALITETSPASTANDEN GJELDER BARE EN NODE SOM KJORES FRA START.
        //
        // `Locations` teller lokalitetene rundene skrev, og LocationIdCache sorger for
        // at en lokalitet bare telles en gang per PROSESS. Gjenopptas en node i en ny
        // prosess, er bufferet tomt, og lokaliteter som alt ble opprettet for stoppen
        // telles pa nytt - mens MERGE-en ikke lager en ny rad for dem.
        //
        // Malt 13. november 2026: node 132 stoppet pa 7 500 poster og ble gjenopptatt.
        // Importen meldte 581 lokaliteter, basen fikk 439 nye - de 142 som manglet var
        // nettopp dem det forste segmentet alt hadde opprettet. Ingenting var galt med
        // dataene: noden endte pa 20 119 observasjoner, som en sammenhengende kjoring.
        //
        // `for` er talt for de samme nodene, sa rader fra for betyr en gjenopptakelse.
        var gjenopptatt = før.GetValueOrDefault("Observation") > 0;

        if (gjenopptatt)
        {
            skrevet["Location"].Should().BeLessThanOrEqualTo(resultater.Sum(x => x.Locations),
                "en gjenopptatt node teller lokaliteter den alt har opprettet pa nytt");
        }
        else
        {
            skrevet["Location"].Should().Be(resultater.Sum(x => x.Locations));
        }

        skrevet["ObservationTaxonHierarchy"].Should().Be(skrevet["Observation"],
            "én rad per observasjon");

        // STRENGT STØRRE KREVER AT NOE BLE SKREVET. En node der alt er slettemerket
        // i cachen importerer null, og da er 0 > 0 falsk — uten at noe er galt.
        // Driveren hopper over slike noder, men påstanden skal ikke være en felle.
        //
        // OG DEN KREVER AT MINST ÉN LOKALITET LIGGER I ET OMRÅDE.
        //
        // Målt på node 295, 5. november 2026: 3 851 observasjoner, alle med
        // East=0 North=0 lat=0 lon=0 — datasettet koder manglende koordinat som
        // null. Alle havnet på ÉN lokalitet i Guineabukta, som ikke treffer noen
        // av de 4 349 områdene. `ObservationEntityIndex` ble da korrekt 0, og
        // påstanden feilet på noe som var helt riktig.
        //
        // `LocationAreas` er den rette betingelsen: har ingen lokalitet fått en
        // områderad, KAN ikke områdeindeksen ha rader. Det er en egenskap ved
        // dataene, ikke et avvik.
        //
        // OG DEN KAN IKKE SAMMENLIGNE MOT ANTALL OBSERVASJONER. Den gjorde det fram
        // til 10. november 2026, med begrunnelsen «én rad per område» — og det
        // stemmer bare hvis HVER observasjon ligger i minst ett område. Delvis
        // dekning er like normalt som ingen dekning:
        //
        //     node 405: 1 950 observasjoner, 1 860 områderader   (90 utenfor)
        //     node 460: 7 556 observasjoner, 4 347 områderader (3 209 utenfor)
        //
        // Begge importerte riktig — det var påstanden som var feil. En observasjon
        // i sjøen, i utlandet eller på koordinat 0,0 får ingen områderad, så totalen
        // kan havne både over og under antall observasjoner.
        //
        // MULTIPLISITETEN KAN IKKE SJEKKES FRA TOTALER. Den riktige sjekken er at
        // radene tilsvarer summen over observasjonene av hvor mange områder
        // lokaliteten deres ligger i, og det krever en spørring mot basen framfor en
        // telling. Til den finnes, er «noe ble indeksert» det påstanden kan bære.
        if (skrevet["Observation"] > 0 && skrevet["LocationAreas"] > 0)
        {
            skrevet["ObservationEntityIndex"].Should().BePositive(
                "lokaliteter har fått områderader, så observasjonene deres skal være indeksert");
        }
        else if (skrevet["Observation"] > 0)
        {
            _output.WriteLine(
                $"MERK: {skrevet["Observation"]} observasjoner, men ingen områdetilhørighet. "
                + "Sjekk om koordinatene er 0,0 eller utenfor alle områdene.");
        }
    }

    private static int[] LesNoder(string? verdi) =>
        string.IsNullOrWhiteSpace(verdi)
            ? []
            : verdi.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var tall) ? tall : 0)
                .Where(x => x > 0)
                .ToArray();

    /// <summary>
    /// Gjerdet: basen må ha markørtabellen <c>__Gullsett</c>, og den må <b>ikke</b> ha
    /// <c>__ImportWriteTest</c>. Det andre kravet er like viktig som det første — det er
    /// det som holder de to basene fra hverandre.
    /// </summary>
    private static async Task KrevGullbase(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT COUNT(CASE WHEN name = '__Gullsett' THEN 1 END), "
            + "COUNT(CASE WHEN name = '__ImportWriteTest' THEN 1 END) FROM sys.tables;",
            connection);

        await using var leser = await command.ExecuteReaderAsync();
        await leser.ReadAsync();

        leser.GetInt32(0).Should().Be(1,
            "testen skriver, og skal bare kjøre mot en base som er merket som gullbase");
        leser.GetInt32(1).Should().Be(0,
            "gullbasen skal ikke kunne tømmes av rundturstestene");
    }

    /// <summary>
    /// Tømmer skrivetabellene før en ren kjøring.
    ///
    /// TRUNCATE, IKKE DELETE. Medium har 21 millioner rader i <c>ObservationTaxons</c> og
    /// 5,5 millioner i <c>ObservationEntityIndex</c>, og <c>DELETE</c> sprengte den
    /// 30 sekunder lange standardtimeouten midt i ryddingen — basen ble stående halvtømt.
    /// <c>TRUNCATE</c> er minimalt logget og deallokerer sider i stedet for å slette rad
    /// for rad. Gullbasen har ingen fremmednøkler, så den er tillatt her; kommer det
    /// fremmednøkler senere, feiler den med en tydelig melding framfor å gå i timeout.
    ///
    /// Timeouten er satt høyt likevel: også <c>TRUNCATE</c> tar tid når tabellen er stor.
    /// </summary>
    private static async Task Rydd(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        foreach (var tabell in Skrivetabeller.Reverse())
        {
            await using var command = new SqlCommand($"TRUNCATE TABLE dbo.{tabell};", connection)
            {
                CommandTimeout = 1800
            };

            await command.ExecuteNonQueryAsync();
        }
    }

    private static readonly string[] Skrivetabeller =
    [
        "Location", "Observation", "ObservationDetails", "LocationAreas", "ObservationTags",
        "ObservationTaxons", "ObservationBehaviors", "ObservationProject", "MediaFile",
        "ObservationError", "ObservationLink", "SensitiveObservationData",
        "ObservationTaxonHierarchy", "ObservationEntityIndex"
    ];

    /// <summary>
    /// Sender loggen til testutskriften.
    ///
    /// UTEN DEN FORSVINNER ÅRSAKEN. <c>ImportActiveNodesAsync</c> fanger en feilende node,
    /// logger den og går videre til neste — slik den skal i drift. Men uten en
    /// loggmottaker i testen sto det bare at én node manglet i resultatlista, uten ett ord
    /// om hvorfor. Det kostet en halv gullsettkjøring å finne ut.
    /// </summary>
    private sealed class TestutskriftLogger(ITestOutputHelper output, string kategori) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            output.WriteLine($"[{logLevel}] {kategori}: {formatter(state, exception)}");

            if (exception is not null) output.WriteLine(exception.ToString());
        }
    }

    private sealed class TestutskriftProvider(ITestOutputHelper output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) =>
            new TestutskriftLogger(output, categoryName);

        public void Dispose()
        {
        }
    }

    private ServiceProvider Bygg(string cache, string gullbase, int[] noder)
    {
        var services = new ServiceCollection();

        services.AddLogging(x =>
        {
            x.SetMinimumLevel(LogLevel.Warning);
            x.AddProvider(new TestutskriftProvider(_output));
        });

        services.AddScoped<ImportService>();
        services.AddScoped<ImportJob>();

        // ANNOTASJONENE KOMMER FRA EN FROSSEN FIKSTUR, ikke fra tjenesten.
        // ARTSKART_ANNOTASJONER peker paa katalogen 10-FrysAnnotasjoner.ps1 skrev. Er den
        // ikke satt, kjorer settet uten annotasjoner — og da staar fase 10-avvikene i
        // rapporten, slik de har gjort fram til naa.
        // ARTSKART_GULLSETT_HOPPOVERSLETTEDE=1 hopper over slettemerkede cacheposter.
        //
        // Tilsvarer Artskart 2s `reprocessnohash`. Trygt BARE fordi riggen importerer
        // hver node én gang inn i en base som ikke har rader for den — en slettemerket
        // post kan hverken skape eller slette noe der. Målt over 91 produksjonsnoder:
        // 92,7 % av alt som leses fra Azure er slettemerket.
        var importOptions = new ImportOptions
        {
            Nodes = noder,
            BatchSize = 2500,
            AnnotationFixtureDirectory =
                Environment.GetEnvironmentVariable("ARTSKART_ANNOTASJONER"),
            SkipDeletedRecords =
                Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_HOPPOVERSLETTEDE") == "1",

            // ARTSKART_GULLSETT_STOPPFIL lar driveren stoppe en lang node pent mellom to
            // runder. Noden blir da staaende halvferdig med et vannmerke, og neste
            // kjoring fortsetter der den slapp — se ImportProgress.
            StopFilePath =
                Environment.GetEnvironmentVariable("ARTSKART_GULLSETT_STOPPFIL")
        };

        services.AddSingleton(importOptions);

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

        services.AddCacheReader(cache);
        services.AddImportServices(importOptions);

        services.AddSingleton(new ObservationWriterOptions { ConnectionString = gullbase });

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Teller radene i skrivetabellene.
    ///
    /// <c>Observation</c> OG <c>Location</c> TELLES PER NODE, pluss node 0 for de maskerte
    /// lokalitetene. Begge har <c>NodeId</c>, og
    /// uten filteret sammenligner testen hele basens antall mot bare denne kjøringens
    /// sum. Kjører man én node inn i en base som alt har de andre, feiler påstanden med
    /// nøyaktig de andre nodenes rader — en feil i målingen, ikke i importen.
    ///
    /// De øvrige tabellene har ingen <c>NodeId</c> og telles i sin helhet. Påstandene om
    /// dem er forhold som holder uansett hvilke noder basen inneholder: én
    /// <c>ObservationTaxonHierarchy</c>-rad per observasjon, og flere
    /// <c>ObservationEntityIndex</c>-rader enn observasjoner.
    /// </summary>
    private static async Task<Dictionary<string, int>> LesAntall(string connectionString, int[] noder)
    {
        string[] perNode = ["Observation", "Location"];

        string[] tabeller =
        [
            "Observation", "ObservationDetails", "Location", "LocationAreas", "ObservationTags",
            "ObservationTaxons", "ObservationBehaviors", "ObservationProject", "MediaFile",
            "ObservationError", "ObservationLink", "SensitiveObservationData",
            "ObservationTaxonHierarchy", "ObservationEntityIndex"
        ];

        // NODE 0 MÅ MED FOR Location. En maskert observasjon får en egen lokalitetsrad
        // med NodeId = 0 — det er Artskart 2s verdi for sensitive lokaliteter, og node 0
        // i Location-tabellen er nettopp disse radene. Uten den her teller påstanden
        // under alle lokalitetene UNNTATT de maskerte, og avviker med nøyaktig antallet
        // maskeringsruter settet traff. Målt på lite: 506.
        var nodeliste = string.Join(", ", noder.Append(0).Distinct());
        var resultat = new Dictionary<string, int>();

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        foreach (var tabell in tabeller)
        {
            var filter = perNode.Contains(tabell) ? $" WHERE NodeId IN ({nodeliste})" : string.Empty;

            await using var command = new SqlCommand(
                $"SELECT COUNT(*) FROM dbo.{tabell}{filter};", connection) { CommandTimeout = 600 };

            resultat[tabell] = (int)(await command.ExecuteScalarAsync())!;
        }

        return resultat;
    }
}
