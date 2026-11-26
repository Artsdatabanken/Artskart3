using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddImportProgress : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ImportProgress",
            columns: table => new
            {
                NodeId = table.Column<int>(type: "int", nullable: false),
                LastCacheRowId = table.Column<int>(type: "int", nullable: false),
                Round = table.Column<int>(type: "int", nullable: false),
                Observations = table.Column<int>(type: "int", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ImportProgress", x => x.NodeId);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ImportProgress");
    }
}
