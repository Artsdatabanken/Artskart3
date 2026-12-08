using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddObservationNodeOccurrenceIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Observation_NodeId_OccurrenceId",
            table: "Observation",
            columns: new[] { "NodeId", "OccurrenceId" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "ProxyId", "HashCode", "ProcessEngineId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Observation_NodeId_OccurrenceId",
            table: "Observation");
    }
}
