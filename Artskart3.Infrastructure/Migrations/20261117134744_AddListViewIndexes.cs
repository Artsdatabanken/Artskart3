using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Dekkende indekser for listevisningen — én for området, én filtrert på bilder.
///
/// ONLINE = ON BARE DER DEN FINNES
/// Kallene var opprinnelig <c>migrationBuilder.CreateIndex(...)</c> med
/// <c>.Annotation("SqlServer:Online", true)</c>. Det er Enterprise-funksjonalitet, og
/// på Standard stoppet migreringen med «Online index operations can only be performed
/// in Enterprise edition of SQL Server» (feil 1712). Hele kjeden sto da fast, så alt
/// etter denne ble ikke anvendt.
///
/// Derfor rå SQL med samme edition-sjekk som 20261111112235_PageCompressIndexes
/// bruker: EngineEdition 3 (Enterprise), 5 (Azure SQL Database) og 8 (Azure SQL
/// Managed Instance) får ONLINE = ON, alle andre bygger offline. Offline tar en
/// Sch-M-lås på tabellen så lenge byggingen varer, men alternativet var at migreringen
/// ikke kunne kjøre i det hele tatt på en Standard-instans — og Developer Edition
/// rapporterer seg som Standard (EngineEdition 2).
///
/// MERK at indeksene opprettes med DROP_EXISTING IKKE er brukt, og at CREATE derfor
/// feiler hvis en indeks med samme navn finnes fra før. Det er med vilje: finnes den,
/// er den laget utenfor migreringshistorikken — typisk av Scripts/BackfillAll.sql — og
/// da skal den slippes bevisst framfor å bli overskrevet i det stille, siden
/// definisjonen her er den som gjelder videre.
/// </summary>
public partial class AddListViewIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            SET NOCOUNT ON;

            DECLARE @online NVARCHAR(100) =
                CASE WHEN CAST(SERVERPROPERTY('EngineEdition') AS int) IN (3, 5, 8)
                     THEN N', ONLINE = ON' ELSE N'' END;

            DECLARE @sql NVARCHAR(MAX);

            SET @sql = N'
                CREATE NONCLUSTERED INDEX [IX_OEI_AreaListView]
                ON [ObservationEntityIndex] ([EntityTypeId], [EntityId], [DateTimeCollected] DESC, [ObservationId] DESC)
                INCLUDE ([TaxonGroupId], [CategoryId], [HiddenByAnnotation])
                WITH (DATA_COMPRESSION = PAGE' + @online + N');';
            EXEC sp_executesql @sql;

            SET @sql = N'
                CREATE NONCLUSTERED INDEX [IX_OEI_MediaListView]
                ON [ObservationEntityIndex] ([EntityTypeId], [EntityId], [DateTimeCollected] DESC, [ObservationId] DESC)
                INCLUDE ([CategoryId], [TaxonGroupId], [HiddenByAnnotation])
                WHERE [HasMediaFiles] = 1
                WITH (DATA_COMPRESSION = PAGE' + @online + N');';
            EXEC sp_executesql @sql;
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex");

        migrationBuilder.DropIndex(
            name: "IX_OEI_MediaListView",
            table: "ObservationEntityIndex");
    }
}
