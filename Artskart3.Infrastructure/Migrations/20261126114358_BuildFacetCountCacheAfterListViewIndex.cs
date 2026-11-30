using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Førstegangsbygget av fasett-bufferen — kjører Scripts/BuildFacetCountCache.sql,
/// lest som innebygd ressurs.
///
/// FEMTE FLYTTING AV SAMME BYGG
/// 20261007134334_BuildCountCaches → 20261111112446_RebuildCountCaches →
/// 20261116143428_RebuildCountCachesWithFacets →
/// 20261117151539_RebuildCountCachesAfterTaxonRanks →
/// 20261125185806_BuildFacetCountCache → hit.
///
/// Denne gangen var det 20261126101554_CoverListViewSearchFilters som la seg bak. Den
/// gjør i praksis bare én CREATE INDEX, men den er skrevet som rå SQL for å kunne velge
/// ONLINE etter edition — og <c>CountCacheBuildMigrationTests</c> kan ikke se hva rå SQL
/// gjør, så den regnes som en skjemaendring. Vakten er bevisst blunt, og dens egen
/// dokumentasjon sier at byggemigrasjonen skal flyttes framfor at testen mykes opp.
///
/// FLYTTINGEN KOSTET INGENTING DENNE GANGEN
/// 20261125185806 ble laget samme dag og er ikke deployert noe sted. Ingen miljø har en
/// historikkrad for den, så ingen bygger fasett-bufferen to ganger. Det er forskjellen
/// fra situasjonen der develops 20261118131407_RebuildCountCaches sto bakerst: DEN var
/// deployert, og derfor kunne byggingen ikke legges inn i den.
///
/// OMRÅDE- OG LOKASJONSBUFFEREN BYGGES IKKE HER
/// De eies av develops 20261118131407_RebuildCountCaches, som er anvendt i miljøene.
/// Denne bygger bare det den migrasjonen ikke bygger.
///
/// REKKEFØLGEN ER ET KRAV
/// Skriptet slår opp flerverdi-bøttene (dimensjon 12 geografi, 13 prosjekt) i
/// AreaCountCacheBucketMember, som områdebufferen eier, og stopper med en tydelig feil
/// hvis den er tom. Fasett-tabellene kommer fra 20261116135633_AddFacetCountCacheTables.
/// Begge ligger foran denne.
///
/// KJØRETID: under fire minutter, målt 23.10.2026 over 134 705 341 indeksrader. Krever
/// hevet CommandTimeout (6 timer i ArtskartDbContextFactory).
///
/// AVBRUDD ER TRYGT. Skriptet setter Status = 'Building' før det tømmer og bygger, så en
/// avbrutt kjøring etterlater en ikke-klar buffer og fasett-tallene aggregeres som før.
///
/// suppressTransaction: skriptet tømmer med TRUNCATE og setter inn mange millioner rader.
/// Alt i én transaksjon ville sprengt loggen. MERK at TRUNCATE krever ALTER-rettighet.
/// </summary>
public partial class BuildFacetCountCacheAfterListViewIndex : Migration
{
    private const string FacetScript = "Artskart3.Infrastructure.Scripts.BuildFacetCountCache.sql";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReadScript(FacetScript), suppressTransaction: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Bevisst tom. Dette er avledede data, ikke skjema. Å tømme bufferen ved en
        // nedmigrering ville bare gjort fasett-tallene tregere — tabellene slippes av
        // 20261116135633_AddFacetCountCacheTables, som opprettet dem.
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
