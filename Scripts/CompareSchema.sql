-- ============================================================================
-- CompareSchema — sammenligner skjemaet i to databaser på samme instans.
--
-- HVORFOR DET FINNES. Migrasjonskjeden skal erstattes av én ny baseline, og
-- spørsmålet «lager den nye baselinen nøyaktig samme skjema?» kan ikke besvares
-- ved å lese 81 filer. Dette skriptet svarer på det, og det kan kjøres på nytt
-- hver gang baselinen endres.
--
-- HVA DET SAMMENLIGNER: tabeller, kolonner (type, lengde, presisjon,
-- nullbarhet, identity, beregnet uttrykk, default), indekser (type, unikhet,
-- filter, nøkkelkolonner, inkluderte kolonner) og fremmednøkler med
-- slettehandling.
--
-- HVA DET IKKE SAMMENLIGNER: data, statistikk, brukere, filgrupper og
-- komprimering. Og `ONLINE = ON` er en BYGGEOPSJON, ikke en egenskap ved
-- indeksen — den vises ikke i katalogen og kan derfor ikke avvike her.
--
-- KJØRING
--
--     sqlcmd -S localhost -E -b -I
--       -v Base1="Artskart3SkjemaRef" -v Base2="Artskart3SkjemaNy"
--       -i Scripts\CompareSchema.sql
--
-- -b gjør at skriptet setter eksitkode ved avvik, så en pipeline ser det.
--
-- KOLLASJON. Katalognavn er `sysname`, altså Latin1_General_CI_AS_KS_WS, mens
-- databasen her er Danish_Norwegian_CI_AS. Uten COLLATE DATABASE_DEFAULT på hver
-- konkatenering feiler skriptet med «Cannot resolve collation conflict» (Msg 451)
-- — og det er en feil man bruker en halvtime på å forstå.
-- ============================================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF '$(Base1)' = '' OR '$(Base2)' = ''
BEGIN
    RAISERROR('Base1 og Base2 maa settes med -v.', 16, 1);
    SET NOEXEC ON;
END

DECLARE @b1 sysname = '$(Base1)';
DECLARE @b2 sysname = '$(Base2)';

IF DB_ID(@b1) IS NULL OR DB_ID(@b2) IS NULL
BEGIN
    RAISERROR('En av basene finnes ikke paa denne instansen.', 16, 1);
    SET NOEXEC ON;
END

CREATE TABLE #avtrykk (Base tinyint NOT NULL, Slag varchar(10) NOT NULL, Verdi nvarchar(1000) NOT NULL);

-- Samme spørring kjøres mot begge basene. Den bygges som tekst fordi
-- databasenavnet ikke kan parameteriseres i en tredelt referanse.
DECLARE @mal nvarchar(max) = N'
INSERT INTO #avtrykk (Base, Slag, Verdi)
SELECT @base, ''TABELL'',
       (s.name + N''.'' + t.name) COLLATE DATABASE_DEFAULT
FROM {db}.sys.tables t
JOIN {db}.sys.schemas s ON s.schema_id = t.schema_id
WHERE t.is_ms_shipped = 0 AND t.name <> N''__EFMigrationsHistory'';

INSERT INTO #avtrykk (Base, Slag, Verdi)
SELECT @base, ''KOLONNE'',
       (t.name + N''.'' + c.name + N''|'' + ty.name
        + N''|len='' + CAST(c.max_length AS nvarchar(10))
        + N''|pre='' + CAST(c.precision AS nvarchar(10))
        + N''|sca='' + CAST(c.scale AS nvarchar(10))
        + N''|null='' + CAST(c.is_nullable AS nvarchar(1))
        + N''|ident='' + CAST(c.is_identity AS nvarchar(1))
        + N''|calc='' + ISNULL(cc.definition, N'''')
        + N''|def='' + ISNULL(dc.definition, N'''')) COLLATE DATABASE_DEFAULT
FROM {db}.sys.columns c
JOIN {db}.sys.tables t ON t.object_id = c.object_id
JOIN {db}.sys.types ty ON ty.user_type_id = c.user_type_id
LEFT JOIN {db}.sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
LEFT JOIN {db}.sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
WHERE t.is_ms_shipped = 0 AND t.name <> N''__EFMigrationsHistory'';

INSERT INTO #avtrykk (Base, Slag, Verdi)
SELECT @base, ''INDEKS'',
       (t.name + N''|'' + i.name + N''|'' + i.type_desc
        + N''|uniq='' + CAST(i.is_unique AS nvarchar(1))
        + N''|filter='' + ISNULL(i.filter_definition, N'''')
        + N''|nokkel='' + ISNULL(STUFF((
              SELECT N'','' + c2.name + CASE WHEN ic2.is_descending_key = 1 THEN N'' DESC'' ELSE N'''' END
              FROM {db}.sys.index_columns ic2
              JOIN {db}.sys.columns c2 ON c2.object_id = ic2.object_id AND c2.column_id = ic2.column_id
              WHERE ic2.object_id = i.object_id AND ic2.index_id = i.index_id AND ic2.is_included_column = 0
              ORDER BY ic2.key_ordinal
              FOR XML PATH(''''), TYPE).value(''.'', ''nvarchar(max)''), 1, 1, N''''), N'''')
        + N''|inkl='' + ISNULL(STUFF((
              SELECT N'','' + c3.name
              FROM {db}.sys.index_columns ic3
              JOIN {db}.sys.columns c3 ON c3.object_id = ic3.object_id AND c3.column_id = ic3.column_id
              WHERE ic3.object_id = i.object_id AND ic3.index_id = i.index_id AND ic3.is_included_column = 1
              ORDER BY c3.name
              FOR XML PATH(''''), TYPE).value(''.'', ''nvarchar(max)''), 1, 1, N''''), N'''')
       ) COLLATE DATABASE_DEFAULT
FROM {db}.sys.indexes i
JOIN {db}.sys.tables t ON t.object_id = i.object_id
WHERE t.is_ms_shipped = 0 AND i.name IS NOT NULL AND t.name <> N''__EFMigrationsHistory'';

INSERT INTO #avtrykk (Base, Slag, Verdi)
SELECT @base, ''FK'',
       (fk.name + N''|'' + tp.name + N''->'' + tr.name
        + N''|slett='' + fk.delete_referential_action_desc
        + N''|oppd='' + fk.update_referential_action_desc
        + N''|kol='' + ISNULL(STUFF((
              SELECT N'','' + cp.name + N''>'' + cr.name
              FROM {db}.sys.foreign_key_columns fkc
              JOIN {db}.sys.columns cp ON cp.object_id = fkc.parent_object_id AND cp.column_id = fkc.parent_column_id
              JOIN {db}.sys.columns cr ON cr.object_id = fkc.referenced_object_id AND cr.column_id = fkc.referenced_column_id
              WHERE fkc.constraint_object_id = fk.object_id
              ORDER BY fkc.constraint_column_id
              FOR XML PATH(''''), TYPE).value(''.'', ''nvarchar(max)''), 1, 1, N''''), N'''')
       ) COLLATE DATABASE_DEFAULT
FROM {db}.sys.foreign_keys fk
JOIN {db}.sys.tables tp ON tp.object_id = fk.parent_object_id
JOIN {db}.sys.tables tr ON tr.object_id = fk.referenced_object_id;';

DECLARE @sql nvarchar(max);

SET @sql = REPLACE(@mal, N'{db}', QUOTENAME(@b1));
EXEC sp_executesql @sql, N'@base tinyint', @base = 1;

SET @sql = REPLACE(@mal, N'{db}', QUOTENAME(@b2));
EXEC sp_executesql @sql, N'@base tinyint', @base = 2;

-- --- Rapport ---------------------------------------------------------------

-- PRINT tåler ikke subspørringer, bare skalaruttrykk.
DECLARE @n1 int = (SELECT COUNT(*) FROM #avtrykk WHERE Base = 1);
DECLARE @n2 int = (SELECT COUNT(*) FROM #avtrykk WHERE Base = 2);

PRINT 'Objekter: ' + @b1 + ' = ' + CAST(@n1 AS varchar)
    + ', ' + @b2 + ' = ' + CAST(@n2 AS varchar);

SELECT Retning = 'BARE I ' + @b1, Slag, Verdi
FROM (SELECT Slag, Verdi FROM #avtrykk WHERE Base = 1
      EXCEPT
      SELECT Slag, Verdi FROM #avtrykk WHERE Base = 2) x
ORDER BY Slag, Verdi;

SELECT Retning = 'BARE I ' + @b2, Slag, Verdi
FROM (SELECT Slag, Verdi FROM #avtrykk WHERE Base = 2
      EXCEPT
      SELECT Slag, Verdi FROM #avtrykk WHERE Base = 1) x
ORDER BY Slag, Verdi;

-- PARENTESENE ER NØDVENDIGE. EXCEPT og UNION ALL har samme presedens og
-- evalueres venstre til høyre, så uten dem blir uttrykket
-- ((A EXCEPT B) UNION ALL C) EXCEPT D — altså et helt annet sett.
DECLARE @avvik int = (
    SELECT COUNT(*) FROM (
        (SELECT Slag, Verdi FROM #avtrykk WHERE Base = 1
         EXCEPT
         SELECT Slag, Verdi FROM #avtrykk WHERE Base = 2)
        UNION ALL
        (SELECT Slag, Verdi FROM #avtrykk WHERE Base = 2
         EXCEPT
         SELECT Slag, Verdi FROM #avtrykk WHERE Base = 1)) y);

IF @avvik = 0
BEGIN
    PRINT 'LIKE: ingen forskjell i tabeller, kolonner, indekser eller fremmednokler.';
END
ELSE
BEGIN
    -- HEVER FEIL. Et skjemaavvik skal ikke kunne gli gjennom en pipeline som
    -- «noen linjer i loggen».
    RAISERROR('%d skjemaavvik mellom basene.', 16, 1, @avvik);
END

SET NOEXEC OFF;
