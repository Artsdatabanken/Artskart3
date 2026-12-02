using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Fire kolonner på Observation som bare eksporten bruker: Validated, Blocked,
/// QualityIssue og GbifId.
///
/// INGEN INDEKSER, OG DET ER MED VILJE
/// De fire eksisterende taggkolonnene (ChangedByAnnotation, Sensitive,
/// UncertainIdentification, Introduced) fikk filtrerte indekser fordi de er
/// FILTRE i listevisningen, og fordi de er sjeldne nok til at en filtrert indeks
/// dekker nesten ingenting. Ingen av de fire her er et filter — de leses én gang
/// per rad i en eksport som uansett skanner tabellen i Id-rekkefølge. En indeks
/// ville kostet diskplass og importtid uten å bli brukt.
///
/// Validated og QualityIssue ville dessuten vært dårlige kandidater: 3 550 778 og
/// 2 062 022 rader av 61M er 5,8 % og 3,4 %, og en filtrert indeks over så stor
/// del av tabellen betaler seg ikke.
///
/// Å LEGGE TIL KOLONNER PÅ Observation TAR MINUTTER, IKKE MILLISEKUNDER
/// Det burde vært en metadataoperasjon fra og med SQL Server 2012, men er det
/// ikke på denne tabellen. Tre uavhengige målinger i prosjektet sier det samme:
///
///   AddObservationDenormalisedFilterColumns      ~8 min for tre kolonner, 61M rader
///   AddObservationIdentificationAndOriginColumns ~6 min PER kolonne, 61M rader
///   AddRegistrationStatusToLocationCountCache    2 tinyint på 73,7M PAGE-
///       komprimerte rader gikk forbi 8 min, og avbruddet kostet 14 min rollback
///
/// Regn med 20-30 minutter for denne, og vær klar over at migrationBuilder.AddColumn
/// ikke kan kjøre utenfor migrasjonstransaksjonen — bare migrationBuilder.Sql tar
/// suppressTransaction. Skjemalåsene på Observation holdes altså så lenge ALTER-ene
/// varer. Det er levelig fordi ArtskartDbContextFactory setter kommandotimeout til
/// 6 timer; se AddObservationAnnotationAndSensitiveColumns for mønsteret som slipper
/// unna transaksjonen om det trengs på nytt.
///
/// Utfyllingen skjer i BackfillObservationExportColumns.
/// </summary>
public partial class AddObservationExportColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Blocked",
            table: "Observation",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<long>(
            name: "GbifId",
            table: "Observation",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "QualityIssue",
            table: "Observation",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "Validated",
            table: "Observation",
            type: "bit",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Blocked",
            table: "Observation");

        migrationBuilder.DropColumn(
            name: "GbifId",
            table: "Observation");

        migrationBuilder.DropColumn(
            name: "QualityIssue",
            table: "Observation");

        migrationBuilder.DropColumn(
            name: "Validated",
            table: "Observation");
    }
}
