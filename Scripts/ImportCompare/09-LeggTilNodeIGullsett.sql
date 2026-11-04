/*
    09-LeggTilNodeIGullsett.sql — registrerer en node i gullbasens DataSource.

    HVORFOR DET TRENGS. ImportService slar opp noden i DataSource og kaster
    «Node N finnes ikke i DataSource» hvis raden mangler. Gullbasene har bare
    de nodene settet har bestatt av til na, sa en ny node ma registreres for
    importen kan kjore den.

        sqlcmd -S localhost -E -d Artskart3Index_GullsettMedium -b
          -v Node=23 -v CacheBase="Artskart2Cache-2026-9-22-14-36"
          -i Scripts\ImportCompare\09-LeggTilNodeIGullsett.sql

    NAVN OG IsSensitive HENTES FRA CACHEN, ikke skrives inn for hand.
    HarvestStates er Artskart 2s eget register for begge, og IsSensitive er den
    verdien Artskart 2 selv leser nar den avgjor om hele datasettet skal
    maskeres. Skrives den feil, maskerer de to losningene ulikt.

    DE OVRIGE FELTENE ER RIGGENS STANDARDVERDIER, like for alle nodene i
    gullbasen: RemoteDataSourceType 1, RemoteDataSourceV 1, RecordsBatchSize
    5000, UpdateFrequencyInDays 1, GbifDataSetId og GbifPublisherId tom GUID,
    GbifDoi NULL, NonValidOccuranceIds 0, ImportPropertyOverrides NULL.
    Tabellen er riggstillas, ikke en tro kopi av Artskart 2s register — se
    plan 4.9.2.

    BARE FIRE FELT PAVIRKER IMPORTRESULTATET. EfDataSourceRegistry leser Name,
    IsSensitive, GbifDataSetId, GbifDoi, ImportPropertyOverrides og
    NonValidOccuranceIds -- men GbifDataSetId og GbifDoi brukes ikke av noe
    steg. De tomme GUID-ene er derfor uskadelige; datasett-id-en pa posten
    kommer fra kildens egen datasetID, ikke herfra. Malt: alle 1 480 464
    node-23-poster i Artskart 2s produksjonsindeks har DatasetId NULL.

    >>> ETT FELT MA SJEKKES I RAVEN: ImportPropertyOverrides. <<<

    Har noden overstyringer i Artskart 2 (RavenDB, dokumentet
    SourceDataBases/<node>), tolker Artskart 2 feltene annerledes enn Artskart 3
    gjor uten dem, og riggen maler en forskjell porten ikke har. En feil her
    koster en full A2-kjoring. Sjekk slik, mot den frosne kopien:

      RavenLocal\bin\Debug\net48\RavenLocal.exe --data C:\RavenData-frossen
        --no-http --doc SourceDataBases/23

    (`--list` og `--show` virker ikke mot den frosne kopien: de krever indeksen
    Raven/DocumentsByEntityName, som ikke er bygget der. `--doc` slar opp
    direkte og trenger ingen indeks.)

    Kontrollert 3. november 2026 for alle sju nodene i medium-settet -- 23, 39,
    43, 59, 101, 135 og 194: ImportPropertyOverrides og NonValidOccuranceIds er
    null/false overalt, og ingen er IsSensitive. Node 135s dokument mangler
    IsSensitive-feltet helt, fra for feltet fantes, og deserialiseres til false.

    Idempotent. Gjor ingenting om noden alt star der.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() NOT LIKE '%Gullsett%'
BEGIN
    RAISERROR(N'Dette skriptet er for gullsettbasene. Avbryter.', 16, 1);
    SET NOEXEC ON;
END

DECLARE @node int = $(Node);
DECLARE @navn nvarchar(500);
DECLARE @sensitiv bit;

SELECT @navn = NodeName, @sensitiv = IsSensitive
FROM [$(CacheBase)].dbo.HarvestStates
WHERE Id = @node;

IF @navn IS NULL
BEGIN
    RAISERROR(N'Node %d finnes ikke i HarvestStates i $(CacheBase). Avbryter.', 16, 1, @node);
    SET NOEXEC ON;
END

IF EXISTS (SELECT 1 FROM dbo.DataSource WHERE Id = @node)
BEGIN
    PRINT N'Node ' + CAST(@node AS nvarchar(10)) + N' star allerede i '
        + DB_NAME() + N'. Ingen endring.';
END
ELSE
BEGIN
    -- Id settes eksplisitt: kolonnen er nodens id fra Artskart 2, ikke en
    -- identitet basen deler ut.
    INSERT dbo.DataSource
        (Id, Name, RemoteDataSourceType, RemoteDataSourceV, RecordsBatchSize,
         UpdateFrequencyInDays, GbifDataSetId, GbifPublisherId, GbifDoi,
         NonValidOccuranceIds, ImportPropertyOverrides,
         IsSensitive, IsDeleted, IsEditedNameOrNotes)
    VALUES
        (@node, @navn, 1, 1, 5000,
         1, '00000000-0000-0000-0000-000000000000',
         '00000000-0000-0000-0000-000000000000', NULL,
         0, NULL,
         @sensitiv, 0, 0);

    PRINT N'Node ' + CAST(@node AS nvarchar(10)) + N' lagt til i ' + DB_NAME()
        + N': ' + @navn + N' (IsSensitive=' + CAST(@sensitiv AS nvarchar(1)) + N')';
END

SET NOEXEC OFF;
