-- ============================================================================
-- RebuildLocationAreasFromFootprints — kobler områder fra lokalitetens OMRISS
-- for data som alt er importert.
--
-- HVORFOR
-- Importen slo lenge opp områdene fra PUNKTET (East/North). Artskart 2 gjør det
-- også, men i tillegg kobler AreasImporter.AttachAndDetachLocationsToAreas om
-- igjen alle lokaliteter der Location.Geometry berører området, hver gang et
-- område oppdateres — og den geometrien er omrisset fra footprintWKT når kilden
-- har et. Fordi områdene i Artskart 2 henger på LOKALITETEN og ikke på funnet,
-- er det omrisskoblingene som står der til vanlig. Det er dette
-- paritetsmålingen så som områdekoblinger Artskart 2 har og Artskart 3 mangler,
-- enda områdepolygonene er like i begge baser.
--
-- ImportGeometryStep er rettet, men bare for NYE importer. Dette skriptet retter
-- det som alt står i basen, uten reimport.
--
-- DET TRENGS INGEN REIMPORT FORDI OMRISSET ALT LIGGER DER. Importen har alltid
-- skrevet omriss-eller-punkt til Location.Geometry — endringen gjaldt hvilken
-- geometri som ble SLÅTT OPP MED, ikke hvilken som ble LAGRET. Ingenting her
-- leser cachen.
--
-- METODEN ER VERIFISERT ANDRE STEDER
-- Samme romlige snitt som Scripts/RebuildLocationAreasForAreaTypes.sql, som mot
-- Artskart3IndexProdLikeTestMigrations reproduserer radantallet eksakt for alle
-- ti områdene av type 4 og 6 — 256 054 mot 256 054, null avvik. Det er sterk
-- indikasjon på at oppstrømsprosessen i Artskart 2 bruker rent romlig snitt,
-- uten buffer eller senterpunktregel.
--
-- DETTE SKRIPTET LEGGER BARE TIL. Det finnes ingen DELETE. Artskart 2s
-- AttachAndDetach FJERNER de gamle koblingene, så en lokalitet der
-- punktkoblingen ikke dekkes av omrisset beholder en ekstra kobling hos oss.
-- Punktet og omrisset kommer fra ulike kildefelt og kan være uenige — målt i ett
-- tilfelle 0,9 m — så det er en reell, men sannsynligvis marginal forskjell.
-- Sletting er bevisst holdt utenfor: en DELETE her kan ikke angres, og
-- ObservationEntityIndex utledes av tabellen.
--
-- DET SKRIPTET IKKE KAN RETTE: DE AVVISTE POSTENE. En post der punktet bommet på
-- alle påkrevde områdetyper, men omrisset ville truffet, ble avvist med
-- NoHitOnRequiredAreadatasets og finnes ikke i dbo.Observation i det hele tatt.
-- De kommer bare inn med en reimport. Del 0 teller hvor mange det kan dreie seg
-- om, så langt det lar seg se fra RejectedRecord.
--
-- KJØRETID
-- Løkka går ett område av gangen med geometrien i en variabel, fordi det er slik
-- den romlige indeksen på Location.Geometry faktisk brukes. Målt i prodlike tok
-- de ti største havområdene 5-252 ms hver over hele Location-tabellen på 5,1
-- millioner rader. Med 4 224 områder er størrelsesorden titalls minutter, ikke
-- timer — men mål det med @DryRun = 1 først.
--
-- ============================================================================
-- KJØR FØRST MED @DryRun = 1. Da skrives ingenting; du får bare tallene.
-- ============================================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @DryRun BIT = 1;   -- 1 = rapporter bare, ikke skriv

-- Begrens til én områdetype hvis du vil prøve i det små først. NULL = alle.
DECLARE @BareAreaTypeId INT = NULL;

-- Start løkka fra dette området (Area.Id, står som «id» i loggen) etter et
-- avbrudd. Områdene før det i løkkas rekkefølge hoppes over. NULL = fra start.
-- Det er trygt å starte fra området som pågikk da du avbrøt: det ble rullet
-- tilbake og gjøres på nytt.
DECLARE @FraAreaId INT = NULL;

DECLARE @Start    DATETIME2 = SYSUTCDATETIME();
DECLARE @Msg      NVARCHAR(400);
DECLARE @Tall     BIGINT;
DECLARE @Tall2    BIGINT;
DECLARE @Sekunder INT;

SET @Msg = CONCAT('=== RebuildLocationAreasFromFootprints === DryRun=', @DryRun);
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

-- ===========================================================================
-- DEL 0 — FORKONTROLLER
-- ===========================================================================
RAISERROR('--- Del 0: forkontroller ---', 0, 1) WITH NOWAIT;

-- 0a. SRID.
--
-- ULIK SRID GIR NULL FRA STIntersects, IKKE FEILMELDING. Resultatet blir null
-- treff, og «ingen nye koblinger» ser da ut som et gyldig svar.
--
-- CacheToIndex-grenen skriver 25833 der develop-baserte baser har 32633 (se
-- RelabelGeometrySrid). Skriptet krever bare at de to SIDENE er like, ikke en
-- bestemt verdi.
DECLARE @LocSrid INT, @AntallAreaSrid INT, @AreaSrid INT;

SELECT TOP 1 @LocSrid = Geometry.STSrid
FROM dbo.Location
WHERE Geometry IS NOT NULL;

SELECT @AntallAreaSrid = COUNT(DISTINCT a.WktPolygon.STSrid)
FROM dbo.Area a
WHERE a.IsCurrent = 1
  AND a.WktPolygon IS NOT NULL
  AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId);

IF @AntallAreaSrid <> 1
BEGIN
    RAISERROR('AVBRUTT: omraadene har flere ulike SRID-er.', 0, 1) WITH NOWAIT;

    SELECT DISTINCT a.AreaTypeId, a.WktPolygon.STSrid AS Srid
    FROM dbo.Area a
    WHERE a.IsCurrent = 1 AND a.WktPolygon IS NOT NULL
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId);

    RAISERROR('Alle maa ha samme SRID som Location.Geometry.', 16, 1);
    RETURN;
END

SELECT TOP 1 @AreaSrid = a.WktPolygon.STSrid
FROM dbo.Area a
WHERE a.IsCurrent = 1 AND a.WktPolygon IS NOT NULL
  AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId);

IF @LocSrid IS NULL OR @AreaSrid IS NULL OR @LocSrid <> @AreaSrid
BEGIN
    SET @Msg = CONCAT('AVBRUTT: Location.Geometry har SRID ',
                      ISNULL(CAST(@LocSrid AS NVARCHAR(20)), 'NULL'),
                      ', omraadene har ',
                      ISNULL(CAST(@AreaSrid AS NVARCHAR(20)), 'NULL'),
                      '. STIntersects ville returnert NULL for alle rader.');
    RAISERROR(@Msg, 16, 1);
    RETURN;
END

SET @Msg = CONCAT('SRID OK: begge er ', @LocSrid, '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

-- 0b. Den romlige indeksen på Location.Geometry.
--
-- Uten den blir løkka en full skanning per område, altså 4 224 skanninger av
-- 5,1 millioner geometrier. Det er forskjellen på titalls minutter og dager.
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Location') AND type_desc = N'SPATIAL')
BEGIN
    RAISERROR('AVBRUTT: dbo.Location har ingen romlig indeks paa Geometry.', 0, 1) WITH NOWAIT;
    RAISERROR('Opprett [SpatialIndex-Geometry] foerst - se InitialBaseline.', 16, 1);
    RETURN;
END

RAISERROR('Romlig indeks paa dbo.Location: OK.', 0, 1) WITH NOWAIT;

-- 0c. Gjeldende områder uten polygon. Et område uten geometri gir null treff, og
-- ville sett ut som et område uten lokaliteter i stedet for som manglende data.
IF EXISTS (
    SELECT 1 FROM dbo.Area a
    WHERE a.IsCurrent = 1 AND a.WktPolygon IS NULL
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId))
BEGIN
    RAISERROR('AVBRUTT: gjeldende omraader uten WktPolygon:', 0, 1) WITH NOWAIT;

    SELECT a.Id, a.AreaTypeId, a.Fid, a.Name
    FROM dbo.Area a
    WHERE a.IsCurrent = 1 AND a.WktPolygon IS NULL
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId);

    RAISERROR('Geometrien maa paa plass foerst.', 16, 1);
    RETURN;
END

-- 0d. Fid-ene må kunne bli til et heltall.
--
-- ObservationEntityIndex.EntityId er IKKE Area.Id — den utledes av Fid, slik
-- DerivedTableSql.EntityIndex gjør det: områdetype 3 stripper «Naturbase VV»,
-- resten stripper understrek. En Fid som ikke er et tall etterpå ville fått
-- indeksinnsettingen til å kaste midt i løkka, etter at koblingene var skrevet.
IF EXISTS (
    SELECT 1 FROM dbo.Area a
    WHERE a.IsCurrent = 1
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId)
      AND TRY_CAST(
            CASE WHEN a.AreaTypeId = 3 THEN REPLACE(a.Fid, 'Naturbase VV', '')
                 ELSE REPLACE(a.Fid, '_', '') END AS INT) IS NULL)
BEGIN
    RAISERROR('AVBRUTT: gjeldende omraader der Fid ikke kan bli et heltall:', 0, 1) WITH NOWAIT;

    SELECT a.Id, a.AreaTypeId, a.Fid, a.Name
    FROM dbo.Area a
    WHERE a.IsCurrent = 1
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId)
      AND TRY_CAST(
            CASE WHEN a.AreaTypeId = 3 THEN REPLACE(a.Fid, 'Naturbase VV', '')
                 ELSE REPLACE(a.Fid, '_', '') END AS INT) IS NULL;

    RAISERROR('EntityId utledes av Fid og kan ikke settes for disse.', 16, 1);
    RETURN;
END

RAISERROR('Fid-konvertering: OK.', 0, 1) WITH NOWAIT;

-- 0e. Hvor mange lokaliteter har i det hele tatt et omriss?
--
-- Dette er tallet som avgjør om jobben er stor eller liten. Et punkt har
-- STNumPoints() = 1; alt over er et omriss. Samme test som ImportBatch.ErOmriss.
SELECT @Tall = COUNT_BIG(*) FROM dbo.Location WHERE Geometry IS NOT NULL;

SELECT @Tall2 = COUNT_BIG(*) FROM dbo.Location
WHERE Geometry IS NOT NULL AND Geometry.STNumPoints() > 1;

SET @Msg = CONCAT('Lokaliteter med geometri: ', FORMAT(@Tall, 'N0'),
                  ', av dem med omriss: ', FORMAT(@Tall2, 'N0'));
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

IF @Tall2 = 0
BEGIN
    RAISERROR('Ingen lokaliteter har omriss. Ingenting aa rette.', 0, 1) WITH NOWAIT;
    RETURN;
END

-- 0f. Hvor mange poster ble avvist fordi PUNKTET bommet? Disse kan skriptet ikke
-- hjelpe — de finnes ikke i dbo.Observation.
--
-- TALLET ER EN ØVRE GRENSE, ikke et anslag. Det rommer både postene som ville
-- blitt reddet av omrisset og dem som ganske enkelt ligger utenfor Norge og skal
-- være avvist. Hvilke av dem som hadde et footprintWKT står i cachen, ikke her.
--
-- NotificationCode er en INT-kolonne. 4 er
-- RecordNotificationCode.NoHitOnRequiredAreadatasets — se enumen; en
-- strengsammenligning her ville gitt konverteringsfeil.
IF OBJECT_ID(N'dbo.RejectedRecord') IS NOT NULL
BEGIN
    SELECT @Tall = COUNT_BIG(*)
    FROM dbo.RejectedRecord r
    JOIN dbo.ProcessRecordResult p ON p.RejectedRecord_Id = r.Id
    WHERE p.NotificationCode = 4;

    SET @Msg = CONCAT('Avvist med NoHitOnRequiredAreadatasets (kode 4): ',
                      FORMAT(ISNULL(@Tall, 0), 'N0'),
                      ' poster - oevre grense. DISSE RETTES IKKE HER.');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END

-- ===========================================================================
-- DEL 1 og 2 — KOBLINGEN OG INDEKSRADEN, ETT OMRÅDE AV GANGEN
--
-- Begge gjøres i samme løkke. Det holder arbeidsmengden avgrenset, gjør loggen
-- lesbar, og gjør at en avbrutt kjøring kan startes på nytt: begge
-- innsettingene er NOT EXISTS-voktet, og primærnøklene (LocationId, AreaId) og
-- (ObservationId, EntityTypeId, EntityId) gjør duplikater umulige uansett.
--
-- DE TO INNSETTINGENE FOR ET OMRÅDE ER ÉN TRANSAKSJON. Uten den kunne et avbrudd
-- mellom dem etterlate koblinger uten indeksrader, og en ny kjøring ville ikke
-- rettet det: da er @Treff 0 for området, og indeksinnsettingen hoppes over.
-- Med XACT_ABORT ON rulles et halvferdig område tilbake ved avbrudd.
--
-- En ny kjøring starter fra begynnelsen og teller alle områdene på nytt. Sett
-- @FraAreaId for å hoppe over dem som allerede er ferdige.
-- ===========================================================================
RAISERROR('--- Del 1 og 2: omraade for omraade ---', 0, 1) WITH NOWAIT;

DECLARE @Res TABLE (
    AreaId INT, AreaTypeId INT, Fid NVARCHAR(50), Navn NVARCHAR(200),
    KoblingerFoer BIGINT, OmrissTreff BIGINT, NyeKoblinger BIGINT,
    NyeIndeksrader BIGINT, Ms INT);

DECLARE @Id INT, @Type INT, @Fid NVARCHAR(50), @Navn NVARCHAR(200);
DECLARE @g geometry, @EntityId INT;
DECLARE @Foer BIGINT, @Treff BIGINT, @Nye BIGINT, @NyeIdx BIGINT;
DECLARE @t DATETIME2;
DECLARE @Teller INT = 0, @AntallOmrader INT;

-- Løkka går i rekkefølgen (AreaTypeId, Id), så startpunktet er begge to.
DECLARE @FraType INT = NULL;
IF @FraAreaId IS NOT NULL
BEGIN
    SELECT @FraType = a.AreaTypeId
    FROM dbo.Area a
    WHERE a.Id = @FraAreaId AND a.IsCurrent = 1 AND a.WktPolygon IS NOT NULL
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId);

    IF @FraType IS NULL
    BEGIN
        SET @Msg = CONCAT('AVBRUTT: @FraAreaId ', @FraAreaId,
                          ' er ikke et gjeldende omraade med geometri i utvalget.');
        RAISERROR(@Msg, 16, 1);
        RETURN;
    END

    SET @Msg = CONCAT('Starter fra omraade ', @FraAreaId, ' (type ', @FraType, ').');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END

SELECT @AntallOmrader = COUNT(*)
FROM dbo.Area a
WHERE a.IsCurrent = 1 AND a.WktPolygon IS NOT NULL
  AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId)
  AND (@FraType IS NULL OR a.AreaTypeId > @FraType
       OR (a.AreaTypeId = @FraType AND a.Id >= @FraAreaId));

SET @Msg = CONCAT(@AntallOmrader, ' gjeldende omraader skal gjennomgaas.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

DECLARE omr CURSOR LOCAL FAST_FORWARD FOR
    SELECT a.Id, a.AreaTypeId, a.Fid, a.Name
    FROM dbo.Area a
    WHERE a.IsCurrent = 1 AND a.WktPolygon IS NOT NULL
      AND (@BareAreaTypeId IS NULL OR a.AreaTypeId = @BareAreaTypeId)
      AND (@FraType IS NULL OR a.AreaTypeId > @FraType
           OR (a.AreaTypeId = @FraType AND a.Id >= @FraAreaId))
    ORDER BY a.AreaTypeId, a.Id;

OPEN omr;
FETCH NEXT FROM omr INTO @Id, @Type, @Fid, @Navn;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Teller = @Teller + 1;
    SET @t = SYSUTCDATETIME();
    SET @Nye = 0;
    SET @NyeIdx = 0;

    SELECT @Foer = COUNT_BIG(*) FROM dbo.LocationAreas WHERE AreaId = @Id;

    -- Geometrien i en variabel: det er slik den romlige indeksen faktisk brukes.
    -- Skrevet som join mot a.WktPolygon er det ikke gitt at optimalisereren
    -- finner samme plan.
    SET @g = (SELECT WktPolygon FROM dbo.Area WHERE Id = @Id);

    SET @EntityId = CASE WHEN @Type = 3
                         THEN CAST(REPLACE(@Fid, 'Naturbase VV', '') AS INT)
                         ELSE CAST(REPLACE(@Fid, '_', '') AS INT) END;

    -- Hvor mange OMRISS-lokaliteter berører området uten å ha koblingen?
    --
    -- Punktlokaliteter holdes utenfor med vilje. For dem ga importen allerede
    -- riktig svar, og å ta dem med ville blandet sammen «koblinger omrisset gir»
    -- med «koblinger importen av andre grunner ikke fikk med» — to helt ulike
    -- feil, som fortjener hver sin kjøring.
    SELECT @Treff = COUNT_BIG(*)
    FROM dbo.Location l WITH (NOLOCK)
    WHERE l.Geometry.STIntersects(@g) = 1
      AND l.Geometry.STNumPoints() > 1
      AND NOT EXISTS (SELECT 1 FROM dbo.LocationAreas la
                      WHERE la.LocationId = l.Id AND la.AreaId = @Id);

    IF @DryRun = 0 AND @Treff > 0
    BEGIN
        -- Begge innsettingene eller ingen, se innledningen til del 1 og 2.
        BEGIN TRANSACTION;

        INSERT INTO dbo.LocationAreas (LocationId, AreaId)
        SELECT l.Id, @Id
        FROM dbo.Location l
        WHERE l.Geometry.STIntersects(@g) = 1
          AND l.Geometry.STNumPoints() > 1
          AND NOT EXISTS (SELECT 1 FROM dbo.LocationAreas la
                          WHERE la.LocationId = l.Id AND la.AreaId = @Id);

        SET @Nye = @@ROWCOUNT;

        -- KOLONNENE ER TATT ORDRETT FRA DerivedTableSql.EntityIndex, som er det
        -- importen selv kjører. Avviker de, avviker en rettet rad fra en
        -- importert rad i de denormaliserte filterkolonnene, og søket gir ulikt
        -- svar på de to.
        --
        -- Går over LocationAreas og ikke over de nye radene alene: da retter den
        -- også indeksrader som måtte mangle av andre grunner, og den kan kjøres
        -- om igjen etter et avbrudd uten å miste noe.
        INSERT INTO dbo.ObservationEntityIndex (
            ObservationId, EntityTypeId, EntityId,
            BasisOfRecordId, CategoryId, CoordinatePrecisionInMeters, DateTimeCollected,
            MonthCollected, HasMediaFiles, RegistrationStatusId, TaxonGroupId,
            SpeciesTaxonId, GenusTaxonId, FamilyTaxonId, OrderTaxonId,
            BehaviorId, DatasetOrgId, InstitutionOrgId, LocationId
        )
        SELECT DISTINCT
            o.Id,
            @Type,
            @EntityId,
            o.BasisOfRecordId,
            o.CategoryId,
            o.CoordinatePrecisionInMeters,
            o.DateTimeCollected,
            CAST(MONTH(o.DateTimeCollected) AS TINYINT),
            o.HasMediaFiles,
            o.RegistrationStatusId,
            o.TaxonGroupId,
            h.SpeciesTaxonId,
            h.GenusTaxonId,
            h.FamilyTaxonId,
            -- Nærmeste høyere takson når ordenen mangler, se ObservationEntityIndex.OrderTaxonId.
            COALESCE(h.OrderTaxonId, h.SuperorderTaxonId, h.CohortTaxonId, h.InfraclassTaxonId, h.SubclassTaxonId, h.ClassTaxonId, h.SuperclassTaxonId, h.SubphylumTaxonId, h.PhylumTaxonId, h.SubkingdomTaxonId, h.KingdomTaxonId),
            o.BehaviorId,
            o.DatasetOrgId,
            o.InstitutionOrgId,
            o.LocationId
        FROM dbo.LocationAreas la
        INNER JOIN dbo.Observation o ON o.LocationId = la.LocationId
        LEFT JOIN dbo.ObservationTaxonHierarchy h ON h.ObservationId = o.Id
        WHERE la.AreaId = @Id
          AND o.IsDeleted = 0
          AND NOT EXISTS (SELECT 1 FROM dbo.ObservationEntityIndex i
                          WHERE i.ObservationId = o.Id
                            AND i.EntityTypeId = @Type
                            AND i.EntityId = @EntityId);

        SET @NyeIdx = @@ROWCOUNT;

        COMMIT TRANSACTION;
    END

    SET @Sekunder = DATEDIFF(MILLISECOND, @t, SYSUTCDATETIME());

    INSERT INTO @Res
    VALUES (@Id, @Type, @Fid, @Navn, @Foer, @Treff, @Nye, @NyeIdx, @Sekunder);

    -- Logg bare områder som har noe å melde, pluss et livstegn hvert hundrede.
    -- 4 224 linjer med «0 nye» er støy.
    IF @Treff > 0 OR @Teller % 100 = 0
    BEGIN
        SET @Msg = CONCAT(FORMAT(SYSUTCDATETIME(), 'HH:mm:ss'),
                          ' | ', @Teller, '/', @AntallOmrader,
                          ' | type ', @Type,
                          ' | id ', @Id,
                          ' | ', LEFT(ISNULL(@Navn, @Fid), 34),
                          ' | foer ', FORMAT(@Foer, 'N0'),
                          ' | omrisstreff ', FORMAT(@Treff, 'N0'),
                          ' | nye ', FORMAT(@Nye, 'N0'),
                          ' | idx ', FORMAT(@NyeIdx, 'N0'),
                          ' | ', @Sekunder, ' ms');
        RAISERROR(@Msg, 0, 1) WITH NOWAIT;
    END

    FETCH NEXT FROM omr INTO @Id, @Type, @Fid, @Navn;
END

CLOSE omr;
DEALLOCATE omr;

-- ===========================================================================
-- DEL 3 — OPPSUMMERING OG VERIFISERING
-- ===========================================================================
RAISERROR('--- Del 3: oppsummering ---', 0, 1) WITH NOWAIT;

SELECT @Tall = SUM(OmrissTreff), @Tall2 = SUM(NyeKoblinger) FROM @Res;

DECLARE @Idx BIGINT = (SELECT SUM(NyeIndeksrader) FROM @Res);

SET @Sekunder = DATEDIFF(SECOND, @Start, SYSUTCDATETIME());
SET @Msg = CONCAT('Ferdig paa ', @Sekunder, ' s. Omrisstreff uten kobling: ',
                  FORMAT(ISNULL(@Tall, 0), 'N0'),
                  ', nye koblinger: ', FORMAT(ISNULL(@Tall2, 0), 'N0'),
                  ', nye indeksrader: ', FORMAT(ISNULL(@Idx, 0), 'N0'));
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

SELECT AreaTypeId,
       Omrader        = COUNT(*),
       OmrissTreff    = SUM(OmrissTreff),
       NyeKoblinger   = SUM(NyeKoblinger),
       NyeIndeksrader = SUM(NyeIndeksrader),
       MsTotalt       = SUM(Ms)
FROM @Res
GROUP BY AreaTypeId
ORDER BY AreaTypeId;

-- De tjue områdene med flest treff. Her ser du om noe er urimelig: en lang
-- elvestrekning kan berøre mange kommuner, og det er meningen, men ett enkelt
-- område med hundretusener av nye koblinger er verdt et blikk før du skriver.
SELECT TOP 20 AreaId, AreaTypeId, Fid, Navn, KoblingerFoer, OmrissTreff,
       NyeKoblinger, NyeIndeksrader, Ms
FROM @Res
ORDER BY OmrissTreff DESC;

-- Kontroll: koblinger i LocationAreas uten tilsvarende indeksrad. Forventet 0
-- etter en kjøring med @DryRun = 0. Tellingen gjelder alle områder, ikke bare
-- dem løkka gikk gjennom denne gangen. Er den ikke 0, rettes det ikke av en ny
-- kjøring: indeksinnsettingen går bare for områder med nye omrisstreff.
IF @DryRun = 0
BEGIN
    SELECT @Tall = COUNT_BIG(*)
    FROM dbo.LocationAreas la
    JOIN dbo.Area a ON a.Id = la.AreaId AND a.IsCurrent = 1
    JOIN dbo.Observation o ON o.LocationId = la.LocationId AND o.IsDeleted = 0
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.ObservationEntityIndex i
        WHERE i.ObservationId = o.Id
          AND i.EntityTypeId = a.AreaTypeId
          AND i.EntityId = CASE WHEN a.AreaTypeId = 3
                                THEN CAST(REPLACE(a.Fid, 'Naturbase VV', '') AS INT)
                                ELSE CAST(REPLACE(a.Fid, '_', '') AS INT) END);

    SET @Msg = CONCAT('Koblinger uten indeksrad: ', FORMAT(ISNULL(@Tall, 0), 'N0'),
                      ' (forventet 0).');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END

-- ===========================================================================
-- ETTERARBEID — ETTER AT @DryRun = 0 HAR GÅTT GJENNOM
--
--   1. Scripts/BuildHistoricalAreaLocations.sql   historiske områdekoblinger
--   2. Scripts/BuildAreaCountCache.sql            tellingene per område
--   3. Scripts/BuildLocationCountCache.sql        lokasjonsbufferen
--
-- Tellingene er avledet av ObservationEntityIndex og er feil til de bygges om.
--
-- COLUMNSTOREN: innsettingene havner i delta-lagre. Er antallet nye indeksrader
-- stort, sjekk fordelingen med
--
--   SELECT state_desc, COUNT(*) AS Grupper, SUM(total_rows) AS Rader
--   FROM sys.dm_db_column_store_row_group_physical_stats
--   WHERE object_id = OBJECT_ID('dbo.ObservationEntityIndex')
--   GROUP BY state_desc;
--
-- og komprimer eventuelt med
--
--   ALTER INDEX IX_OEI_Columnstore ON dbo.ObservationEntityIndex
--       REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
--
-- Kolonnen heter state_desc, ikke state_description — det navnet finnes bare på
-- katalogvisningen sys.column_store_row_groups, og gir ellers Msg 207.
-- ===========================================================================
