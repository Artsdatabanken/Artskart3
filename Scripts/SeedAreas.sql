-- ============================================================================
-- SeedAreas — kopierer områderegisteret (AreaType + Area) fra en kildebase.
--
-- HVORFOR DET IKKE ER EN MIGRASJON. Area er 4 224 rader med 82 MB geometri.
-- Som InsertData i en C#-migrasjon ville filen vært uhåndterlig, og som
-- innebygd .sql-ressurs ville de 82 MB ligget i assemblyen. Derfor et skript
-- som KOPIERER i stedet for å bære dataene.
--
-- HVORFOR DET TRENGS I DET HELE TATT. Artskart 3 har ingen importsti for
-- grunnregisteret. ProtectedAreaRefreshJob henter verneområder fra
-- Miljødirektoratet, men kommuner, fylker, havområder og Svalbard har ingen
-- kilde i A3 — de er speilet fra Artskart 2. Uten dem blir LocationAreas tomt,
-- og da virker verken områdefilteret, fasettallene eller Area.ObservationCount.
--
-- MIDLERTIDIG. Dette er stillas for nulldagen, ikke en varig løsning. Den
-- varige er en henting fra den autoritative kilden, på linje med
-- ProtectedAreaRefreshJob.
--
-- KJØRING
--
--     sqlcmd -S <server> -E -b -I -d <målbase>
--       -v Kilde="Artskart3IndexProdLikeTestMigrations"
--       -i Scripts\SeedAreas.sql
--
-- -b ER IKKE VALGFRI. Uten den returnerer sqlcmd 0 selv når skriptet hever en
-- feil, og en pipeline ville sett en halvkopiert base som en suksess.
--
-- BEGGE BASENE MÅ LIGGE PÅ SAMME INSTANS. Skriptet gjør en spørring på tvers av
-- databaser; det finnes ingen linket server her. Skal registeret til et miljø
-- der kilden ikke er tilgjengelig, må dataene flyttes på annet vis — bacpac
-- eller bcp ut og inn av Area og AreaType. Skriptet sier det ikke selv, så det
-- står her.
--
-- IDEMPOTENT. Begge innsettingene er vaktet på Id, så en ny kjøring tar bare
-- det som mangler. Rader som alt finnes røres IKKE — heller ikke om kilden har
-- endret dem. Skal registeret oppdateres, ikke bare fylles, er det en annen
-- operasjon enn denne, og den må ta ObservationEntityIndex med seg (se
-- Scripts/BackfillOceanAndSvalbardAreas.sql for hva det koster).
-- ============================================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF '$(Kilde)' = ''
BEGIN
    RAISERROR('Kilde mangler. Kjor med -v Kilde="<databasenavn>".', 16, 1);
    SET NOEXEC ON;
END

-- GJERDET: kilden må finnes, og den må ha områder. En tom kildebase ville
-- ellers gitt en «suksess» som ikke kopierte noe.
DECLARE @kilde sysname = '$(Kilde)';
DECLARE @antall int;

IF DB_ID(@kilde) IS NULL
BEGIN
    RAISERROR('Kildebasen %s finnes ikke paa denne instansen.', 16, 1, @kilde);
    SET NOEXEC ON;
END

DECLARE @sql nvarchar(max) =
    N'SELECT @ut = COUNT(*) FROM ' + QUOTENAME(@kilde) + N'.dbo.Area;';

EXEC sp_executesql @sql, N'@ut int OUTPUT', @ut = @antall OUTPUT;

IF ISNULL(@antall, 0) = 0
BEGIN
    RAISERROR('Kildebasen %s har ingen rader i Area.', 16, 1, @kilde);
    SET NOEXEC ON;
END

PRINT 'Kilde: ' + @kilde + ' (' + CAST(@antall AS varchar) + ' omrader)';

-- --- AreaType først: Area.AreaTypeId har fremmednøkkel hit ------------------
SET @sql = N'
    INSERT INTO dbo.AreaType (Id, Name, IsRequired, CategoryName, CreatedAt, UpdatedAt, IsDeleted)
    SELECT k.Id, k.Name, k.IsRequired, k.CategoryName,
           SYSUTCDATETIME(), SYSUTCDATETIME(), 0
    FROM ' + QUOTENAME(@kilde) + N'.dbo.AreaType k
    WHERE NOT EXISTS (SELECT 1 FROM dbo.AreaType m WHERE m.Id = k.Id);';

EXEC sp_executesql @sql;

PRINT 'AreaType: ' + CAST(@@ROWCOUNT AS varchar) + ' rader satt inn';

-- --- Area ------------------------------------------------------------------
--
-- IDENTITY_INSERT MÅ PÅ. Area.Id er identity, og id-ene er ikke et
-- implementasjonsdetalj: ObservationEntityIndex, LocationAreas og
-- HistoricalAreaLocation peker på dem, og frontendens områdefilter sender dem.
-- Lar vi basen tildele nye, peker alt avledet feil.
--
-- ObservationCount KOPIERES IKKE. Den er et resultat av importen i MÅLbasen,
-- ikke en egenskap ved området, og kildens tall ville vært en løgn fra første
-- natt. Den står NULL til tellingen kjører.
SET @sql = N'
    SET IDENTITY_INSERT dbo.Area ON;

    INSERT INTO dbo.Area
        (Id, DocumentId, Fid, Name, AreaTypeId, ParentFid, SyncDateTime,
         WktPolygon, Bbox, TimeStamp, IsCurrent, Centroid, ZoomLevel,
         ObservationCount, CreatedAt, UpdatedAt, IsDeleted)
    SELECT k.Id, k.DocumentId, k.Fid, k.Name, k.AreaTypeId, k.ParentFid, k.SyncDateTime,
           k.WktPolygon, k.Bbox, k.TimeStamp, k.IsCurrent, k.Centroid, k.ZoomLevel,
           NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
    FROM ' + QUOTENAME(@kilde) + N'.dbo.Area k
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Area m WHERE m.Id = k.Id);

    SET IDENTITY_INSERT dbo.Area OFF;';

EXEC sp_executesql @sql;

PRINT 'Area: ' + CAST(@@ROWCOUNT AS varchar) + ' rader satt inn';

-- --- Verifisering ----------------------------------------------------------
--
-- HEVER FEIL, SKRIVER IKKE BARE ADVARSEL. En halvkopiert base ser ut som en
-- base som virker: søket svarer, bare med færre treff.
DECLARE @mal int = (SELECT COUNT(*) FROM dbo.Area);
DECLARE @utenGeometri int = (SELECT COUNT(*) FROM dbo.Area WHERE WktPolygon IS NULL);
DECLARE @srider int = (SELECT COUNT(DISTINCT WktPolygon.STSrid) FROM dbo.Area WHERE WktPolygon IS NOT NULL);

PRINT 'Malbase: ' + CAST(@mal AS varchar) + ' omrader, '
    + CAST(@utenGeometri AS varchar) + ' uten geometri, '
    + CAST(@srider AS varchar) + ' distinkt SRID';

IF @mal < @antall
BEGIN
    RAISERROR('Malbasen har %d omrader mot kildens %d. Kopieringen er ufullstendig.',
        16, 1, @mal, @antall);
END

-- MER ENN ÉN SRID ER EN STILLE FEIL. En romlig operasjon mellom to ulike
-- SRID-er gir NULL, ikke en feilmelding, så et blandet register ville fått
-- områdetilknytning til å svare «ingen overlapp» for halvparten av radene.
IF @srider > 1
BEGIN
    RAISERROR('Area har %d ulike SRID-er. Omradetilknytning vil svare feil.', 16, 1, @srider);
END

SET NOEXEC OFF;
