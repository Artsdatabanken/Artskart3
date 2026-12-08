/*
    Retter poster som fikk ukjent atferd fordi dbo.Behavior var tom (bare -1
    «unrecognised»). Kjoeres etter at Behavior er seedet (SeedReferenceData).

    For hver feil med ValidationCode 13 (BehaviorValueUnknown) der verdien i
    ErrorContext naa treffer en atferd paa navn eller variant, gjoer skriptet det
    importen ville gjort:

      - legger inn ObservationBehaviors og sletter feilen
      - fjerner «Behavior ikke gjenkjent '<verdi>'. » fra Notes
      - fjerner _original_Behavior fra DynamicProperties naar ingen ukjent verdi staar igjen
      - setter HasErrors, BehaviorId og QualityIssue paa nytt fra radene som staar igjen
      - fjerner tagg 8 naar posten ikke har flere feil. Alle stegene som setter
        QualityIssue, legger ogsaa inn en feilrad, saa uten feil er taggen uten grunn
      - setter BehaviorId i ObservationEntityIndex

    HEKKEPOSTENE ROERES IKKE: arter med en artsregel som krever hekkeatferd
    (SensitiveSpeciesRules.Hekking), med en verdi som naa gir reproductive (6) eller
    possiblereproductive (7). Maskeringen deres kan vaere feil, og det kan ikke rettes med
    SQL. De blir staaende i dbo.ReprocessQueue og tolkes om av importen.

    KOEN KRYMPES: alle andre rader i dbo.ReprocessQueue slettes, fordi skriptet retter dem.

    @Skriv = 0 (standard) teller bare. Sett @Skriv = 1 for aa rette.
    Kjoeres uten omsluttende transaksjon; hver bunt er sin egen. Kan kjoeres paa nytt:
    rettede poster har ikke lenger feil 13 og blir ikke funnet igjen.

    MERK: JSON_MODIFY kan skrive DynamicProperties med annen tegnroemming enn importens
    serialisering. Innholdet blir det samme.

    ETTERPAA: import-nightly, som toemmer koen og kjoerer columnstore-vedlikeholdet og
    tellingene.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Skriv BIT = 0;
DECLARE @BatchSize INT = 50000;

IF NOT EXISTS (SELECT 1 FROM dbo.Behavior WHERE Id BETWEEN 1 AND 7)
BEGIN
    RAISERROR('dbo.Behavior er ikke seedet. Kjoer Behavior-blokken i SeedReferenceData foerst.', 16, 1);
    RETURN;
END;

-- Verdi -> atferd, som EfReferenceValueRegistry: navn foerst, saa varianter. Laveste Id
-- vinner. Ordinal sammenlikning, og «unrecognised»/«ukjent» kan ikke treffes.
DROP TABLE IF EXISTS #Kart;
CREATE TABLE #Kart (Verdi NVARCHAR(400) COLLATE Latin1_General_BIN2 NOT NULL PRIMARY KEY, BehaviorId INT NOT NULL);

INSERT INTO #Kart (Verdi, BehaviorId)
SELECT Name, MIN(Id) FROM dbo.Behavior
WHERE Name NOT IN (N'unrecognised', N'ukjent')
GROUP BY Name;

INSERT INTO #Kart (Verdi, BehaviorId)
SELECT v.value, MIN(b.Id)
FROM dbo.Behavior b
CROSS APPLY STRING_SPLIT(b.Variants, N'|') v
WHERE b.Name NOT IN (N'unrecognised', N'ukjent') AND LEN(v.value) > 0
  AND NOT EXISTS (SELECT 1 FROM #Kart k WHERE k.Verdi = v.value COLLATE Latin1_General_BIN2)
GROUP BY v.value;

-- Taksonene med artsregel som krever hekkeatferd (SensitiveSpeciesRules.cs).
DROP TABLE IF EXISTS #Hekkeregel;
CREATE TABLE #Hekkeregel (TaxonId INT NOT NULL PRIMARY KEY);
INSERT INTO #Hekkeregel VALUES (48025),(4614),(3478),(48039),(3910),(4612),(4626),(3859),(3918),(48072),
    (48032),(48020),(3907),(3853),(3878),(4624),(3880),(3887),(3911),(3521),(3899),(4205),(4200),(3756),
    (156989),(3479);

RAISERROR('Finner feilene som kan rettes ...', 0, 1) WITH NOWAIT;

DROP TABLE IF EXISTS #Feil;
CREATE TABLE #Feil (
    FeilId INT NOT NULL PRIMARY KEY,
    ObservationId INT NOT NULL,
    Verdi NVARCHAR(400) COLLATE Latin1_General_BIN2 NOT NULL,
    BehaviorId INT NOT NULL);

INSERT INTO #Feil (FeilId, ObservationId, Verdi, BehaviorId)
SELECT e.Id, e.ObservationId, k.Verdi, k.BehaviorId
FROM dbo.ObservationError e
INNER JOIN #Kart k ON k.Verdi = e.ErrorContext COLLATE Latin1_General_BIN2
INNER JOIN dbo.Observation o ON o.Id = e.ObservationId
WHERE e.ValidationCode = 13 AND o.IsDeleted = 0;

CREATE INDEX IX_Feil_Obs ON #Feil (ObservationId);

DROP TABLE IF EXISTS #Hekking;
SELECT DISTINCT f.ObservationId, o.NodeId, o.ProxyId
INTO #Hekking
FROM #Feil f
INNER JOIN dbo.Observation o ON o.Id = f.ObservationId
WHERE f.BehaviorId IN (6, 7)
  AND EXISTS (SELECT 1 FROM dbo.ObservationTaxons ot INNER JOIN #Hekkeregel h ON h.TaxonId = ot.TaxonId
              WHERE ot.ObservationId = f.ObservationId);

DELETE f FROM #Feil f INNER JOIN #Hekking m ON m.ObservationId = f.ObservationId;

DROP TABLE IF EXISTS #Poster;
SELECT DISTINCT ObservationId INTO #Poster FROM #Feil;
ALTER TABLE #Poster ADD PRIMARY KEY (ObservationId);

DECLARE @Msg NVARCHAR(400);
SELECT @Msg = CONCAT('Feilrader som rettes: ', (SELECT COUNT(*) FROM #Feil),
                     '. Poster: ', (SELECT COUNT(*) FROM #Poster),
                     '. Hekkeposter som blir i koen: ', (SELECT COUNT(*) FROM #Hekking),
                     '. Rader i koen naa: ', (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

SELECT f.Verdi, f.BehaviorId, COUNT(*) AS Feilrader FROM #Feil f GROUP BY f.Verdi, f.BehaviorId ORDER BY Feilrader DESC;
SELECT NodeId, COUNT(*) AS Hekkeposter FROM #Hekking GROUP BY NodeId ORDER BY NodeId;

IF @Skriv = 0
BEGIN
    RAISERROR('@Skriv = 0: ingenting er endret.', 0, 1) WITH NOWAIT;
    RETURN;
END;

-- Koen: bare hekkepostene skal tolkes om. Sletter i bunter for aa holde transaksjonene smaa.
RAISERROR('Krymper koen til hekkepostene ...', 0, 1) WITH NOWAIT;

DROP TABLE IF EXISTS #Behold;
SELECT DISTINCT NodeId, ProxyId INTO #Behold FROM #Hekking WHERE ProxyId IS NOT NULL;
ALTER TABLE #Behold ALTER COLUMN ProxyId NVARCHAR(255) NOT NULL;
ALTER TABLE #Behold ADD PRIMARY KEY (NodeId, ProxyId);

DECLARE @Slettet INT = 1;
WHILE @Slettet > 0
BEGIN
    DELETE TOP (@BatchSize) q
    FROM dbo.ReprocessQueue q
    WHERE NOT EXISTS (SELECT 1 FROM #Behold b WHERE b.NodeId = q.NodeId AND b.ProxyId = q.ProxyId);
    SET @Slettet = @@ROWCOUNT;
END;

SELECT @Msg = CONCAT('Rader igjen i koen: ', (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

DROP TABLE IF EXISTS #Bunt;
CREATE TABLE #Bunt (ObservationId INT NOT NULL PRIMARY KEY);

DECLARE @Rettet BIGINT = 0, @Rader INT, @Nr INT, @MaksNr INT;

WHILE 1 = 1
BEGIN
    DELETE FROM #Bunt;
    INSERT INTO #Bunt (ObservationId) SELECT TOP (@BatchSize) ObservationId FROM #Poster ORDER BY ObservationId;
    SET @Rader = @@ROWCOUNT;
    IF @Rader = 0 BREAK;

    BEGIN TRANSACTION;

    INSERT INTO dbo.ObservationBehaviors (ObservationId, BehaviorId)
    SELECT DISTINCT f.ObservationId, f.BehaviorId
    FROM #Feil f
    INNER JOIN #Bunt b ON b.ObservationId = f.ObservationId
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ObservationBehaviors x
                      WHERE x.ObservationId = f.ObservationId AND x.BehaviorId = f.BehaviorId);

    -- En verdi per runde per post, fordi en UPDATE bare kan endre hver rad én gang.
    DROP TABLE IF EXISTS #Notat;
    SELECT f.ObservationId, f.Verdi, ROW_NUMBER() OVER (PARTITION BY f.ObservationId ORDER BY f.Verdi) AS Nr
    INTO #Notat
    FROM (SELECT DISTINCT f.ObservationId, f.Verdi FROM #Feil f INNER JOIN #Bunt b ON b.ObservationId = f.ObservationId) f;

    SELECT @MaksNr = ISNULL(MAX(Nr), 0), @Nr = 1 FROM #Notat;
    WHILE @Nr <= @MaksNr
    BEGIN
        UPDATE d
        SET d.Notes = NULLIF(REPLACE(d.Notes COLLATE Latin1_General_BIN2, N'Behavior ikke gjenkjent ''' + n.Verdi + N'''. ', N''), N'')
        FROM dbo.ObservationDetails d
        INNER JOIN #Notat n ON n.ObservationId = d.Id AND n.Nr = @Nr;
        SET @Nr += 1;
    END;

    DELETE e
    FROM dbo.ObservationError e
    INNER JOIN #Feil f ON f.FeilId = e.Id
    INNER JOIN #Bunt b ON b.ObservationId = f.ObservationId;

    UPDATE d
    SET d.DynamicProperties = NULLIF(JSON_MODIFY(d.DynamicProperties, '$._original_Behavior', NULL), N'{}')
    FROM dbo.ObservationDetails d
    INNER JOIN #Bunt b ON b.ObservationId = d.Id
    WHERE d.DynamicProperties IS NOT NULL AND ISJSON(d.DynamicProperties) = 1
      AND NOT EXISTS (SELECT 1 FROM dbo.ObservationError e WHERE e.ObservationId = d.Id AND e.ValidationCode = 13);

    DELETE t
    FROM dbo.ObservationTags t
    INNER JOIN #Bunt b ON b.ObservationId = t.ObservationId
    WHERE t.TagId = 8
      AND NOT EXISTS (SELECT 1 FROM dbo.ObservationError e WHERE e.ObservationId = t.ObservationId);

    UPDATE o
    SET o.HasErrors = CASE WHEN EXISTS (SELECT 1 FROM dbo.ObservationError e WHERE e.ObservationId = o.Id) THEN 1 ELSE 0 END,
        o.QualityIssue = CASE WHEN EXISTS (SELECT 1 FROM dbo.ObservationTags t WHERE t.ObservationId = o.Id AND t.TagId = 8) THEN 1 ELSE 0 END,
        o.BehaviorId = (SELECT CAST(MIN(x.BehaviorId) AS TINYINT) FROM dbo.ObservationBehaviors x WHERE x.ObservationId = o.Id),
        o.UpdatedAt = SYSUTCDATETIME()
    FROM dbo.Observation o
    INNER JOIN #Bunt b ON b.ObservationId = o.Id;

    UPDATE i
    SET i.BehaviorId = o.BehaviorId
    FROM dbo.ObservationEntityIndex i
    INNER JOIN #Bunt b ON b.ObservationId = i.ObservationId
    INNER JOIN dbo.Observation o ON o.Id = i.ObservationId
    WHERE i.BehaviorId IS DISTINCT FROM o.BehaviorId;

    COMMIT TRANSACTION;

    DELETE p FROM #Poster p INNER JOIN #Bunt b ON b.ObservationId = p.ObservationId;

    SET @Rettet += @Rader;
    SET @Msg = CONCAT(@Rettet, ' poster rettet');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END;

SELECT @Msg = CONCAT('Ferdig: ', @Rettet, ' poster rettet. Rader igjen i koen (hekkeposter): ',
                     (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;
