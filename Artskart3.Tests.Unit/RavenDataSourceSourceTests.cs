extern alias workers;

using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using DataSourceMirrorOptions = workers::Artskart3.Workers.DataSources.DataSourceMirrorOptions;
using RavenDataSourceSource = workers::Artskart3.Workers.DataSources.RavenDataSourceSource;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Lesingen av datakilderegisteret fra Artskart 2s RavenDB.
///
/// HVORFOR ID-OPPSLAG ER FORMEN. <c>docs?id=SourceDataBases/&lt;node&gt;</c> er det eneste
/// Raven-endepunktet vi har BEVIS for virker — <c>10-FrysAnnotasjoner.ps1</c> henter
/// GbifDataSetId den veien fra samme server. Taksonomiens
/// <c>streams/docs?startsWith=</c> er dokumentert som uverifisert.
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

        handler.Kall[0].Should().Contain("databases/Artskart2Core/docs?id=");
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
