using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddExportColumnsAndFilterUsage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Cancelled",
            table: "SlowQueryLog",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "FilterTypes",
            table: "SlowQueryLog",
            type: "varchar(400)",
            unicode: false,
            maxLength: 400,
            nullable: true);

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

        migrationBuilder.CreateTable(
            name: "FilterUsage",
            columns: table => new
            {
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                FilterTypes = table.Column<string>(type: "varchar(400)", unicode: false, maxLength: 400, nullable: false),
                AppliedCount = table.Column<int>(type: "int", nullable: false),
                UsedCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FilterUsage", x => new { x.Day, x.FilterTypes });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FilterUsage");

        migrationBuilder.DropColumn(
            name: "Cancelled",
            table: "SlowQueryLog");

        migrationBuilder.DropColumn(
            name: "FilterTypes",
            table: "SlowQueryLog");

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
