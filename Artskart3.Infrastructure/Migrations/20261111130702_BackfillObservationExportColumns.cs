using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Fyller Validated, Blocked, QualityIssue og GbifId.
///
/// Målt på Artskart3IndexProdLikeTestMigrations (61 052 216 rader):
///
///   Validated     fra taggen 3        3 550 778 rader
///   QualityIssue  fra taggen 8        2 062 022 rader
///   Blocked       fra taggen 7            7 267 rader
///   GbifId        parset fra Notes    4 726 043 rader
///
/// De tre store kjøres batchvis med vannmerke per batch, etter mønsteret i
/// BackfillObservationEntityIndexLocationIdAndMonth — ikke det eldre i
/// BackfillObservationDenormalisedFilterColumns, der vannmerket bare skrives når
/// hele løkken er ferdig. Blocked er 7 267 rader og trenger ingen av delene.
///
/// GBIF-NØKKELEN PARSES UT AV Notes, OG DET ER DEN ENESTE KILDEN VI HAR
/// Gamle Artskart skriver lenken inn i notatfeltet ved høsting:
///
///     DarwinCoreProxyMap.cs
///     (gotGi &amp;&amp; !IsNullOrWhiteSpace(gbifId)
///         ? "http://www.gbif.org/occurrence/" + gbifId : string.Empty)
///
/// Det gir 4 726 044 rader med lenken i Notes. 4 726 043 av dem parser til et
/// positivt tall; den siste har gbifId 0, som ikke er en gyldig GBIF-nøkkel og
/// derfor utelates av «x.GbifId &gt; 0».
///
/// LENKEN STÅR IKKE ALLTID SIST I FELTET. 671 245 av radene har tekst etter
/// nøkkelen, med eller uten mellomrom foran («…/1099418438Mangler koordinat»).
/// Derfor PATINDEX på første ikke-siffer og ikke en enklere avkorting — en
/// SUBSTRING til slutten av feltet ville gitt NULL for de 671 245.
///
/// Resten av tabellen, 56,3 millioner rader, har ingen gbifId noe sted. Den
/// mangelen kan ikke rettes her; se kommentaren på Observation.GbifId.
///
/// suppressTransaction på de batchede stegene: de tar minutter, og i én
/// transaksjon ville en timeout rullet tilbake alt og migrasjonen aldri
/// konvergert. Hver batch committer for seg, så et avbrudd koster bare den
/// batchen som var i gang.
///
/// STATISTIKKOPPDATERINGEN ER PÅKREVD. Fire nye kolonner har ingen histogrammer,
/// og Validated treffer 5,8 % av tabellen — nok til at optimalisereren vil
/// planlegge mot dem hvis noe senere filtrerer på dem.
/// </summary>
public partial class BackfillObservationExportColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // --- Validated og QualityIssue (3,5M + 2,1M rader, batchvis) ---------
        migrationBuilder.Sql(@"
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
", suppressTransaction: true);

        // --- Blocked (7 267 rader, én setning) -------------------------------
        migrationBuilder.Sql(@"
SET NOCOUNT ON;

UPDATE o SET o.Blocked = 1
FROM dbo.Observation o
INNER JOIN dbo.ObservationTags ot ON ot.ObservationId = o.Id
WHERE ot.TagId = 7 AND o.Blocked = 0;
");

        // --- GbifId (4,7M rader, batchvis) -----------------------------------
        migrationBuilder.Sql(@"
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
", suppressTransaction: true);

        // --- Statistikk og verifisering --------------------------------------
        migrationBuilder.Sql(@"
SET NOCOUNT ON;

UPDATE STATISTICS dbo.Observation WITH FULLSCAN;

-- «Det kjoerte» er ikke det samme som «det er riktig». Sammenligningen gaar mot
-- kildene, ikke mot vannmerkene: en rad kan vaere traversert uten aa vaere fylt.
DECLARE @ValidatedMangler BIGINT, @QualityMangler BIGINT,
        @BlockedMangler BIGINT, @GbifMangler BIGINT;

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

SELECT @BlockedMangler = COUNT_BIG(*)
FROM dbo.Observation o
WHERE o.Blocked = 0
  AND EXISTS (SELECT 1 FROM dbo.ObservationTags ot
              WHERE ot.ObservationId = o.Id AND ot.TagId = 7);

SELECT @GbifMangler = COUNT_BIG(*)
FROM dbo.Observation o
INNER JOIN dbo.ObservationDetails d ON d.Id = o.Id
CROSS APPLY (
    SELECT TRY_CAST(LEFT(h.Hale, PATINDEX('%[^0-9]%', h.Hale + 'x') - 1) AS BIGINT) AS GbifId
    FROM (SELECT SUBSTRING(d.Notes,
                           CHARINDEX('gbif.org/occurrence/', d.Notes) + 20,
                           30) AS Hale) h
) x
WHERE o.GbifId IS NULL
  AND d.Notes LIKE '%gbif.org/occurrence/%'
  AND x.GbifId > 0;

IF @ValidatedMangler > 0 OR @QualityMangler > 0 OR @BlockedMangler > 0 OR @GbifMangler > 0
BEGIN
    -- Vannmerkene nullstilles slik at en ny kjoering gjoer arbeidet om igjen i
    -- stedet for aa hoppe over det.
    DELETE FROM dbo.BackfillProgress
    WHERE Section IN ('I1_ObservationValidatedAndQuality', 'I2_ObservationGbifId');

    DECLARE @Feil NVARCHAR(400) = CONCAT(
        'Backfill av eksportkolonner er ufullstendig: Validated ', @ValidatedMangler,
        ', QualityIssue ', @QualityMangler, ', Blocked ', @BlockedMangler,
        ', GbifId ', @GbifMangler,
        ' rader mangler. Vannmerkene er nullstilt - kjoer migrasjonen paa nytt.');
    THROW 50000, @Feil, 1;
END

RAISERROR('Eksportkolonner verifisert.', 0, 1) WITH NOWAIT;
", suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Kolonnene slippes av AddObservationExportColumns.Down. Vannmerkene må
        // bort, ellers hopper en ny Up over arbeidet mot tomme kolonner.
        migrationBuilder.Sql(@"
IF OBJECT_ID('dbo.BackfillProgress') IS NOT NULL
    DELETE FROM dbo.BackfillProgress
    WHERE Section IN ('I1_ObservationValidatedAndQuality', 'I2_ObservationGbifId');
");
    }
}
