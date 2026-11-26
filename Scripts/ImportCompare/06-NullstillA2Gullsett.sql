/*
    06-NullstillA2Gullsett.sql — tømmer observasjonssiden av Artskart 2s gullsettindeks

    KJØRES MOT ARTSKART 2s GULLBASE, før gullsettet bygges på nytt:

        sqlcmd -S localhost -E -d Artskart2Index_GullsettMedium -b
          -i Scripts/ImportCompare/06-NullstillA2Gullsett.sql

    HVORFOR DEN TRENGS. Importen i Artskart 2 oppdaterer på `ProxyId` —
    `StoreObservations` slår opp eksisterende rader og deler i oppdater/sett inn. En
    omkjøring uten nullstilling ville derfor latt gamle rader stå for poster koden nå
    AVVISER. Målt på gullsett medium: 43 poster er akseptert bare fordi taksonbufferen
    arvet et slektstreff, og de må forsvinne når bufferen er rettet. Uten nullstilling
    blir de liggende som spøkelser.

    TAKSONOMIEN OG OMRÅDENE RØRES IKKE. Det er med vilje og det er viktig: Artskart 3s
    gullbase har en speilet taksonomi som er bit-identisk med denne — 152 818 taksoner
    og 229 146 navn, null id-forskjell — og det var mye arbeid å få til. Tømmes den her,
    må speilingen kjøres om mot RavenDB før målingen betyr noe.

    `Organization` beholdes også. `OrganizationMaintainer` bygger den med
    `GetExistingOrCreateNewOrganization` og er trygg å kjøre om, men id-ene blir stabile
    når radene står — og `OrganizationRelation` bygges opp igjen fra observasjonene.

    `ImportState` beholdes: radene definerer nodene, og det er HER vannmerket importen
    bruker ligger — ikke i cachens `HarvestStates`.

    EN TIDLIGERE VERSJON AV DENNE KOMMENTAREN VAR FEIL, og den feilen kostet arbeid.
    Den sa at `reprocessnohash` setter `UpdateMode = ReIndex` og dermed åpner
    leservinduet uansett. Men `reprocessnohash` har ingen `case` i
    `InputArgumentParser` — den treffer `default`, matcher ikke tallregexet for
    nodelister, og ignoreres stille. `ProcessMode` blir da `Normal` (enum-verdi 0),
    og `UpdateMode` settes aldri.

    Det var grunnen til at `02-NullstillVannmerker.sql` ble skrevet: for å omgå et
    vannmerke som i virkeligheten lå et helt annet sted. Riggen setter nå
    `UpdateMode = 1` direkte i denne tabellen, per node, og rører ikke cachen.
    Verifisert på node 194, 4. november 2026: to fulle A2-importer, og CHECKSUM_AGG
    over cachens `HarvestStates` sto uendret gjennom begge.

    OBSERVATION OG LOCATION SLETTES MED DELETE, IKKE TRUNCATE. Begge er referert av
    fremmednøkler, og SQL Server avviser TRUNCATE på en tabell som er referert — selv
    når den refererende tabellen er tom. Barna tømmes først, så DELETE har ingenting å
    kontrollere.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

-- MÅ STÅ. sqlcmd slår QUOTED_IDENTIFIER av som standard, og både Observation og
-- Location har romlige indekser på geometrikolonnen. DELETE mot en tabell med romlig
-- indeks krever ON, ellers avvises den med Msg 1934.
SET QUOTED_IDENTIFIER ON;

----------------------------------------------------------------------------------------
-- Vern: dette skriptet tømmer ALT av observasjoner. Det skal aldri kunne treffe
-- produksjonsbasen Artskart2Index ved en feil.
----------------------------------------------------------------------------------------

IF DB_NAME() NOT LIKE 'Artskart2Index_Gullsett%'
BEGIN
    RAISERROR('Dette er ikke en gullsettbase (navnet matcher ikke Artskart2Index_Gullsett%%). Avbryter.', 16, 1);
    RETURN;
END;

PRINT 'Nullstiller observasjonssiden i ' + DB_NAME();

SELECT Observasjoner = COUNT_BIG(*) FROM dbo.Observation;

----------------------------------------------------------------------------------------
-- 1. Barna. Ingen av disse er referert av noe, så TRUNCATE går.
----------------------------------------------------------------------------------------

TRUNCATE TABLE dbo.ObservationTaxons;
TRUNCATE TABLE dbo.OrganizationRelation;
TRUNCATE TABLE dbo.ObservationDetails;
TRUNCATE TABLE dbo.ObservationBehaviors;
TRUNCATE TABLE dbo.ObservationTags;
TRUNCATE TABLE dbo.ObservationError;
TRUNCATE TABLE dbo.ObservationLink;
TRUNCATE TABLE dbo.MediaFile;
TRUNCATE TABLE dbo.SensitiveObservationData;
TRUNCATE TABLE dbo.LocationAreas;

PRINT 'Barnetabellene er tomme.';

----------------------------------------------------------------------------------------
-- 2. Avvisningsloggen. ProcessRecordResult peker på RejectedRecord, så den først.
--
-- LOGGEN MÅ VÆRE REN. Paritetsriggen attribuerer ensidige poster ved å lese
-- `RejectedRecord.ErrorContext` — navnet Artskart 2 slo opp på. Står gamle rader igjen,
-- attribuerer riggen mot avvisninger som ikke finnes lenger.
----------------------------------------------------------------------------------------

TRUNCATE TABLE dbo.ProcessRecordResult;
DELETE FROM dbo.RejectedRecord;

PRINT 'Avvisningsloggen er tom.';

----------------------------------------------------------------------------------------
-- 3. Kjøringsloggen. Seks rader, én per node — bygges opp igjen av importen.
----------------------------------------------------------------------------------------

DELETE FROM dbo.ProcessSourceDataResult;

----------------------------------------------------------------------------------------
-- 4. Observasjonene og lokalitetene.
----------------------------------------------------------------------------------------

-- BATCHET, OG DET ER IKKE PYNT.
--
-- `DELETE FROM dbo.Observation` er 4,1 millioner rader i ÉN transaksjon, og den
-- må være fullt logget til den committer. SIMPLE recovery hjelper ikke: den
-- avkorter loggen ETTER commit, ikke underveis.
--
-- MÅLT 5. november 2026 på Artskart2Index_GullsettFull: loggen vokste til
-- 48,7 GB under denne tømmingen, etter at den nettopp var krympet til 0,5 GB.
--
-- Med batcher committer hver runde for seg, og checkpointet avkorter loggen
-- mellom dem. Den holder seg da på noen hundre megabyte.
--
-- TRUNCATE hadde vært billigere, men Observation og Location er referert av
-- fremmednøkler, og SQL Server avviser TRUNCATE på en referert tabell selv når
-- den refererende er tom. Å droppe nøklene for å slippe unna ville etterlatt
-- basen uten dem hvis skriptet feilet midtveis.

-- @@ROWCOUNT FANGES I EN VARIABEL FØRST. Den nullstilles av neste setning, så et
-- `IF @@ROWCOUNT = 0 BREAK;` etterfulgt av en opptelling ville lest IF-ens egen
-- verdi og ikke DELETE-ens.
DECLARE @iBatch INT, @slettetObs BIGINT = 0, @slettetLok BIGINT = 0;

WHILE 1 = 1
BEGIN
    DELETE TOP (100000) FROM dbo.Observation;
    SET @iBatch = @@ROWCOUNT;
    IF @iBatch = 0 BREAK;
    SET @slettetObs += @iBatch;
    CHECKPOINT;
END;

WHILE 1 = 1
BEGIN
    DELETE TOP (100000) FROM dbo.Location;
    SET @iBatch = @@ROWCOUNT;
    IF @iBatch = 0 BREAK;
    SET @slettetLok += @iBatch;
    CHECKPOINT;
END;

PRINT 'Slettet ' + CAST(@slettetObs AS varchar(20)) + ' observasjoner og '
    + CAST(@slettetLok AS varchar(20)) + ' lokaliteter.';

----------------------------------------------------------------------------------------
-- 5. Kontroll. Observasjonssiden skal være tom, referansedataene urørt.
----------------------------------------------------------------------------------------

SELECT Observation = (SELECT COUNT_BIG(*) FROM dbo.Observation),
       Location     = (SELECT COUNT_BIG(*) FROM dbo.Location),
       RejectedRecord = (SELECT COUNT_BIG(*) FROM dbo.RejectedRecord),
       ObservationTaxons = (SELECT COUNT_BIG(*) FROM dbo.ObservationTaxons);

SELECT Taxon = (SELECT COUNT_BIG(*) FROM dbo.Taxon),
       TaxonName = (SELECT COUNT_BIG(*) FROM dbo.TaxonName),
       Area = (SELECT COUNT_BIG(*) FROM dbo.Area),
       Organization = (SELECT COUNT_BIG(*) FROM dbo.Organization),
       ImportState = (SELECT COUNT_BIG(*) FROM dbo.ImportState);

/* Loggstørrelsen til slutt. Med batchede slettinger skal den stå omtrent der den
   sto før; vokser den likevel, er det en ubatchet setning igjen et sted — og det
   er bedre å se det her enn i en full disk klokka tre om natten. */
DECLARE @loggMB decimal(12,1) = (SELECT SUM(size) * 8.0 / 1024 FROM sys.database_files WHERE type_desc = 'LOG');
PRINT N'Transaksjonsloggen i ' + DB_NAME() + N': ' + CAST(CAST(@loggMB / 1024 AS decimal(8,2)) AS nvarchar(12)) + N' GB';
