using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddFacetCountCache : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex");

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel0",
            columns: table => new
            {
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel0", x => x.Mask);
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel1",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel1", x => new { x.DimensionId, x.BucketId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel2",
            columns: table => new
            {
                DimensionPairId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketA = table.Column<int>(type: "int", nullable: false),
                BucketB = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel2", x => new { x.DimensionPairId, x.BucketA, x.BucketB, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheState",
            columns: table => new
            {
                Id = table.Column<byte>(type: "tinyint", nullable: false),
                SchemaVersion = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                BuiltAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                SourceRows = table.Column<long>(type: "bigint", nullable: true),
                DurationSeconds = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheState", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex",
            columns: new[] { "EntityTypeId", "EntityId", "DateTimeCollected", "ObservationId" },
            descending: new[] { false, false, true, true })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "TaxonGroupId", "CategoryId", "HiddenByAnnotation", "OrderTaxonId", "InstitutionOrgId", "BasisOfRecordId", "CoordinatePrecisionInMeters" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel0");

        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel1");

        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel2");

        migrationBuilder.DropTable(
            name: "FacetCountCacheState");

        migrationBuilder.DropIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex");

        migrationBuilder.CreateIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex",
            columns: new[] { "EntityTypeId", "EntityId", "DateTimeCollected", "ObservationId" },
            descending: new[] { false, false, true, true })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "TaxonGroupId", "CategoryId", "HiddenByAnnotation" });
    }
}
