/*
    Fyller ChangedByAnnotation, Sensitive, UncertainIdentification, Introduced og
    HiddenByAnnotation, foerst paa Observation fra taggene (9, 10, 2, 1, 7), saa paa
    ObservationEntityIndex fra Observation.

    Importen satte ikke disse kolonnene foer 6.12.2026, verken paa Observation eller i
    indeksen, saa alle poster importen har skrevet, staar med 0. Filtrene i
    SearchRepository leser dem fra indeksen og gir feil svar for de postene.

    Kjoeres for haand, uten omsluttende transaksjon. Bare rader der minst ett flagg
    avviker, oppdateres. En ny kjoering finner derfor ingenting aa gjoere.

    ETTERPAA: kjoer columnstore-vedlikeholdet (DatabaseMaintenanceJob, REORGANIZE) og
    bygg tellebufferne paa nytt. Oppdaterte rader ligger i delta store til da, og
    bufferne er bygget fra de gamle verdiene.
*/
SET NOCOUNT ON;

DECLARE @BatchSize INT = 500000;
DECLARE @MinId INT, @MaxId INT, @CurrentId INT, @BatchEnd INT;
DECLARE @Rows INT, @Total BIGINT = 0, @Poster INT, @TotaltPoster BIGINT = 0;
DECLARE @Msg NVARCHAR(400);

SELECT @MinId = MIN(Id), @MaxId = MAX(Id) FROM dbo.Observation;

IF @MinId IS NULL
    RAISERROR('Observation er tom - ingenting aa fylle.', 0, 1) WITH NOWAIT;
ELSE
BEGIN
    SET @CurrentId = @MinId;

    WHILE @CurrentId <= @MaxId
    BEGIN
        SET @BatchEnd = @CurrentId + @BatchSize - 1;

        UPDATE o
        SET o.ChangedByAnnotation = f.ChangedByAnnotation,
            o.Sensitive = f.Sensitive,
            o.UncertainIdentification = f.UncertainIdentification,
            o.Introduced = f.Introduced,
            o.HiddenByAnnotation = f.HiddenByAnnotation
        FROM dbo.Observation o
        CROSS APPLY (SELECT
            CAST(MAX(CASE WHEN t.TagId = 9 THEN 1 ELSE 0 END) AS BIT) AS ChangedByAnnotation,
            CAST(MAX(CASE WHEN t.TagId = 10 THEN 1 ELSE 0 END) AS BIT) AS Sensitive,
            CAST(MAX(CASE WHEN t.TagId = 2 THEN 1 ELSE 0 END) AS BIT) AS UncertainIdentification,
            CAST(MAX(CASE WHEN t.TagId = 1 THEN 1 ELSE 0 END) AS BIT) AS Introduced,
            CAST(MAX(CASE WHEN t.TagId = 7 THEN 1 ELSE 0 END) AS BIT) AS HiddenByAnnotation
            FROM (SELECT 0 AS TagId UNION ALL
                  SELECT x.TagId FROM dbo.ObservationTags x WHERE x.ObservationId = o.Id) t) f
        WHERE o.Id BETWEEN @CurrentId AND @BatchEnd
          AND (o.ChangedByAnnotation <> f.ChangedByAnnotation
               OR o.Sensitive <> f.Sensitive
               OR o.UncertainIdentification <> f.UncertainIdentification
               OR o.Introduced <> f.Introduced
               OR o.HiddenByAnnotation <> f.HiddenByAnnotation);

        SET @Poster = @@ROWCOUNT;
        SET @TotaltPoster += @Poster;

        UPDATE i
        SET i.ChangedByAnnotation = o.ChangedByAnnotation,
            i.Sensitive = o.Sensitive,
            i.UncertainIdentification = o.UncertainIdentification,
            i.Introduced = o.Introduced,
            i.HiddenByAnnotation = o.HiddenByAnnotation
        FROM dbo.ObservationEntityIndex i
        INNER JOIN dbo.Observation o ON o.Id = i.ObservationId
        WHERE i.ObservationId BETWEEN @CurrentId AND @BatchEnd
          AND (i.ChangedByAnnotation <> o.ChangedByAnnotation
               OR i.Sensitive <> o.Sensitive
               OR i.UncertainIdentification <> o.UncertainIdentification
               OR i.Introduced <> o.Introduced
               OR i.HiddenByAnnotation <> o.HiddenByAnnotation);

        SET @Rows = @@ROWCOUNT;
        SET @Total += @Rows;

        SET @Msg = CONCAT('Id ', @CurrentId, '-', @BatchEnd, ': ', @Poster, ' poster, ', @Rows, ' indeksrader. Totalt ', @TotaltPoster, ' poster, ', @Total, ' indeksrader');
        RAISERROR(@Msg, 0, 1) WITH NOWAIT;

        SET @CurrentId = @BatchEnd + 1;
    END;

    SET @Msg = CONCAT('Ferdig: ', @TotaltPoster, ' poster og ', @Total, ' indeksrader oppdatert.');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END;
