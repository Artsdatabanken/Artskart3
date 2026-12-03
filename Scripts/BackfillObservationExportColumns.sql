/*
    Fyller Validated, QualityIssue og GbifId paa Observation.

    Kjoeres av migrasjon 20261111130702_BackfillObservationExportColumns; maalinger
    og begrunnelser staar der.

    Kan ogsaa kjoeres for haand som reparasjon, uten omsluttende transaksjon.
    Vannmerkene i dbo.BackfillProgress gjoer at en ny kjoering hopper over ferdig
    arbeid. Skal hele tabellen gjennomgaas paa nytt, slett radene
    'I1_ObservationValidatedAndQuality' og 'I2_ObservationGbifId' foerst.

    Skriptet setter bare flagg fra 0 til 1 og fyller tomme GbifId. Det nullstiller
    ikke verdier som ikke lenger har noen kilde.
*/
-- --- Validated og QualityIssue (3,5M + 2,1M rader, batchvis) ---------
SET NOCOUNT ON;

IF OBJECT_ID('dbo.BackfillProgress') IS NULL
    CREATE TABLE dbo.BackfillProgress (
        Section         VARCHAR(64) NOT NULL PRIMARY KEY,
        LastCompletedId INT         NOT NULL,
        UpdatedAt       DATETIME2   NOT NULL
            CONSTRAINT DF_BackfillProgress_UpdatedAt DEFAULT SYSUTCDATETIME()
    );

DECLARE @BatchSize INT = 500000;
DECLARE @MinId INT, @MaxId INT, @CurrentId INT, @BatchEnd INT;
DECLARE @Rows INT, @Total BIGINT = 0;
DECLARE @Msg NVARCHAR(400);
DECLARE @Start DATETIME2 = SYSUTCDATETIME();

SELECT @MinId = MIN(Id), @MaxId = MAX(Id) FROM dbo.Observation;

IF @MinId IS NULL
    RAISERROR('Observation er tom - ingenting aa fylle.', 0, 1) WITH NOWAIT;
ELSE
BEGIN
    SELECT @CurrentId = ISNULL((SELECT LastCompletedId FROM dbo.BackfillProgress
                                WHERE Section = 'I1_ObservationValidatedAndQuality'), @MinId - 1) + 1;

    IF @CurrentId > @MaxId
        RAISERROR('I1 allerede fullfoert - hopper over.', 0, 1) WITH NOWAIT;

    WHILE @CurrentId <= @MaxId
    BEGIN
        SET @BatchEnd = @CurrentId + @BatchSize - 1;

        -- BEGGE KOLONNENE I SAMME SETNING, og predikatet er per kolonne.
        --
        -- Skrives det (Validated = 0 OR QualityIssue = 0) AND (har tagg 3 OR har
        -- tagg 8), matcher en rad som bare mangler den ene fortsatt etter
        -- oppdateringen, og loekka ville aldri konvergert. Hvert CASE skriver
        -- derfor tilbake sin egen verdi naar taggen mangler.
        UPDATE o
        SET o.Validated    = CASE WHEN v.Treff = 1 THEN 1 ELSE o.Validated END,
            o.QualityIssue = CASE WHEN q.Treff = 1 THEN 1 ELSE o.QualityIssue END
        FROM dbo.Observation o
        CROSS APPLY (SELECT CAST(CASE WHEN EXISTS (
                        SELECT 1 FROM dbo.ObservationTags ot
                        WHERE ot.ObservationId = o.Id AND ot.TagId = 3) THEN 1 ELSE 0 END AS BIT) AS Treff) v
        CROSS APPLY (SELECT CAST(CASE WHEN EXISTS (
                        SELECT 1 FROM dbo.ObservationTags ot
                        WHERE ot.ObservationId = o.Id AND ot.TagId = 8) THEN 1 ELSE 0 END AS BIT) AS Treff) q
        WHERE o.Id >= @CurrentId AND o.Id <= @BatchEnd
          AND ((o.Validated = 0 AND v.Treff = 1) OR (o.QualityIssue = 0 AND q.Treff = 1))
        OPTION (RECOMPILE);

        SET @Rows = @@ROWCOUNT;
        SET @Total = @Total + @Rows;

        MERGE dbo.BackfillProgress AS t
        USING (SELECT 'I1_ObservationValidatedAndQuality' AS Section, @BatchEnd AS LastCompletedId) AS s
            ON t.Section = s.Section
        WHEN MATCHED THEN UPDATE SET LastCompletedId = s.LastCompletedId, UpdatedAt = SYSUTCDATETIME()
        WHEN NOT MATCHED THEN INSERT (Section, LastCompletedId) VALUES (s.Section, s.LastCompletedId);

        SET @Msg = CONCAT(FORMAT(SYSUTCDATETIME(),'HH:mm:ss'), ' | I1 validert+kvalitet | ',
                          FORMAT(@CurrentId,'N0'), '-', FORMAT(@BatchEnd,'N0'),
                          ' | ', FORMAT(@Rows,'N0'), ' | totalt ', FORMAT(@Total,'N0'),
                          ' | ', DATEDIFF(SECOND,@Start,SYSUTCDATETIME()), 's');
        RAISERROR(@Msg, 0, 1) WITH NOWAIT;

        SET @CurrentId = @BatchEnd + 1;
    END
END
GO

-- --- GbifId (4,7M rader, batchvis) -----------------------------------
SET NOCOUNT ON;

DECLARE @BatchSize INT = 500000;
DECLARE @MinId INT, @MaxId INT, @CurrentId INT, @BatchEnd INT;
DECLARE @Rows INT, @Total BIGINT = 0;
DECLARE @Msg NVARCHAR(400);
DECLARE @Start DATETIME2 = SYSUTCDATETIME();

SELECT @MinId = MIN(Id), @MaxId = MAX(Id) FROM dbo.Observation;

IF @MinId IS NULL
    RAISERROR('Observation er tom - ingenting aa fylle.', 0, 1) WITH NOWAIT;
ELSE
BEGIN
    SELECT @CurrentId = ISNULL((SELECT LastCompletedId FROM dbo.BackfillProgress
                                WHERE Section = 'I2_ObservationGbifId'), @MinId - 1) + 1;

    IF @CurrentId > @MaxId
        RAISERROR('I2 allerede fullfoert - hopper over.', 0, 1) WITH NOWAIT;

    WHILE @CurrentId <= @MaxId
    BEGIN
        SET @BatchEnd = @CurrentId + @BatchSize - 1;

        -- Markoeren er 20 tegn ('gbif.org/occurrence/'), og halen leses med 30
        -- tegn - stoerste observerte noekkel er 6 289 961 405, altsaa 10 siffer.
        -- PATINDEX finner foerste ikke-siffer; 'x' legges til slik at den aldri
        -- returnerer 0 naar halen er rene siffer.
        UPDATE o SET o.GbifId = x.GbifId
        FROM dbo.Observation o
        INNER JOIN dbo.ObservationDetails d ON d.Id = o.Id
        CROSS APPLY (
            SELECT TRY_CAST(LEFT(h.Hale, PATINDEX('%[^0-9]%', h.Hale + 'x') - 1) AS BIGINT) AS GbifId
            FROM (SELECT SUBSTRING(d.Notes,
                                   CHARINDEX('gbif.org/occurrence/', d.Notes) + 20,
                                   30) AS Hale) h
        ) x
        WHERE o.Id >= @CurrentId AND o.Id <= @BatchEnd
          AND o.GbifId IS NULL
          AND d.Notes LIKE '%gbif.org/occurrence/%'
          AND x.GbifId > 0
        OPTION (RECOMPILE);

        SET @Rows = @@ROWCOUNT;
        SET @Total = @Total + @Rows;

        MERGE dbo.BackfillProgress AS t
        USING (SELECT 'I2_ObservationGbifId' AS Section, @BatchEnd AS LastCompletedId) AS s
            ON t.Section = s.Section
        WHEN MATCHED THEN UPDATE SET LastCompletedId = s.LastCompletedId, UpdatedAt = SYSUTCDATETIME()
        WHEN NOT MATCHED THEN INSERT (Section, LastCompletedId) VALUES (s.Section, s.LastCompletedId);

        SET @Msg = CONCAT(FORMAT(SYSUTCDATETIME(),'HH:mm:ss'), ' | I2 gbifId | ',
                          FORMAT(@CurrentId,'N0'), '-', FORMAT(@BatchEnd,'N0'),
                          ' | ', FORMAT(@Rows,'N0'), ' | totalt ', FORMAT(@Total,'N0'),
                          ' | ', DATEDIFF(SECOND,@Start,SYSUTCDATETIME()), 's');
        RAISERROR(@Msg, 0, 1) WITH NOWAIT;

        SET @CurrentId = @BatchEnd + 1;
    END
END
GO

-- --- Statistikk og verifisering --------------------------------------
SET NOCOUNT ON;

UPDATE STATISTICS dbo.Observation WITH FULLSCAN;

-- «Det kjoerte» er ikke det samme som «det er riktig». Validated og QualityIssue
-- sammenlignes mot kildene, ikke mot vannmerkene: en rad kan vaere traversert uten
-- aa vaere fylt.
DECLARE @ValidatedMangler BIGINT, @QualityMangler BIGINT, @GbifUferdig BIT;

SELECT @ValidatedMangler = COUNT_BIG(*)
FROM dbo.Observation o
WHERE o.Validated = 0
  AND EXISTS (SELECT 1 FROM dbo.ObservationTags ot
              WHERE ot.ObservationId = o.Id AND ot.TagId = 3);

SELECT @QualityMangler = COUNT_BIG(*)
FROM dbo.Observation o
WHERE o.QualityIssue = 0
  AND EXISTS (SELECT 1 FROM dbo.ObservationTags ot
              WHERE ot.ObservationId = o.Id AND ot.TagId = 8);

-- GbifId sjekkes mot vannmerket, ikke mot kilden: en ny telling maatte lest
-- Notes for alle 61M radene paa nytt, like dyrt som hele I2-loekka. Loekka har
-- samme predikat som en slik telling, saa er den kjoert til ende, er radene fylt.
-- Vannmerket skrives etter hver batch, saa det maa ha naadd MAX(Id): ved manuell
-- kjoering kan en avbrutt batch slippe kjoeringen videre til denne sjekken.
SET @GbifUferdig = CASE
    WHEN EXISTS (SELECT 1 FROM dbo.Observation)
     AND ISNULL((SELECT LastCompletedId FROM dbo.BackfillProgress
                 WHERE Section = 'I2_ObservationGbifId'), 0)
         < (SELECT MAX(Id) FROM dbo.Observation)
    THEN 1 ELSE 0 END;

IF @ValidatedMangler > 0 OR @QualityMangler > 0 OR @GbifUferdig = 1
BEGIN
    -- Vannmerkene nullstilles slik at en ny kjoering gjoer arbeidet om igjen i
    -- stedet for aa hoppe over det.
    DELETE FROM dbo.BackfillProgress
    WHERE Section IN ('I1_ObservationValidatedAndQuality', 'I2_ObservationGbifId');

    DECLARE @Feil NVARCHAR(400) = CONCAT(
        'Backfill av eksportkolonner er ufullstendig: Validated ', @ValidatedMangler,
        ', QualityIssue ', @QualityMangler,
        ' rader mangler, GbifId-loekka ', IIF(@GbifUferdig = 1, 'ikke fullfoert', 'fullfoert'),
        '. Vannmerkene er nullstilt - kjoer migrasjonen paa nytt.');
    THROW 50000, @Feil, 1;
END

RAISERROR('Eksportkolonner verifisert.', 0, 1) WITH NOWAIT;
GO
