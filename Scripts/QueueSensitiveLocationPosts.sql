/*
    Legger sensitive poster med feil lokalitet i dbo.ReprocessQueue, slik at de tolkes
    om med den rettede maskeringen i ImportSensitiveSpeciesStep (7.12.2026):

      - et sensitivt funn uten koordinat faar en egen _sensitiv-lokalitet paa 0,0 i
        stedet for nodens vanlige lokalitet for funn uten koordinat
      - den sensitive noekkelen paa node 1010 bygges av punktet og ruten, ikke av
        kildens LocationID

    Postene:
      - sensitive (tagg 10) som ikke ligger paa en _sensitiv-lokalitet
      - alle sensitive paa node 1010, fordi noekkelen deres endres

    @Skriv = 0 (standard) teller bare, per node. Sett @Skriv = 1 for aa fylle koeen.
    Kan kjoeres paa nytt: poster som allerede staar i koeen, hoppes over.

    KJOERES ETTER at Workers er bygget med rettingen. Deretter import-nightly, som
    toemmer koeen og kjoerer etterarbeidet.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Skriv BIT = 0;

RAISERROR('Finner postene ...', 0, 1) WITH NOWAIT;

DROP TABLE IF EXISTS #Poster;
SELECT o.NodeId, o.ProxyId,
       CASE WHEN l.Id IS NULL OR l.LookupId NOT LIKE N'%[_]sensitiv' THEN N'vanlig lokalitet'
            ELSE N'node 1010' END AS Grunn
INTO #Poster
FROM (SELECT DISTINCT ObservationId FROM dbo.ObservationTags WHERE TagId = 10) t
INNER JOIN dbo.Observation o ON o.Id = t.ObservationId
LEFT JOIN dbo.Location l ON l.Id = o.LocationId
WHERE o.IsDeleted = 0
  AND o.ProxyId IS NOT NULL
  AND (l.Id IS NULL OR l.LookupId NOT LIKE N'%[_]sensitiv' OR o.NodeId = 1010);

SELECT NodeId, Grunn, COUNT(*) AS Poster FROM #Poster GROUP BY NodeId, Grunn ORDER BY NodeId;

DECLARE @Msg NVARCHAR(400);
SELECT @Msg = CONCAT('Poster: ', (SELECT COUNT(*) FROM #Poster),
                     '. Rader i koeen naa: ', (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

IF @Skriv = 0
BEGIN
    RAISERROR('@Skriv = 0: ingenting er endret.', 0, 1) WITH NOWAIT;
    RETURN;
END;

INSERT INTO dbo.ReprocessQueue (NodeId, ProxyId, Reason, QueuedAt)
SELECT p.NodeId, p.ProxyId, N'SensitivLokalitet', SYSUTCDATETIME()
FROM #Poster p
WHERE NOT EXISTS (SELECT 1 FROM dbo.ReprocessQueue q WHERE q.NodeId = p.NodeId AND q.ProxyId = p.ProxyId);

DECLARE @Lagt INT = @@ROWCOUNT;

SELECT @Msg = CONCAT('Lagt i koeen: ', @Lagt, '. Rader i koeen naa: ',
                     (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;
