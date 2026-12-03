/*
    Gir OrderTaxonId på ObservationEntityIndex nærmeste høyere takson når
    observasjonen ikke har noen orden.

    Filtre på klasse og høyere gjøres om til verdier i OrderTaxonId, og det samme gjør
    takson-bøtta i tellebufferne. Uten dette faller observasjoner som bare er bestemt
    til klasse, rekke eller rike ut av sine egne filtre. Se ObservationEntityIndex.

    Rører bare rader uten orden, og kan kjøres på nytt. Tellebufferne må bygges om
    etterpå.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Start DATETIME2 = SYSUTCDATETIME(), @Msg NVARCHAR(400);
RAISERROR('Fyller OrderTaxonId med nærmeste høyere takson der ordenen mangler...', 0, 1) WITH NOWAIT;

UPDATE idx
SET idx.OrderTaxonId = COALESCE(h.SuperorderTaxonId, h.CohortTaxonId, h.InfraclassTaxonId,
                                h.SubclassTaxonId, h.ClassTaxonId, h.SuperclassTaxonId,
                                h.SubphylumTaxonId, h.PhylumTaxonId, h.SubkingdomTaxonId,
                                h.KingdomTaxonId)
FROM dbo.ObservationEntityIndex idx
INNER JOIN dbo.ObservationTaxonHierarchy h ON h.ObservationId = idx.ObservationId
WHERE idx.OrderTaxonId IS NULL
  AND h.OrderTaxonId IS NULL
  AND COALESCE(h.SuperorderTaxonId, h.CohortTaxonId, h.InfraclassTaxonId,
               h.SubclassTaxonId, h.ClassTaxonId, h.SuperclassTaxonId,
               h.SubphylumTaxonId, h.PhylumTaxonId, h.SubkingdomTaxonId,
               h.KingdomTaxonId) IS NOT NULL;

DECLARE @Rows BIGINT = @@ROWCOUNT;
SET @Msg = CONCAT('  ', FORMAT(@Rows, 'N0'), ' rader oppdatert, ',
                  DATEDIFF(SECOND, @Start, SYSUTCDATETIME()), ' s');
RAISERROR(@Msg, 0, 1) WITH NOWAIT;

-- De oppdaterte radene ligger ellers i en åpen, ukomprimert radgruppe, og de gamle
-- versjonene som slettede. Hver skanning av indeksen leser dem da uten batch mode:
-- målt LocationCount 140 → 400 ms uansett filter.
IF EXISTS (SELECT 1 FROM sys.indexes
           WHERE name = 'IX_OEI_Columnstore' AND object_id = OBJECT_ID('dbo.ObservationEntityIndex'))
BEGIN
    SET @Start = SYSUTCDATETIME();
    RAISERROR('Komprimerer IX_OEI_Columnstore...', 0, 1) WITH NOWAIT;
    ALTER INDEX IX_OEI_Columnstore ON dbo.ObservationEntityIndex
        REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
    SET @Msg = CONCAT('  ', DATEDIFF(SECOND, @Start, SYSUTCDATETIME()), ' s');
    RAISERROR(@Msg, 0, 1) WITH NOWAIT;
END
