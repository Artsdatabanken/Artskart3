using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// BYGGER IKKE LENGER NOE. FASETT-BYGGINGEN LIGGER I
/// 20261207134358_BuildFacetCountCacheWithSpecies.
///
/// Skriptet bruker FacetCountCacheSpecies, som kommer fra en senere migrasjon. Et miljø som
/// ikke har kjørt denne, ville stoppet på den manglende tabellen. Miljøer som har kjørt den,
/// merker ingen forskjell.
/// </summary>
public partial class BuildFacetCountCacheAfterListViewIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // TØMT, som byggemigrasjonene før den, og av samme grunn.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Bevisst tom. Dette er avledede data, ikke skjema.
    }
}
