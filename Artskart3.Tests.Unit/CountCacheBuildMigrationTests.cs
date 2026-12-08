using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using FluentAssertions;
using Byggemigrasjonen = Artskart3.Infrastructure.Migrations.BuildFacetCountCacheWithSpecies;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Vakt for byggemigrasjonen til tellebufferne.
///
/// HVA DEN BESKYTTER MOT
/// Byggemigrasjonen kjører Scripts/BuildAreaCountCache.sql,
/// BuildLocationCountCache.sql og BuildFacetCountCache.sql som innebygde ressurser —
/// altså skriptene slik de ser ut NÅ, ikke slik de så ut da migrasjonen ble skrevet.
/// Det går bare så lenge alle kolonnene og tabellene skriptene bruker finnes når
/// migrasjonen kjører, og det er sant bare hvis ingen senere migrasjon endrer
/// skjemaet på annen måte enn med indekser.
///
/// <c>Byggemigrasjonen</c> er et alias, så testen følger med når byggingen flyttes.
/// Fasett-byggingen har flyttet slik: 20261007134334_BuildCountCaches →
/// 20261111112446_RebuildCountCaches → 20261116143428_RebuildCountCachesWithFacets
/// (da fasett-tabellene kom bak den) → 20261125185806_BuildFacetCountCache
/// (sammenslåingen med develop) → 20261126114358_BuildFacetCountCacheAfterListViewIndex
/// (da 20261126101554_CoverListViewSearchFilters la seg bak den) →
/// 20261207134358_BuildFacetCountCacheWithSpecies (da FacetCountCacheSpecies kom inn i
/// skriptet).
///
/// DEN SISTE ER ET REINT VAKT-UTSLAG, IKKE EN REELL SKJEMAENDRING
/// CoverListViewSearchFilters gjør i praksis bare én CREATE INDEX, men er skrevet som rå
/// SQL for å velge ONLINE etter edition — og da kan ikke vakten se hva den gjør. Det er
/// riktig oppførsel av vakten: alternativet var å gjøre den i stand til å tolke SQL.
/// Flyttingen kostet ingenting, siden 20261125185806 aldri ble deployert.
///
/// DEN FJERDE FLYTTINGEN HADDE EN ANNEN ÅRSAK ENN DE TRE FØRSTE
/// Den kom av en sammenslåing med develop, som hadde flyttet SIN byggemigrasjon bak
/// 20261118095554_UpdateMdirWmsAdresses. To byggemigrasjoner havnet i samme kjede.
///
/// MERK at det riktige svaret da IKKE var å legge fasett-skriptet i develops
/// 20261118131407_RebuildCountCaches, selv om den er den nyeste byggemigrasjonen. Den
/// er alt anvendt i miljøene, og en migrasjonskropp som har en historikkrad kjører
/// aldri igjen: skriptet ville bare virket på ferske databaser. Når den nyeste
/// byggemigrasjonen tilhører en annen gren og er deployert, skal byggingen i en NY
/// migrasjon — ikke inn i hennes.
///
/// TO BYGGEMIGRASJONER ER I BRUK
/// FillOrderTaxonIdWithHigherTaxa bygger område- og lokasjonsbufferen, og aliasets
/// migrasjon fasett-bufferen. Vakten sjekker begge, hver mot skriptene den selv kjører.
/// En senere byggemigrasjon regnes ikke som en endring for en tidligere: den kjører bare
/// byggeskript.
///
/// Det gikk galt én gang alt: byggingen lå opprinnelig i 20261007134334, skriptene
/// vokste til å referere Mask, UncertainIdentification, Introduced og
/// Min/MaxRegistrationStatusId fra senere migrasjoner, og en tom database stoppet
/// midt i migreringen med «Invalid column name 'Mask'» — hvorpå ingenting etter den
/// ble anvendt. Eksisterende miljøer hadde historikkraden og merket det aldri, så
/// feilen traff bare nye miljøer og gjenoppbygde testdatabaser.
///
/// INDEKSER ER UNNTATT
/// Skriptene leser kolonner, ikke indekser, så en indeksmigrasjon kan ligge bak
/// byggemigrasjonen. Å flytte den koster et nytt bygg i hvert miljø der den alt har
/// kjørt, og det er bortkastet når ingenting den trenger er endret.
///
/// TABELLER SKRIPTENE IKKE NEVNER, ER OGSÅ UNNTATT
/// En ny tabell, eller en ny kolonne i en tabell som ikke står i koden til noe skript
/// byggemigrasjonen kjører, kan ikke stoppe den. Kommentarer teller ikke. Tas tabellen
/// senere i bruk i et skript, feiler vakten igjen.
///
/// NÅR DENNE FEILER
/// Noen har lagt til en senere migrasjon som gjør mer enn å endre indekser eller
/// tabeller skriptene ikke nevner. Rå SQL teller med, siden testen ikke kan se hva
/// den gjør. Flytt byggemigrasjonen bakerst
/// igjen — gi den et nytt tidsstempel — ikke endre denne testen. Alternativet er at
/// neste tomme database stopper på samme måte.
/// </summary>
public class CountCacheBuildMigrationTests
{
    /// <summary>De migrasjonene som er de siste til å kjøre hvert sitt byggeskript.</summary>
    private static readonly Type[] Byggemigrasjonene =
        [typeof(Artskart3.Infrastructure.Migrations.FillOrderTaxonIdWithHigherTaxa), typeof(Byggemigrasjonen)];

    [Fact]
    public void Etter_byggemigrasjonene_kommer_ingenting_skriptene_kan_merke()
    {
        var migrasjoner = typeof(Byggemigrasjonen).Assembly
            .GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Migration)) && !t.IsAbstract)
            .Select(t => new
            {
                Type = t,
                Id = t.GetCustomAttributes(typeof(MigrationAttribute), inherit: false)
                      .Cast<MigrationAttribute>()
                      .Select(a => a.Id)
                      .SingleOrDefault(),
            })
            .Where(m => m.Id is not null)
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => m.Type)
            .ToList();

        foreach (var bygg in Byggemigrasjonene)
        {
            migrasjoner.Should().Contain(bygg, "migrasjonene skal ligge i Infrastructure-assemblyet");

            var skript = Skript(bygg);
            var senere = migrasjoner
                .SkipWhile(t => t != bygg)
                .Skip(1)
                .Where(t => !Byggemigrasjonene.Contains(t));

            senere.SelectMany(m => EndringerSkripteneKanMerke(m, skript)).Should().BeEmpty(
                $"{bygg.Name} leser byggeskriptene som de ser ut nå, så alle kolonnene de " +
                "bruker må finnes når den kjører. Flytt byggingen bakerst i en ny migrasjon, " +
                "tøm den gamle, og oppdater Byggemigrasjonene.");
        }
    }

    [Fact]
    public void Vakten_leser_skriptene_til_hver_byggemigrasjon()
    {
        Skript(typeof(Artskart3.Infrastructure.Migrations.FillOrderTaxonIdWithHigherTaxa))
            .Should().Contain("AreaCountCacheLevel1").And.Contain("LocationCountCacheLevel1");
        Skript(typeof(Byggemigrasjonen)).Should().Contain("FacetCountCacheSpecies");
    }

    [Fact]
    public void Vakten_slipper_gjennom_indekser_og_tabeller_skriptene_ikke_nevner()
    {
        var skript = Skript(typeof(Byggemigrasjonen));

        EndringerSkripteneKanMerke(typeof(LagerIndeks), skript).Should().BeEmpty();
        EndringerSkripteneKanMerke(typeof(LagerTabellSkripteneIkkeNevner), skript).Should().BeEmpty();
        EndringerSkripteneKanMerke(typeof(LeggerTilKolonne), skript).Should().ContainSingle();
        EndringerSkripteneKanMerke(typeof(KjorerRaaSql), skript).Should().ContainSingle();
    }

    /// <summary>
    /// De gamle byggemigrasjonene skal bli stående tomme. Fylles én av dem igjen, er
    /// feilen over tilbake — de ligger midt i rekken, før skjemaet skriptene trenger.
    ///
    /// 20261007134334 lå før kolonnene skriptene bruker, 20261116143428 før
    /// fasett-tabellene og develops migrasjoner fra 18. november.
    ///
    /// MERK at develops 20261118131407_RebuildCountCaches med vilje IKKE står i listen.
    /// Den er ikke tom — den bygger fortsatt område- og lokasjonsbufferen, og er alt
    /// anvendt i miljøene.
    /// </summary>
    [Theory]
    [InlineData("BuildCountCaches")]
    [InlineData("RebuildCountCachesWithFacets")]
    [InlineData("BuildFacetCountCache")]
    [InlineData("BuildFacetCountCacheAfterListViewIndex")]
    public void De_gamle_byggemigrasjonene_bygger_ingenting(string navn)
    {
        var gammel = typeof(Byggemigrasjonen).Assembly
            .GetTypes()
            .Single(t => t.Name == navn);

        var migrasjon = (Migration)Activator.CreateInstance(gammel)!;

        migrasjon.UpOperations.Should().BeEmpty(
            $"{navn} ligger før skjemaet byggeskriptene trenger. Skal bufferne bygges av " +
            "en migrasjon, hører det i den nyeste byggemigrasjonen.");
    }

    /// <summary>
    /// Migrasjonene kjører på samme tilkobling, og en batch kompileres mot temptabellene som
    /// alt finnes. En temptabell med samme navn og andre kolonner, latt igjen av en tidligere
    /// migrasjon, stopper et byggeskript med «Invalid column name» før skriptets egen
    /// opprydding kjører.
    /// </summary>
    [Fact]
    public void Foer_byggeskriptene_kommer_en_egen_batch_som_sletter_temptabellene_deres()
    {
        var batcher = ((Migration)Activator.CreateInstance(typeof(Byggemigrasjonen))!).UpOperations
            .OfType<SqlOperation>()
            .Select(o => o.Sql)
            .ToList();

        var temptabeller = batcher.SelectMany(TemptabellerSomLages).ToHashSet();
        temptabeller.Should().NotBeEmpty("byggemigrasjonen kjører byggeskriptene");

        var foersteSkript = batcher.FindIndex(b => TemptabellerSomLages(b).Count > 0);
        foersteSkript.Should().BePositive("byggeskriptene må ha en oppryddingsbatch foran seg");
        TemptabellerSomSlettes(batcher[foersteSkript - 1]).Should().Contain(temptabeller);
    }

    private static HashSet<string> TemptabellerSomLages(string sql) =>
        Regex.Matches(sql, @"\b(?:INTO|CREATE\s+TABLE)\s+(#\w+)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .ToHashSet();

    private static HashSet<string> TemptabellerSomSlettes(string sql)
    {
        var drop = Regex.Match(sql, @"^\s*DROP\s+TABLE\s+IF\s+EXISTS\s+([^;]+);\s*$", RegexOptions.IgnoreCase);

        return drop.Success
            ? drop.Groups[1].Value.Split(',').Select(t => t.Trim().ToLowerInvariant()).ToHashSet()
            : [];
    }

    private static IEnumerable<string> EndringerSkripteneKanMerke(Type migrasjon, string skript) =>
        ((Migration)Activator.CreateInstance(migrasjon)!).UpOperations
            .Where(o => o is not (CreateIndexOperation or DropIndexOperation))
            .Where(o => !GjelderTabellSkripteneIkkeNevner(o, skript))
            .Select(o => $"{migrasjon.Name}: {o.GetType().Name}");

    private static bool GjelderTabellSkripteneIkkeNevner(MigrationOperation operasjon, string skript) => operasjon switch
    {
        CreateTableOperation tabell => !Nevnt(tabell.Name, skript),
        AddColumnOperation kolonne => !Nevnt(kolonne.Table, skript),
        _ => false,
    };

    private static bool Nevnt(string tabell, string skript) =>
        Regex.IsMatch(skript, $@"\b{Regex.Escape(tabell)}\b", RegexOptions.IgnoreCase);

    /// <summary>SQL-en byggemigrasjonen kjører, uten kommentarer.</summary>
    private static string Skript(Type byggemigrasjon) => UtenKommentarer(string.Join('\n',
        ((Migration)Activator.CreateInstance(byggemigrasjon)!).UpOperations
            .OfType<SqlOperation>()
            .Select(o => o.Sql)));

    private static string UtenKommentarer(string sql) =>
        Regex.Replace(Regex.Replace(sql, @"/\*.*?\*/", " ", RegexOptions.Singleline), "--[^\n]*", " ");

    private sealed class LagerIndeks : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.CreateIndex("IX_Test", "Observation", "Id");
    }

    private sealed class LagerTabellSkripteneIkkeNevner : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.CreateTable("NyTabell", table => new { Id = table.Column<int>(nullable: false) });
    }

    private sealed class LeggerTilKolonne : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.AddColumn<int>("NyKolonne", "ObservationEntityIndex", nullable: false, defaultValue: 0);
    }

    private sealed class KjorerRaaSql : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("UPDATE dbo.Observation SET HasMediaFiles = 0");
    }
}
