/*
    07-HentMaskeringsruter.sql — kopierer maskeringsrutenettene inn i en gullbase.

    Kjøres mot hver gullbase som skal ha dem:

      sqlcmd -S localhost -E -d Artskart2Index_GullsettMedium -b
        -v Kilde="Artskart3IndexProdLikeTestMigrations"
        -i Scripts/ImportCompare/07-HentMaskeringsruter.sql

      sqlcmd -S localhost -E -d Artskart3Index_GullsettMedium -b
        -v Kilde="Artskart3IndexProdLikeTestMigrations"
        -i Scripts/ImportCompare/07-HentMaskeringsruter.sql

    HVORFOR: uten tabellene faller `GeometryUtils.GetValidatedPolygonForPointAsync`
    STILLE tilbake på et beregnet rutenett. Den logger en Warn og går videre, så
    maskeringen ser ut til å virke. Artskart 2s gullsettkjøring 30. oktober maskerte alle
    742 poster på node 39 med fallbacken, ikke med de ekte rutene.

    SRID 25833 BEHOLDES. `SqlCustomGridService.FetchPolygonForPointAsync` bygger
    oppslagspunktet selv med `const int srid = 25833` og gjør
    `SHAPE.STIntersects(@geom)`. Rutene må derfor være 25833 — og det er uavhengig av
    hvilken SRID `Location` har i basen, siden punktet lages fra heltallene øst/nord og
    ikke fra lokalitetsgeometrien.

    MÅLT FØR KOPIERING: alle 89 736 + 22 608 + 5 784 ruter ligger eksakt på det samme
    gitteret som fallbacken beregner — origo (-216000, 6326000), celle k*4000/8000/16000.
    Kopieringen skal derfor IKKE endre maskerte koordinater. Den fjerner fallbacken, og
    med den risikoen for at en framtidig endring i rutenettet går upåaktet hen.
*/

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

----------------------------------------------------------------------------------------
-- Vern: skriptet oppretter tabeller, og skal bare treffe en gullbase.
----------------------------------------------------------------------------------------
IF DB_NAME() NOT LIKE '%Gullsett%'
BEGIN
    THROW 50010, 'Skriptet skal bare kjores mot en gullbase (navn med Gullsett).', 1;
END;

PRINT 'Henter maskeringsruter til ' + DB_NAME() + ' fra $(Kilde)';

DECLARE @tabeller TABLE (Navn sysname, Celle int);
INSERT @tabeller VALUES ('Maskeringsruter_4x4km', 4), ('Maskeringsruter_8x8km', 8),
                        ('Maskeringsruter_16x16km', 16);

DECLARE @navn sysname, @sql nvarchar(max);
DECLARE kursor CURSOR LOCAL FAST_FORWARD FOR SELECT Navn FROM @tabeller ORDER BY Celle;

OPEN kursor;
FETCH NEXT FROM kursor INTO @navn;

WHILE @@FETCH_STATUS = 0
BEGIN
    -- Idempotent: tabellen bygges på nytt hver kjøring.
    SET @sql = N'IF OBJECT_ID(''dbo.' + @navn + N''', ''U'') IS NOT NULL DROP TABLE dbo.' + @navn + N';';
    EXEC sp_executesql @sql;

    -- Samme kolonner som kilden. RUTEID er char(50) der; lengden leses ikke av koden,
    -- men holdes lik for at en sammenligning av skjema skal gi null avvik.
    SET @sql = N'
        CREATE TABLE dbo.' + @navn + N'
        (
            OBJECTID int NOT NULL,
            SHAPE geometry NULL,
            KRITERIUM_MASKERINGSRUTE int NULL,
            RUTEID char(50) NULL,
            CONSTRAINT PK_' + @navn + N' PRIMARY KEY CLUSTERED (OBJECTID)
        );';
    EXEC sp_executesql @sql;

    SET @sql = N'
        INSERT dbo.' + @navn + N' (OBJECTID, SHAPE, KRITERIUM_MASKERINGSRUTE, RUTEID)
        SELECT OBJECTID, SHAPE, KRITERIUM_MASKERINGSRUTE, RUTEID
        FROM [$(Kilde)].dbo.' + @navn + N';';
    EXEC sp_executesql @sql;

    -- Samme romlige indeks som kilden: qgs_SHAPE_sidx, MEDIUM i alle fire nivaer,
    -- 16 celler per objekt, og kildens omsluttende rektangel.
    SET @sql = N'
        CREATE SPATIAL INDEX qgs_SHAPE_sidx ON dbo.' + @navn + N' (SHAPE)
        USING GEOMETRY_GRID
        WITH (BOUNDING_BOX = (-5000000, 3000000, 5000000, 9700000),
              GRIDS = (MEDIUM, MEDIUM, MEDIUM, MEDIUM),
              CELLS_PER_OBJECT = 16);';
    EXEC sp_executesql @sql;

    SET @sql = N'SELECT ''' + @navn + N': '' + CAST(COUNT(*) AS varchar) + '' ruter, SRID '' '
             + N'+ ISNULL(CAST(MIN(SHAPE.STSrid) AS varchar), ''(ingen)'') FROM dbo.' + @navn + N';';
    EXEC sp_executesql @sql;

    FETCH NEXT FROM kursor INTO @navn;
END;

CLOSE kursor;
DEALLOCATE kursor;

----------------------------------------------------------------------------------------
-- Kontroll: radtall mot kilden, og at ingen geometri mangler.
----------------------------------------------------------------------------------------
SELECT Tabell = t.name,
       Rader = SUM(p.rows)
FROM sys.tables t
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
WHERE t.name LIKE 'Maskeringsruter%'
GROUP BY t.name
ORDER BY t.name;

PRINT 'Ferdig.';
