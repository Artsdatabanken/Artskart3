extern alias workers;

using System.Net;
using System.Text;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using DataSourceMirrorOptions = workers::Artskart3.Workers.DataSources.DataSourceMirrorOptions;
using RavenDataSourceSource = workers::Artskart3.Workers.DataSources.RavenDataSourceSource;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Lesingen av datakilderegisteret fra Artskart 2s RavenDB.
///
/// HVORFOR ID-OPPSLAG ER FORMEN. Id-oppslag er det eneste Raven-endepunktet vi har
/// BEVIS for virker — <c>10-FrysAnnotasjoner.ps1</c> henter GbifDataSetId den veien fra
/// samme server. Taksonomiens <c>streams/docs?startsWith=</c> er dokumentert som
/// uverifisert.
///
/// MEN STIEN ER <c>/queries</c>, IKKE <c>/docs</c>. Skriptet henter én id, og da svarer
/// <c>docs?id=</c> med dokumentet direkte. Multi-get på flere id-er er <c>/queries</c>,
/// som er den som svarer <c>Results</c>. Ruteren under svarer likt uansett adresse, så
/// den kan ikke fange en feil sti — derfor står påstanden om adressen i
/// <c>Peker_pa_den_konfigurerte_databasen</c>, og den er nå det eneste vernet mot at
/// endepunktet endres tilbake.
///
/// HULL I NUMMERERINGEN ER NORMALT. Artskart 2 slår opp id 1–999, og Raven svarer
/// <c>null</c> for de som ikke finnes. Testene her måler at de hoppes over og ikke blir
/// node 0 — en node 0 ville overskrevet en annen rad ved neste speiling.
/// </summary>
public class RavenDataSourceSourceTests
{
    private static DataSourceMirrorOptions Innstillinger(int maks = 3, int bunt = 3) => new()
    {
        BaseAddress = "http://raven.test:8181/",
        Database = "Artskart2Core",
        Collection = "SourceDataBases",
        MaxNodeId = maks,
        BatchSize = bunt
    };

    private static RavenDataSourceSource Kilde(Ruter handler, DataSourceMirrorOptions? oppsett = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://raven.test:8181/") },
            oppsett ?? Innstillinger(),
            NullLogger<RavenDataSourceSource>.Instance);

    /// <summary>
    /// RAVEN LAGRER ENUM-NAVNET, IKKE TALLET. Artskart 2 lagrer
    /// <c>RemoteDataSourceTypeEnum</c> gjennom RavenDBs klient, som serialiserer enums
    /// som strenger — basen inneholder «GbifIpt», ikke 1. Feltet var deklarert som
    /// <c>int</c>, og speilingen feilet mot en kjørende server med «The JSON value could
    /// not be converted to System.Int32».
    ///
    /// Ingen av de andre testene brukte strengformen, så ingen av dem fanget det.
    /// </summary>
    /// <summary>
    /// STANDARDEN MÅ DEKKE NODE 1010. Den har 37 389 034 observasjoner — 96 % av hele
    /// datasettet — og faller utenfor 1–999, som speilingen opprinnelig kopierte fra
    /// Artskart 2s <c>GetDataSourcesById(Enumerable.Range(1, 999))</c>. De kallene
    /// lister GbifIpt-kilder for harvest, ikke nodene importen skal kjøre.
    ///
    /// Med 999 havnet 1010 aldri i <c>DataSource</c>, og en full kjøring uten
    /// <c>Import:Nodes</c> ville hoppet over nesten alle dataene og meldt seg ferdig.
    /// Registeret ga 503 rader mot 504 forventede, og denne noden var differansen.
    /// </summary>
    [Fact]
    public void Standardtaket_dekker_node_1010()
    {
        new DataSourceMirrorOptions().MaxNodeId.Should().BeGreaterThanOrEqualTo(1010);
    }

    /// <summary>Og hele id-spennet skal faktisk slås opp, ikke bare det første.</summary>
    [Fact]
    public async Task Slar_opp_hele_spennet_opp_til_taket()
    {
        var handler = new Ruter("""{"Results":[]}""");

        await Kilde(handler, Innstillinger(maks: 1010, bunt: 500)).ReadAllAsync();

        string.Join(" ", handler.Kall).Should().Contain(
            Uri.EscapeDataString("SourceDataBases/1010"),
            "node 1010 maa vaere med i et av oppslagene");
    }

    [Fact]
    public async Task Leser_datakildetypen_som_enum_navn()
    {
        var handler = new Ruter("""
            {"Results":[{"Id":43,"RemoteDataSourceType":"GbifIpt"}]}
            """);

        var kilder = await Kilde(handler).ReadAllAsync();

        kilder.Should().ContainSingle().Which
            .RemoteDataSourceType.Should().Be(RemoteDataSourceType.GbifIpt);
    }

    /// <summary>Tallformen skal fortsatt leses, i tilfelle basen inneholder begge.</summary>
    [Fact]
    public async Task Leser_datakildetypen_som_tall_ogsa()
    {
        var handler = new Ruter("""
            {"Results":[{"Id":43,"RemoteDataSourceType":4}]}
            """);

        var kilder = await Kilde(handler).ReadAllAsync();

        kilder.Should().ContainSingle().Which
            .RemoteDataSourceType.Should().Be(RemoteDataSourceType.GbifApi);
    }

    [Fact]
    public async Task Leser_feltene_fra_dokumentet()
    {
        var handler = new Ruter("""
            {"Results":[
              {"Id":43,"Name":"Sopp","IsSensitive":true,"NonValidOccuranceIds":true,
               "ImportPropertyOverrides":"{\"CatalogNumber\":\"x\"}",
               "GbifDataSetId":"11111111-2222-3333-4444-555555555555",
               "RecordsBatchSize":5000,"UpdateFrequencyInDays":1,"RemoteDataSourceType":1}
            ]}
            """);

        var kilder = await Kilde(handler).ReadAllAsync();

        var kilde = kilder.Should().ContainSingle().Which;

        kilde.Id.Should().Be(43);
        kilde.Name.Should().Be("Sopp");
        kilde.IsSensitive.Should().BeTrue();
        kilde.NonValidOccuranceIds.Should().BeTrue();
        kilde.ImportPropertyOverrides.Should().Be("{\"CatalogNumber\":\"x\"}");
        kilde.GbifDataSetId.Should().Be(Guid.Parse("11111111-2222-3333-4444-555555555555"));
        kilde.RecordsBatchSize.Should().Be(5000);
    }

    /// <summary>
    /// Raven svarer <c>null</c> i <c>Results</c> for en id som ikke finnes. De skal
    /// hoppes over i stillhet — hull i nummereringen er normalt.
    /// </summary>
    [Fact]
    public async Task Hopper_over_id_er_som_ikke_finnes()
    {
        var handler = new Ruter("""
            {"Results":[null,{"Id":2,"Name":"To"},null]}
            """);

        var kilder = await Kilde(handler).ReadAllAsync();

        kilder.Should().ContainSingle().Which.Id.Should().Be(2);
    }

    /// <summary>
    /// EN NODE UTEN Id I KROPPEN MÅ IKKE BLI NODE 0. Da ville den overskrevet en annen
    /// rad ved neste speiling. Id-en hentes fra <c>@metadata.@id</c> i stedet.
    /// </summary>
    [Fact]
    public async Task Henter_iden_fra_nokkelen_nar_kroppen_mangler_den()
    {
        var handler = new Ruter("""
            {"Results":[{"Name":"Uten id","@metadata":{"@id":"SourceDataBases/317"}}]}
            """);

        var kilder = await Kilde(handler).ReadAllAsync();

        kilder.Should().ContainSingle().Which.Id.Should().Be(317);
    }

    [Fact]
    public async Task Hopper_over_dokument_uten_brukbar_id()
    {
        var handler = new Ruter("""
            {"Results":[{"Name":"Ingen id noe sted"}]}
            """);

        (await Kilde(handler).ReadAllAsync()).Should().BeEmpty();
    }

    /// <summary>
    /// Id-ene slås opp i bunter fordi en URL med 999 av dem er for lang. Med maks 7 og
    /// bunt 3 skal det bli tre kall: 1-3, 4-6, 7-7.
    /// </summary>
    [Fact]
    public async Task Deler_oppslaget_i_bunter()
    {
        var handler = new Ruter("""{"Results":[]}""");

        await Kilde(handler, Innstillinger(maks: 7, bunt: 3)).ReadAllAsync();

        handler.Kall.Should().HaveCount(3);
        handler.Kall[0].Should().Contain("SourceDataBases%2F1").And.Contain("SourceDataBases%2F3");
        handler.Kall[2].Should().Contain("SourceDataBases%2F7");
    }

    [Fact]
    public async Task Peker_pa_den_konfigurerte_databasen()
    {
        var handler = new Ruter("""{"Results":[]}""");

        await Kilde(handler).ReadAllAsync();

        handler.Kall[0].Should().Contain("databases/Artskart2Core/queries?id=");
    }

    [Fact]
    public async Task Feil_status_kaster_med_id_spennet()
    {
        var handler = new Ruter("nope", HttpStatusCode.Unauthorized);

        var handling = async () => await Kilde(handler).ReadAllAsync();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("401").And.Contain("1-3");
    }

    /// <summary>
    /// Et svar uten «Results» betyr at endepunktformen ikke er den vi tror. Da skal det
    /// si fra, ikke returnere tomt — tomt ville sett ut som et tomt register.
    /// </summary>
    [Fact]
    public async Task Svar_uten_results_kaster()
    {
        var handler = new Ruter("""{"NoeAnnet":[]}""");

        var handling = async () => await Kilde(handler).ReadAllAsync();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("Results");
    }

    private sealed class Ruter(string kropp, HttpStatusCode kode = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Kall { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Kall.Add(request.RequestUri!.ToString());

            return Task.FromResult(new HttpResponseMessage(kode)
            {
                Content = new StringContent(kropp, Encoding.UTF8, "application/json")
            });
        }
    }
}
