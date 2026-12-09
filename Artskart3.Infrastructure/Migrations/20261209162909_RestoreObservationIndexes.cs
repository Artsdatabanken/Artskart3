using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class RestoreObservationIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Observation_BasisOfRecordId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_CategoryId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_MonthCollected",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_TaxonGroupId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_TaxonId",
            table: "Observation");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_BasisOfRecordId",
            table: "Observation",
            columns: new[] { "BasisOfRecordId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_CategoryId",
            table: "Observation",
            columns: new[] { "CategoryId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_DatasetOrgId",
            table: "Observation",
            columns: new[] { "DatasetOrgId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_InstitutionOrgId",
            table: "Observation",
            columns: new[] { "InstitutionOrgId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_MonthCollected",
            table: "Observation",
            columns: new[] { "MonthCollected", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_OccurrenceId",
            table: "Observation",
            column: "OccurrenceId")
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonGroupId",
            table: "Observation",
            columns: new[] { "TaxonGroupId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonId",
            table: "Observation",
            columns: new[] { "TaxonId", "DateTimeCollected" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Observation_BasisOfRecordId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_CategoryId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_DatasetOrgId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_InstitutionOrgId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_MonthCollected",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_OccurrenceId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_TaxonGroupId",
            table: "Observation");

        migrationBuilder.DropIndex(
            name: "IX_Observation_TaxonId",
            table: "Observation");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_BasisOfRecordId",
            table: "Observation",
            column: "BasisOfRecordId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_CategoryId",
            table: "Observation",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_MonthCollected",
            table: "Observation",
            column: "MonthCollected");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonGroupId",
            table: "Observation",
            column: "TaxonGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonId",
            table: "Observation",
            column: "TaxonId");
    }
}
