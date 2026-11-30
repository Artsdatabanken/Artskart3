extern alias workers;

using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using DataSourceMirrorOptions = workers::Artskart3.Workers.DataSources.DataSourceMirrorOptions;
using RavenInstitutionSource = workers::Artskart3.Workers.Organizations.RavenInstitutionSource;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Lesingen av institusjonsaliasene fra Artskart 2s RavenDB.
///
/// HVORFOR ALIASENE KOMMER FRA RAVEN. De finnes ikke i noen tabell i Artskart 2s indeks
/// — de ligger som en liste på institusjonsdokumentet, <c>Institution.Aliases</c>.
///
/// HVORFOR OPPSLAG PÅ ID. <c>Institution.InstitutionCode</c> sin setter gjør
/// <c>Id = "Institutions/" + value</c>, så dokumentene heter <c>Institutions/TROM</c>.
/// Kodene har vi alt — de står på utgiverradene i vår egen base.
///
/// OG HVORFOR <c>/queries</c>: <c>docs?id=</c> er ETT oppslag som svarer med dokumentet
/// direkte. Multi-get er <c>/queries</c>, og bare den svarer <c>Results</c>. Den
/// forskjellen kostet en kveld på datakildespeilingen, så påstanden om adressen står
/// eksplisitt her.
/// </summary>
public class RavenInstitutionSourceTests
{
    private static DataSourceMirrorOptions Innstillinger(int bunt = 50) => new()
    {
        BaseAddress = "http://raven.test:8080/",
        Database = "Artskart2Core",
        BatchSize = bunt
    };

    private static RavenInstitutionSource Kilde(
        Ruter handler, DataSourceMirrorOptions? oppsett = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://raven.test:8080/") },
            oppsett ?? Innstillinger(),
            NullLogger<RavenInstitutionSource>.Instance);

    [Fact]
    public async Task Leser_aliasene_fra_dokumentet()
    {
        var handler = new Ruter("""
            {"Results":[
              {"InstitutionCode":"TROM","RId":426,"Aliases":["TSZ","TROMSO"]}
            ]}
            """);

        var institusjoner = await Kilde(handler).ReadAsync(["TROM"]);

        var institusjon = institusjoner.Should().ContainSingle().Which;

        institusjon.Code.Should().Be("TROM");
        institusjon.RId.Should().Be(426);
        institusjon.Aliases.Should().BeEquivalentTo(["TSZ", "TROMSO"]);
    }

    [Fact]
    public async Task Bruker_queries_og_den_konfigurerte_databasen()
    {
        var handler = new Ruter("""{"Results":[]}""");

        await Kilde(handler).ReadAsync(["TROM"]);

        handler.Kall[0].Should().Contain("databases/Artskart2Core/queries?id=");
    }

    /// <summary>
    /// En kode vi har en organisasjon for, men som ikke finnes i Raven, kommer tilbake
    /// som <c>null</c> i <c>Results</c>. Det er ikke en feil — institusjonen har bare
    /// ingen alias.
    /// </summary>
    [Fact]
    public async Task Hopper_over_null_elementer()
    {
        var handler = new Ruter("""
            {"Results":[null,{"InstitutionCode":"O","Aliases":["OSLO"]},null]}
            """);

        var institusjoner = await Kilde(handler).ReadAsync(["X", "O", "Y"]);

        institusjoner.Should().ContainSingle().Which.Code.Should().Be("O");
    }

    /// <summary>
    /// Mangler <c>InstitutionCode</c> i kroppen, utledes koden av dokumentnøkkelen.
    /// Samme forsikring som for datakildene, der et dokument uten id ellers ville blitt
    /// node 0.
    /// </summary>
    [Fact]
    public async Task Utleder_koden_fra_dokumentnokkelen()
    {
        var handler = new Ruter("""
            {"Results":[{"Aliases":["BRG"],"@metadata":{"@id":"Institutions/BG"}}]}
            """);

        var institusjoner = await Kilde(handler).ReadAsync(["BG"]);

        institusjoner.Should().ContainSingle().Which.Code.Should().Be("BG");
    }

    [Fact]
    public async Task Dokument_uten_aliaser_gir_tom_liste()
    {
        var handler = new Ruter("""{"Results":[{"InstitutionCode":"NTNU"}]}""");

        var institusjoner = await Kilde(handler).ReadAsync(["NTNU"]);

        institusjoner.Should().ContainSingle().Which.Aliases.Should().BeEmpty();
    }

    /// <summary>Tomme strenger i listen skal ikke bli aliaser.</summary>
    [Fact]
    public async Task Filtrerer_bort_tomme_aliaser()
    {
        var handler = new Ruter("""
            {"Results":[{"InstitutionCode":"O","Aliases":["OSLO","","  "]}]}
            """);

        var institusjoner = await Kilde(handler).ReadAsync(["O"]);

        institusjoner.Should().ContainSingle().Which.Aliases.Should().BeEquivalentTo(["OSLO"]);
    }

    /// <summary>
    /// Kodene deles i bunter, slik at 57 utgivere ikke blir én URL med 57 parametere i en
    /// base som vokser.
    /// </summary>
    [Fact]
    public async Task Deler_kodene_i_bunter()
    {
        var handler = new Ruter("""{"Results":[]}""");

        await Kilde(handler, Innstillinger(bunt: 2)).ReadAsync(["A", "B", "C", "D", "E"]);

        handler.Kall.Should().HaveCount(3);
    }

    [Fact]
    public async Task Svar_uten_results_kaster()
    {
        var handler = new Ruter("""{"NoeHeltAnnet":[]}""");

        var handling = async () => await Kilde(handler).ReadAsync(["TROM"]);

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("Results");
    }

    [Fact]
    public async Task Feil_status_kaster()
    {
        var handler = new Ruter("nei", HttpStatusCode.InternalServerError);

        var handling = async () => await Kilde(handler).ReadAsync(["TROM"]);

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("500");
    }

    private sealed class Ruter(string kropp, HttpStatusCode kode = HttpStatusCode.OK)
        : HttpMessageHandler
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
