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

    `ImportState` beholdes: de seks radene definerer nodene. `reprocessnohash` setter
    `UpdateMode = ReIndex` og starter fra nodens første post i cachen uansett, så
    vannmerket trenger ikke nullstilles.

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

DELETE FROM dbo.Observation;
DELETE FROM dbo.Location;

PRINT 'Observasjoner og lokaliteter er slettet.';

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
