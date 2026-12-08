/*
    Legger poster som fikk koordinaten fra kommunenavnet i dbo.ReprocessQueue, slik at
    de tolkes om med det nye navneoppslaget i GeographyService (7.12.2026):

      - et kommunenavn som treffer flere steder, gir ingen koordinat og kvalitetsflagg
      - gjeldende kommuner gaar foran historiske
      - tomt fylkesfelt treffer ikke lenger et vilkaarlig fylke

    Postene kjennes igjen paa notatet importen skriver: «Mangler koordinat - satt til
    kommunesenter basert paa navn:...». Hvilke av dem som faktisk faar et annet treff,
    kan ikke avgjoeres i SQL, saa alle legges i koeen.

    @Skriv = 0 (standard) teller bare, per node. Sett @Skriv = 1 for aa fylle koeen.
    Kan kjoeres paa nytt: poster som allerede staar i koeen, hoppes over.

    KJOERES ETTER at Workers er bygget med det nye oppslaget. Deretter import-nightly,
    som toemmer koeen og kjoerer etterarbeidet.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Skriv BIT = 0;

RAISERROR('Finner postene ...', 0, 1) WITH NOWAIT;

DROP TABLE IF EXISTS #Poster;
SELECT o.NodeId, o.ProxyId
INTO #Poster
FROM dbo.Observation o
INNER JOIN dbo.ObservationDetails d ON d.Id = o.Id
WHERE o.IsDeleted = 0
  AND o.ProxyId IS NOT NULL
  AND d.Notes LIKE N'%satt til kommunesenter basert p_ navn:%';

SELECT NodeId, COUNT(*) AS Poster FROM #Poster GROUP BY NodeId ORDER BY Poster DESC;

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
SELECT p.NodeId, p.ProxyId, N'Kommuneoppslag', SYSUTCDATETIME()
FROM #Poster p
WHERE NOT EXISTS (SELECT 1 FROM dbo.ReprocessQueue q WHERE q.NodeId = p.NodeId AND q.ProxyId = p.ProxyId);

DECLARE @Lagt INT = @@ROWCOUNT;

SELECT @Msg = CONCAT('Lagt i koeen: ', @Lagt, '. Rader i koeen naa: ',
                     (SELECT COUNT(*) FROM dbo.ReprocessQueue), '.');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;
