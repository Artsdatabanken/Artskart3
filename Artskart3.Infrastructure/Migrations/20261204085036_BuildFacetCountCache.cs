using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// BYGGER IKKE LENGER NOE. FASETT-BYGGINGEN LIGGER I
/// 20261126114358_BuildFacetCountCacheAfterListViewIndex.
///
/// Den kjørte Scripts/BuildFacetCountCache.sql, og var selv den fjerde plasseringen av
/// samme bygg. Nå er den flyttet en femte gang, fordi
/// 20261126101554_CoverListViewSearchFilters la seg bak den.
///
/// Den migrasjonen gjør i praksis bare én CREATE INDEX, men er skrevet som rå SQL for å
/// kunne velge ONLINE etter edition — og <c>CountCacheBuildMigrationTests</c> kan ikke
/// se hva rå SQL gjør, så den regnes som en skjemaendring. Vakten er bevisst blunt.
///
/// FLYTTINGEN VAR GRATIS
/// Denne migrasjonen ble laget 25.11 og ble aldri deployert. Ingen miljø har en
/// historikkrad for den, så ingen bygger fasett-bufferen to ganger. Det er forskjellen
/// fra develops 20261118131407_RebuildCountCaches, som ER deployert — der kunne
/// byggingen ikke legges inn, fordi EF aldri kjører en migrasjon med historikkrad igjen.
/// </summary>
public partial class BuildFacetCountCache : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // TØMT, som byggemigrasjonene før den, og av samme grunn.
        //
        // Skal fasett-bufferen bygges av en migrasjon, hører det i den nyeste
        // byggemigrasjonen — 20261126114358_BuildFacetCountCacheAfterListViewIndex.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Bevisst tom. Dette er avledede data, ikke skjema.
    }
}
