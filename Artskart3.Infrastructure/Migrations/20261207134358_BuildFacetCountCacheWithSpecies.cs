using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Bygger fasett-bufferen på nytt, nå med artsradene i FacetCountCacheSpecies. Kjører
/// Scripts/BuildFacetCountCache.sql, lest som innebygd ressurs.
///
/// Dette er byggemigrasjonen (se <c>CountCacheBuildMigrationTests</c>): bare
/// indeksendringer kan ligge etter den. Tabellen kommer fra
/// 20261207132825_AddFacetCountCacheSpecies, og områdebufferens medlemstabell, som
/// skriptet leser, fra 20261202204646_FillOrderTaxonIdWithHigherTaxa. Begge ligger foran.
///
/// suppressTransaction: bygget tømmer med TRUNCATE og setter inn mange millioner rader.
/// </summary>
public partial class BuildFacetCountCacheWithSpecies : Migration
{
    private const string FacetScript = "Artskart3.Infrastructure.Scripts.BuildFacetCountCache.sql";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // EF Core kan ikke sette DATA_COMPRESSION på en primærnøkkel. Det står her og ikke i
        // AddFacetCountCacheSpecies, fordi CountCacheBuildMigrationTests regner rå SQL etter
        // FillOrderTaxonIdWithHigherTaxa som en endring område- og lokasjonsskriptet kan merke.
        migrationBuilder.Sql(
            "ALTER TABLE dbo.FacetCountCacheSpecies REBUILD WITH (DATA_COMPRESSION = PAGE);");

        // Egen batch: en tidligere migrasjon kan ha latt temptabeller med samme navn ligge
        // på tilkoblingen, og en batch kompileres mot dem før skriptets egen opprydding kjører.
        migrationBuilder.Sql(
            "DROP TABLE IF EXISTS #dim, #par, #obs, #vern, #vernsig, #vernbucket, #proj, #projsig, #projbucket;",
            suppressTransaction: true);

        migrationBuilder.Sql(ReadScript(FacetScript), suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Bevisst tom. Dette er avledede data, ikke skjema.
    }

    private static string ReadScript(string resource)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(
                $"Fant ikke den innebygde ressursen '{resource}'. " +
                "Er EmbeddedResource-oppføringen for skriptet fjernet fra csproj-en?");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
