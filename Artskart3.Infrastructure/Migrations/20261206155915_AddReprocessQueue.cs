using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddReprocessQueue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReprocessQueue",
            columns: table => new
            {
                NodeId = table.Column<int>(type: "int", nullable: false),
                ProxyId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                QueuedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ReprocessQueue", x => new { x.NodeId, x.ProxyId });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReprocessQueue");
    }
}
