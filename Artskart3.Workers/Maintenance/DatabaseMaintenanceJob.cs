using System.Diagnostics;
using Artskart3.Infrastructure.Maintenance;
using Microsoft.Data.SqlClient;

namespace Artskart3.Workers.Maintenance;

/// <summary>
/// Vedlikeholdet som hører etter en import.
///
/// KALLES FRA <see cref="Artskart3.Workers.Import.ImportJob"/>, ikke fra en egen cron.
/// En cron ville vært et veddemål på hvor lenge importen tar. Jobben kan fortsatt
/// startes for hånd fra Hangfire-dashbordet.
///
/// Ansvarsområder:
/// - Taksonomi-sync: Oppdaterer taksontabellene fra Artsdatabankens taksonomi-API
///   (erstatter TaxonomyWash som i dag kjører i artskart2)
/// - Områdeoppdateringer: Oppdaterer kommune-/fylkesgrenser og verneområder
/// - Vedlikeholdsoppgaver: Datarydding og andre planlagte vedlikeholdsjobber
/// - Columnstore-vedlikehold: REORGANIZE av IX_OEI_Columnstore etter ImportJob
/// - Klyngeindeksene: REBUILD når fragmenteringen passerer ~30 %
/// - Tellebufferne: bygg dem på nytt når oppslaget avviser dem (se nedenfor)
///
/// COLUMNSTORE-VEDLIKEHOLDET ER IMPLEMENTERT. Taksonomi-sync og områdeoppdateringer er
/// det ikke — de hører til harvest.
///
/// TELLEBUFFERNE MÅ BYGGES PÅ NYTT HERFRA — DE GJØR DET IKKE SELV
/// En buffer oppslaget avviser er ufarlig men permanent: hvert kall faller tilbake
/// til aggregering, svarer riktig, og er tregt helt til noen kjører
/// Scripts/BuildAreaCountCache.sql og deretter BuildLocationCountCache.sql og
/// BuildFacetCountCache.sql for hånd. De to første er målt til 24 minutter
/// (827 s + 632 s) på prodlik datamengde, den siste til 450 s. Ingenting rydder
/// opp av seg selv: førstegangsbygget ligger i migrasjonen RebuildCountCaches, og en
/// anvendt migrasjon kjøres aldri igjen.
///
/// To ting utløser en avvisning, og begge er normale hendelser:
///
///   SchemaVersion   dimensjonsregisteret er endret, så bøtte- og pargruppe-id-ene
///                   i bufferen betyr ikke lenger det koden tror
///   SourceRows      radantallet i ObservationEntityIndex har flyttet seg siden
///                   bufferen ble bygget — altså en import eller et manuelt skript
///
/// Jobben bør oppdage begge (tilstandsraden mot AreaCountCacheDimensions.SchemaVersion
/// og mot CountCacheSourceRows.Sql) og bygge på nytt. Da blir utfallet «tregt i
/// ~24 minutter», ikke «tregt til noen oppdager det».
///
/// NATTLIG KJØRING: BYGG PÅ NYTT NÅR DATA HAR KOMMET TIL, ELLER NÅR TILSTANDEN IKKE
/// ER READY
/// Jobben skal kjøre hver natt og bygge begge bufferne på nytt dersom ett av to er
/// sant:
///
///   Status er ikke 'Ready'  bufferen er tom, halvbygget eller avvist. Dette er blant
///                           annet tilstanden etter en deploy som tar med
///                           AddFilterMaskToCountCaches: den tømmer tabellene og
///                           setter Status = 'Building'.
///   SourceRows avviker      det har kommet til — eller forsvunnet — rader i
///                           ObservationEntityIndex siden bufferen ble bygget. Dette
///                           er signalet «det er importert data».
///
/// Er ingen av dem sanne, har ingenting endret seg og bufferen er gyldig: hopp over.
/// 24 minutter IO hver natt uten grunn er ikke gratis, og ombyggingen konkurrerer med
/// spørringene mens den går.
///
/// Rekkefølgen er et krav også her: områdebufferen FØRST, fordi lokasjonsbufferen
/// slår opp flerverdi-bøttene sine i AreaCountCacheBucketMember.
///
/// NÅR DENNE JOBBEN ER PÅ PLASS, SKAL MIGRASJONEN OG VAKTEN FJERNES
/// Førstegangsbygget ligger i dag i 20261116152626_RebuildCountCaches, og etter den
/// kan det bare komme indeksendringer: den leser byggeskriptene slik de ser ut nå, og
/// havner den foran en migrasjon som legger til en kolonne skriptene bruker, stopper
/// hver nye database på «Invalid column name». Vakten
/// CountCacheBuildMigrationTests.Etter_byggemigrasjonen_kommer_bare_indeksendringer
/// finnes for å fange nettopp det.
///
/// Overtar denne jobben førstegangsbygget, skal BEGGE bort — migrasjonen og den
/// testen, i samme endring. Et nyoppsatt miljø starter da med tomme buffere til
/// første nattlige kjøring: riktige svar, tregere, og ingen migrasjon som kan stoppe
/// på en kolonne skriptene ennå ikke har.
///
/// Den andre testen i samme fil, Den_gamle_byggemigrasjonen_bygger_ingenting, skal
/// BLI STÅENDE. Den vokter at 20261007134334_BuildCountCaches forblir tom, og den
/// migrasjonen ligger i historikken for alltid.
///
/// TRE KRAV, OG DET FØRSTE AVGJØR OM DETTE ER MULIG I DET HELE TATT
///
///   1. RETTIGHETER. Skriptene TRUNCATE-r og kjører UPDATE STATISTICS, altså ALTER
///      på tabellene. Resten av løsningen er bygget for en least-privilege-pålogging
///      — CountCacheSourceRows velger sys.partitions nettopp fordi db_datareader
///      ikke har VIEW DATABASE STATE. Denne jobben trenger derfor en egen,
///      hevet tilkobling. Er den ikke på plass, feiler jobben på første kjøring i
///      hvert deployede miljø.
///   2. ÉN KJØRER. Skriptene tømmer og bygger; to samtidige kjøringer tømmer for
///      hverandre. Jobben må holde en lås (sp_getapplock eller tilsvarende).
///   3. IKKE PÅ LESESTIEN. Dette hører i en bakgrunnsjobb, ikke i
///      AreaCountCacheService: 32 samtidige søk ville startet 32 gjenoppbygginger,
///      og 16 minutter får ikke plass i en forespørsel.
///
/// MERK at en gjenoppbygging ikke er gratis mens den går: bufferen er borte OG
/// bygget konkurrerer om samme IO som spørringene. Skal det skje under trafikk,
/// trengs blue/green — se kommentaren i BuildAreaCountCache.sql.
///
/// Inntil jobben finnes: legges en dimensjon til, feiler
/// CountCacheScriptSchemaVersionTests, og den som gjør det vet da at bufferne må
/// bygges manuelt etter deploy.
///
/// Columnstore-vedlikehold (kjøres etter ImportJob, ikke før):
///
///     ALTER INDEX IX_OEI_Columnstore ON dbo.ObservationEntityIndex
///         REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
///
/// REORGANIZE er online og inkrementell — den slår sammen små rowgroups og fjerner
/// slettede rader fysisk. COMPRESS_ALL_ROW_GROUPS tvinger også gjenværende
/// delta-rowgroups til å komprimeres, noe som er nødvendig når en daglig batch
/// var mindre enn 102 400 rader.
///
/// Bruk REORGANIZE, ikke REBUILD. En full rebuild av 192M rader tar 10-30 minutter
/// og hører ikke hjemme i en daglig jobb. Rebuild er kun nødvendig når andelen
/// slettede rader passerer ~20 %, som kan overvåkes med:
///
///     SELECT SUM(total_rows), SUM(deleted_rows)
///     FROM sys.dm_db_column_store_row_group_physical_stats
///     WHERE object_id = OBJECT_ID('dbo.ObservationEntityIndex');
///
/// KLYNGEINDEKSENE ER EN EGEN SAK — OG DE RÅTNER FORTERE
/// Avsnittet over gjelder columnstore. Rowstore-klyngeindeksene under de samme
/// tabellene trenger sitt eget vedlikehold, og de ble oversett lenge:
///
///     Indeks                        Fragmentering   Størrelse
///     PK_dbo.Observation                   99,2 %      16,0 GB
///     PK_ObservationEntityIndex            98,8 %      11,6 GB
///     Location SpatialIndex-Geometry       97,0 %       343 MB
///
/// Målt 29.09.2026 mot Artskart3IndexProdLikeTestMigrations. Etter REBUILD:
/// 0 % og henholdsvis 8,0 GB og 3,7 GB — databasen krympet 15,9 GB, og
/// tabellene hadde altså lest rundt tre ganger så mange sider som nødvendig.
/// Standard-nivået i ytelsessuiten gikk 538 → 504 s av dette alene, og en
/// Locations-«regresjon» på 23 % viste seg å være fragmentering og ikke kode.
///
/// HER ER REBUILD RIKTIG, I MOTSETNING TIL OVER
/// REORGANIZE er nesten virkningsløs på en b-tre-indeks over 90 %, og REBUILD
/// er rask nok: 418 s for 11,6 GB og 347 s for 16,0 GB med MAXDOP 4.
///
///     ALTER INDEX [PK_dbo.Observation] ON dbo.Observation REBUILD WITH (MAXDOP = 4);
///
/// HVA SOM FRAGMENTERER DEM
/// Store UPDATE-er som utvider rader, altså nøyaktig det backfill-migrasjonene
/// gjør. En persistert beregnet kolonne er verst: den skriver om hver eneste
/// rad. AddLocationGeometryTypeId etterlot Location 95,4 % fragmentert.
///
/// Derfor hører en REBUILD til etter hver backfill-migrasjon, ikke bare i den
/// daglige jobben — og AddLocationGeometryTypeId gjør nå nettopp det selv, som
/// siste setning i Up(). Den ENGANGS-fragmenteringen en migrasjon lager er
/// migrasjonens eget ansvar: den vet når den har skrevet om en tabell, og en
/// kommentar som peker hit ville pekt på en jobb som ikke finnes.
///
/// Det som gjenstår for denne jobben er den LØPENDE fragmenteringen. Når ImportJob
/// skriver daglig, bygger den seg opp igjen uten at noen migrasjon kjører, og da
/// må den overvåkes:
///
///     SELECT OBJECT_NAME(s.object_id), i.name,
///            s.avg_fragmentation_in_percent, s.page_count
///     FROM sys.dm_db_index_physical_stats(DB_ID(), NULL, NULL, NULL, 'LIMITED') s
///     JOIN sys.indexes i ON i.object_id = s.object_id AND i.index_id = s.index_id
///     WHERE s.page_count > 10000 AND s.avg_fragmentation_in_percent > 30;
///
/// 'LIMITED' er nok og leser bare øverste nivå — 'DETAILED' skanner hele
/// indeksen og er ikke noe man kjører mot 16 GB i en jobb.
/// </summary>
public class DatabaseMaintenanceJob
{
    /// <summary>
    /// Columnstore-indeksen på <c>ObservationEntityIndex</c>. Navnet er gitt i
    /// migrasjon 20260820140154 — EF Core modellerer ikke columnstore, så den finnes
    /// bare i SQL.
    /// </summary>
    private const string ColumnstoreIndex = "IX_OEI_Columnstore";

    private readonly MaintenanceOptions _innstillinger;
    private readonly ILogger<DatabaseMaintenanceJob> _logger;

    public DatabaseMaintenanceJob(MaintenanceOptions innstillinger, ILogger<DatabaseMaintenanceJob> logger)
    {
        _innstillinger = innstillinger;
        _logger = logger;
    }

    /// <summary>
    /// Kjører columnstore-vedlikeholdet. Taksonomi-sync og områdeoppdateringer er
    /// fortsatt ikke implementert — de hører til harvest, ikke til importen.
    /// </summary>
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_innstillinger.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        // Indeksen finnes ikke i en testbase som bare har tabellene. Da er det
        // ingenting å vedlikeholde, og det er ikke en feil.
        await using var finnes = new SqlCommand(
            $"SELECT COUNT(*) FROM sys.indexes WHERE name = '{ColumnstoreIndex}';", connection);

        if ((int)(await finnes.ExecuteScalarAsync(cancellationToken))! == 0)
        {
            _logger.LogInformation(
                "{Indeks} finnes ikke i denne basen - ingenting å reorganisere", ColumnstoreIndex);

            return;
        }

        var før = await LesRadgrupper(connection, cancellationToken);

        var klokke = Stopwatch.StartNew();

        await using var reorganiser = new SqlCommand(
            $"""
             ALTER INDEX {ColumnstoreIndex} ON dbo.ObservationEntityIndex
                 REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
             """,
            connection)
        {
            CommandTimeout = _innstillinger.CommandTimeoutSeconds
        };

        await reorganiser.ExecuteNonQueryAsync(cancellationToken);

        klokke.Stop();

        var etter = await LesRadgrupper(connection, cancellationToken);

        _logger.LogInformation(
            "{Indeks} reorganisert på {Sekunder} s. Rader {RaderFør} → {RaderEtter}, "
            + "slettede {SlettetFør} → {SlettetEtter}, radgrupper {GrupperFør} → {GrupperEtter}",
            ColumnstoreIndex,
            Math.Round(klokke.Elapsed.TotalSeconds, 1),
            før.Rows,
            etter.Rows,
            før.Deleted,
            etter.Deleted,
            før.Groups,
            etter.Groups);

        // Andelen slettede rader er signalet planen peker på: over ~20 % hjelper ikke
        // REORGANIZE lenger, og da trengs en full REBUILD — som ikke hører i en daglig
        // jobb, og derfor bare logges her.
        if (etter.Rows > 0 && etter.Deleted * 100.0 / etter.Rows > 20)
        {
            _logger.LogWarning(
                "{Indeks} har {Andel} % slettede rader etter reorganisering. Over 20 % betyr at "
                + "en full REBUILD trengs — den tar 10-30 minutter og må planlegges.",
                ColumnstoreIndex,
                Math.Round(etter.Deleted * 100.0 / etter.Rows, 1));
        }
    }

    /// <summary>
    /// Tilstanden til radgruppene. Tallene er det eneste som viser om
    /// reorganiseringen gjorde noe.
    /// </summary>
    private static async Task<(long Rows, long Deleted, int Groups)> LesRadgrupper(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            SELECT ISNULL(SUM(CAST(total_rows AS BIGINT)), 0),
                   ISNULL(SUM(CAST(deleted_rows AS BIGINT)), 0),
                   COUNT(*)
            FROM sys.dm_db_column_store_row_group_physical_stats
            WHERE object_id = OBJECT_ID('dbo.ObservationEntityIndex');
            """,
            connection);

        await using var leser = await command.ExecuteReaderAsync(cancellationToken);

        if (!await leser.ReadAsync(cancellationToken)) return (0, 0, 0);

        return (leser.GetInt64(0), leser.GetInt64(1), leser.GetInt32(2));
    }
}
