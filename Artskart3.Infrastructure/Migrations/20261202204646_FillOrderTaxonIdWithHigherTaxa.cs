using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Gir OrderTaxonId nærmeste høyere takson der ordenen mangler, og bygger alle tre
/// tellebufferne på nytt. Takson-bøttene endres, og skjemaversjonen er økt, så de gamle
/// bufferne brukes ikke før de er bygget om.
///
/// Dette er byggemigrasjonen (se <c>CountCacheBuildMigrationTests</c>): bare
/// indeksendringer kan ligge etter den. Områdebufferen bygges først, fordi
/// fasett-bufferen leser medlemstabellen dens.
///
/// suppressTransaction: bygget tømmer med TRUNCATE og setter inn mange millioner rader.
/// </summary>
public partial class FillOrderTaxonIdWithHigherTaxa : Migration
{
    private const string FillScript = "Artskart3.Infrastructure.Scripts.FillOrderTaxonIdWithHigherTaxa.sql";
    private const string AreaScript = "Artskart3.Infrastructure.Scripts.BuildAreaCountCache.sql";
    private const string LocationScript = "Artskart3.Infrastructure.Scripts.BuildLocationCountCache.sql";
    private const string FacetScript = "Artskart3.Infrastructure.Scripts.BuildFacetCountCache.sql";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(ReadScript(FillScript), suppressTransaction: true);

        // Egen batch: en tidligere migrasjon kan ha latt temptabeller med samme navn ligge
        // på tilkoblingen, og en batch kompileres mot dem før skriptets egen opprydding kjører.
        migrationBuilder.Sql(
            "DROP TABLE IF EXISTS #dim, #par, #obs, #vern, #vernsig, #vernbucket, #proj, #projsig, #projbucket;",
            suppressTransaction: true);

        migrationBuilder.Sql(ReadScript(AreaScript), suppressTransaction: true);
        migrationBuilder.Sql(ReadScript(LocationScript), suppressTransaction: true);
        migrationBuilder.Sql(ReadScript(FacetScript), suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Bevisst tom: verdiene er avledet fra ObservationTaxonHierarchy, og å sette dem
        // tilbake til NULL ville bare gjort tallene feil igjen.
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
