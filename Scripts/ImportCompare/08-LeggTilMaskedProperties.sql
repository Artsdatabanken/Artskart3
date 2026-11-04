/*
    Legger MaskedProperties-kolonnen pa SensitiveObservationData i et gullsett.

    HVORFOR IKKE MIGRASJONEN: gullsettbasene har ingen __EFMigrationsHistory --
    de er kopier av et ferdig skjema, ikke migrerte baser -- sa
    `dotnet ef database update` har ingenting a bygge pa der. Basene som har
    historikk (Artskart3Index, *ProdLike, *ProdLikeTestMigrations,
    ImportWriteTest) far kolonnen fra migrasjonen
    20261103185212_AddMaskedPropertiesToSensitiveObservationData.

    Kolonnen ma vaere pa plass for maskeringssteget kobles inn i importkjeden:
    uten den kan ikke de tommede feltene lagres, og maskeringen blir
    irreversibel.

    Kjores per base:
      sqlcmd -S localhost -E -d Artskart3Index_GullsettMedium ^
        -i Scripts\ImportCompare\08-LeggTilMaskedProperties.sql

    Idempotent. Gjor ingenting om kolonnen finnes.
*/

SET NOCOUNT ON;

IF DB_NAME() NOT LIKE '%Gullsett%'
BEGIN
    RAISERROR(N'Dette skriptet er for gullsettbasene. Andre baser far kolonnen fra EF-migrasjonen. Avbryter.', 16, 1);
    SET NOEXEC ON;
END

IF OBJECT_ID('dbo.SensitiveObservationData', 'U') IS NULL
BEGIN
    RAISERROR(N'Tabellen dbo.SensitiveObservationData finnes ikke i %s. Avbryter.', 16, 1, @@SERVERNAME);
    SET NOEXEC ON;
END

IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.SensitiveObservationData')
      AND name = 'MaskedProperties')
BEGIN
    ALTER TABLE dbo.SensitiveObservationData
        ADD MaskedProperties nvarchar(max) NULL;

    PRINT N'MaskedProperties lagt til i ' + DB_NAME() + N'.';
END
ELSE
BEGIN
    PRINT N'MaskedProperties finnes allerede i ' + DB_NAME() + N'. Ingen endring.';
END

SET NOEXEC OFF;
