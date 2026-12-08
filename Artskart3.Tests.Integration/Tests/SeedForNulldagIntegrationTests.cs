using Artskart3.Infrastructure.Migrations;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Tag = Artskart3.Core.Domain.Enums.Tag;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// SQL-en i migrasjonen <c>SeedReferenceData</c>, kjørt mot ekte SQL Server.
///
/// HVORFOR DEN IKKE BARE LESER FIXTURE-BASEN. Fixturen bygger skjemaet med
/// <c>EnsureCreatedAsync()</c>, altså fra MODELLEN — den kjører aldri migrasjonene. En
/// grønn suite sier derfor ingenting om <c>migrationBuilder.Sql</c>-innholdet, og
/// seed-radene finnes ikke der. Testen henter SQL-en fra migrasjonen selv
/// (<c>Migration.UpOperations</c>) og kjører den.
///
/// HVORFOR DET MÅ TESTES. De tre tabellene er harde stopp for nulldagsimporten:
/// <c>ProsessEngineHistory</c> tom får <c>HentProsessmotorId</c> til å kaste,
/// <c>Tag</c> tom gir fremmednøkkelbrudd som velter hele runden, og
/// <c>MediaFileType</c> tom feller enhver node med bilder.
///
/// OG <c>ObservationQualityType</c> TOM FELLER HELE NODER, men bare noen av dem:
/// <c>Observation.ObservationQualityTypeId</c> er NULLBAR, så en node der ingen post har
/// en kvalitetsverdi går gjennom. Derfor ble den ikke oppdaget før node 8 og 22 i
/// nulldagskjøringen feilet med fremmednøkkelbrudd mot den — etter at 21 noder hadde
/// gått fint. Den slags halvt synlige mangel er nettopp det denne testen skal fange.
///
/// OG <c>Category</c> TOM FELLER INGENTING I DET HELE TATT. Det er den verste av dem:
/// importen melder suksess, og hver post får bare <c>CategoryId = NULL</c>. Den levde
/// gjennom tre nulldagskjøringer og 20 millioner poster.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class SeedForNulldagIntegrationTests
{
    private readonly DatabaseFixture _db;

    public SeedForNulldagIntegrationTests(DatabaseFixture db) => _db = db;

    /// <summary>SQL-setningene migrasjonen faktisk kjører, i rekkefølge.</summary>
    private static List<string> Seedsetninger() =>
        [.. new SeedReferenceData().UpOperations
            .OfType<SqlOperation>()
            .Select(x => x.Sql)];

    /// <summary>
    /// Kjører seeden i en transaksjon som rulles tilbake, og leser radene tilbake.
    /// </summary>
    /// <param name="ganger">
    /// Antall ganger seeden kjøres. To ganger måler at den er idempotent — migrasjonen
    /// kjøres mot baser som alt har radene fra Artskart 2.
    /// </param>
    private async Task<Dictionary<string, List<(int Id, string? Tekst)>>> Kjør(int ganger = 1)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        var setninger = Seedsetninger();

        setninger.Should().HaveCount(10, "migrasjonen seeder ti tabeller med rå SQL");

        for (var i = 0; i < ganger; i++)
        {
            foreach (var sql in setninger)
            {
                await using var kommando = new SqlCommand(sql, tilkobling, transaksjon);
                await kommando.ExecuteNonQueryAsync();
            }
        }

        var svar = new Dictionary<string, List<(int, string?)>>
        {
            ["ProsessEngineHistory"] = await Les(
                "SELECT Id, Name FROM dbo.ProsessEngineHistory ORDER BY Id;", tilkobling, transaksjon),
            ["Tag"] = await Les(
                "SELECT Id, Name FROM dbo.Tag ORDER BY Id;", tilkobling, transaksjon),
            ["Behavior"] = await Les(
                "SELECT Id, Name FROM dbo.Behavior ORDER BY Id;", tilkobling, transaksjon),
            ["MediaFileType"] = await Les(
                "SELECT Id, MimeType FROM dbo.MediaFileType ORDER BY Id;", tilkobling, transaksjon),
            ["ObservationQualityType"] = await Les(
                "SELECT Id, Value FROM dbo.ObservationQualityType ORDER BY Id;",
                tilkobling, transaksjon),
            ["CategoryType"] = await Les(
                "SELECT Id, Name FROM dbo.CategoryType ORDER BY Id;", tilkobling, transaksjon),
            // Koden og ikke navnet: det er Code EfCategoryLookup slår opp med.
            ["Category"] = await Les(
                "SELECT Id, Code FROM dbo.Category ORDER BY Id;", tilkobling, transaksjon)
        };

        await transaksjon.RollbackAsync();

        return svar;
    }

    private static async Task<List<(int Id, string? Tekst)>> Les(
        string sql, SqlConnection tilkobling, SqlTransaction transaksjon)
    {
        await using var kommando = new SqlCommand(sql, tilkobling, transaksjon);
        await using var leser = await kommando.ExecuteReaderAsync();

        var rader = new List<(int, string?)>();

        while (await leser.ReadAsync())
        {
            rader.Add((leser.GetInt32(0), leser.IsDBNull(1) ? null : leser.GetString(1)));
        }

        return rader;
    }

    /// <summary>
    /// <c>MAX(Id)</c> skal bli 4: det er verdien begge gullbasene har på hver eneste
    /// observasjon, så en annen verdi ville gjort kolonnen til et paritetsavvik.
    /// </summary>
    [Fact]
    public async Task Prosessmotoren_far_artskart_2s_fem_rader()
    {
        var rader = (await Kjør())["ProsessEngineHistory"];

        rader.Should().HaveCount(5);
        rader.Max(x => x.Id).Should().Be(4);
        rader.Should().Contain(x => x.Tekst == "Added intepretation of datum on lat lon coordinates");
    }

    /// <summary>
    /// TAGGENE MÅ STEMME MED ENUMEN, ikke bare finnes. Importen skriver
    /// <c>(int)Tag.QualityIssue</c> inn i <c>ObservationTags.TagId</c>, så en manglende
    /// rad gir fremmednøkkelbrudd, og en rad med feil navn gir en tagg som betyr noe annet
    /// enn koden tror.
    ///
    /// Skrevet mot enumen og ikke mot en liste her, slik at en ny <c>Tag</c>-verdi uten
    /// tilsvarende seed feiler her i stedet for på nulldagen.
    /// </summary>
    [Fact]
    public async Task Taggene_dekker_hele_enumen_med_samme_navn()
    {
        var rader = (await Kjør())["Tag"];

        foreach (var tagg in Enum.GetValues<Tag>())
        {
            rader.Should().Contain(
                x => x.Id == (int)tagg && x.Tekst == tagg.ToString(),
                $"Tag.{tagg} = {(int)tagg} må finnes i tabellen med samme navn");
        }
    }

    [Fact]
    public async Task Mediefiltypene_dekker_bilde_og_lyd()
    {
        var rader = (await Kjør())["MediaFileType"];

        rader.Should().Contain(x => x.Id == 1 && x.Tekst == "image/jpeg");
        rader.Should().Contain(x => x.Id == 2 && x.Tekst == "audio/mp3");
    }

    /// <summary>
    /// DE TRE KVALITETSVERDIENE. Fremmednøkkelen fra <c>Observation</c> er nullbar, så en
    /// node uten kvalitetsverdier går gjennom uansett — og det var nettopp derfor
    /// mangelen levde til node 8 og 22 i nulldagskjøringen, etter 21 noder som gikk fint.
    /// Verdiene er hentet ordrett fra den produksjonslike basen.
    /// </summary>
    /// <summary>
    /// ATFERDENE. Uten dem ble all atferd «unrecognised», med feil og QualityIssue-tagg,
    /// og artsregler som krever hekking slo aldri inn. Id-ene er Artskart 2s, og
    /// <c>SensitiveBehavior</c> sammenlikner med dem.
    /// </summary>
    [Fact]
    public async Task Atferdene_dekker_de_seks_fra_artskart_2()
    {
        var rader = (await Kjør())["Behavior"];

        rader.Should().BeEquivalentTo(new (int, string?)[]
        {
            (1, "moving"), (2, "feeding"), (3, "dead"), (4, "stationary"),
            (6, "reproductive"), (7, "possiblereproductive")
        });
    }

    [Fact]
    public async Task Kvalitetsverdiene_dekker_de_tre_fra_artskart_2()
    {
        var rader = (await Kjør())["ObservationQualityType"];

        rader.Should().HaveCount(3);
        rader.Should().Contain(x => x.Id == 1 && x.Tekst == "Good Quality");
        rader.Should().Contain(x => x.Id == 2 && x.Tekst == "Quality Issue");
        rader.Should().Contain(x => x.Id == 3 && x.Tekst == "Quality Issue - Hidden");
    }

    /// <summary>
    /// DE FEMTEN KATEGORIENE, OG DEN STILLE VARIANTEN AV MANGELEN.
    ///
    /// <c>Observation.CategoryId</c> er nullbar, og <c>ImportStatusForRegionStep</c> gjør
    /// <c>observation.CategoryId = FinnKategori(...)?.Id</c>. Med tom tabell returnerer
    /// hver gren null, og importen melder suksess — ingen avvisning, ingen feilet node.
    /// Alle de 20 millioner postene fra nulldagskjøringen fikk CategoryId = NULL, og det
    /// eneste sporet var én logglinje per kjøring: «Lastet 0 kategorier».
    ///
    /// SKREVET MOT KODENE OG IKKE BARE ANTALLET. <c>EfCategoryLookup</c> slår opp med
    /// <c>Code</c>, og <c>ImportStatusForRegionStep</c> navngir <c>NE</c> og <c>NR</c>
    /// direkte i koden. Mangler én av dem, faller regelen tilbake på null uten å si noe.
    /// </summary>
    [Fact]
    public async Task Kategoriene_dekker_de_femten_fra_artskart_2()
    {
        var svar = await Kjør();

        svar["CategoryType"].Should().HaveCount(2);
        svar["CategoryType"].Should().Contain(x => x.Id == 1 && x.Tekst == "Rødliste");
        svar["CategoryType"].Should().Contain(x => x.Id == 2 && x.Tekst == "Fremmedart");

        var kategorier = svar["Category"];

        kategorier.Should().HaveCount(15, "EfCategoryLookup er dokumentert med 15 rader");

        // Id 1 er NE: ImportStatusForRegionStep bruker den som fallback for «ikke
        // vurdert», og kommentaren der sier uttrykkelig «Id 1 i Category».
        kategorier.Should().Contain(x => x.Id == 1 && x.Tekst == "NE");

        // NR må finnes for at regelen «NR slår uegnet rødliste» skal kunne treffe.
        kategorier.Should().Contain(x => x.Tekst == "NR");

        kategorier.Select(x => x.Tekst).Should().BeEquivalentTo(
            ["NE", "NA", "NR", "NK", "LO", "PH", "HI", "SE",
             "LC", "DD", "NT", "VU", "EN", "CR", "RE"]);
    }

    /// <summary>
    /// Migrasjonen kjøres mot alle miljøer, også baser som alt har radene. To kjøringer
    /// skal gi samme antall — uten <c>NOT EXISTS</c>-vakten ville andre kjøring brutt
    /// primærnøkkelen.
    /// </summary>
    [Fact]
    public async Task Er_idempotent()
    {
        var svar = await Kjør(ganger: 2);

        svar["ProsessEngineHistory"].Should().HaveCount(5);
        svar["Tag"].Should().HaveCount(Enum.GetValues<Tag>().Length);
        svar["MediaFileType"].Should().HaveCount(2);
        svar["ObservationQualityType"].Should().HaveCount(3);
        svar["CategoryType"].Should().HaveCount(2);
        svar["Category"].Should().HaveCount(15);
    }
}
