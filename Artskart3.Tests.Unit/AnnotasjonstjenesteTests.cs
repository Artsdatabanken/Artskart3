using System.Net;
using System.Text;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Infrastructure.Import;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Den levende annotasjonskilden og tokenhentingen. Fase 10, plan 4.11.
/// </summary>
public class AnnotasjonstjenesteTests
{
    private const string Oppdagelse = """
        {"issuer":"https://id.test","token_endpoint":"https://id.test/connect/token"}
        """;

    private static AnnotationServiceOptions Innstillinger() => new()
    {
        BaseUrl = "https://artskart.test",
        ApiPath = "/annotationapi/api",
        Authority = "https://id.test",
        ClientId = "ArtskartAdmin",
        ClientSecret = "hemmelig",
        Scope = "annotations_api"
    };

    private static string Token(int levetid) =>
        $$"""{"access_token":"token-{{levetid}}","expires_in":{{levetid}},"token_type":"Bearer"}""";

    private static string Annotasjoner(params int[] ider) =>
        "[" + string.Join(",", ider.Select(x => $"{{\"id\":{x}}}")) + "]";

    // --- Tokenhentingen ---------------------------------------------------

    /// <summary>
    /// Endepunktet skal komme fra oppdagelsesdokumentet. Testen lar oppdagelsen peke et
    /// annet sted enn <c>{authority}/connect/token</c>, så en hardkodet sti ville feilet.
    /// </summary>
    [Fact]
    public async Task Oppdager_token_endepunktet_i_stedet_for_a_hardkode_det()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration",
            """{"token_endpoint":"https://id.test/et/annet/sted"}""");
        handler.Svar("/et/annet/sted", Token(3600));

        var token = await Henter(handler).HentAsync();

        token.Should().Be("token-3600");
        handler.Kall.Should().ContainSingle(x => x.Contains("/et/annet/sted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Bufrer_tokenet_mellom_kall()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", Token(3600));

        var henter = Henter(handler);

        await henter.HentAsync();
        await henter.HentAsync();
        await henter.HentAsync();

        handler.Antall("/connect/token").Should().Be(1, "tokenet skal hentes én gang for 39 noder");
        handler.Antall("/.well-known/openid-configuration").Should().Be(1, "oppdagelsen skal også bufres");
    }

    /// <summary>
    /// Marginen er ett minutt. Et token med kortere levetid enn det er aldri friskt nok,
    /// så hvert kall skal hente på nytt framfor å sende et som utløper underveis.
    /// </summary>
    [Fact]
    public async Task Henter_nytt_token_nar_levetiden_er_kortere_enn_marginen()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", Token(30));

        var henter = Henter(handler);

        await henter.HentAsync();
        await henter.HentAsync();

        handler.Antall("/connect/token").Should().Be(2);
    }

    [Fact]
    public async Task Sender_client_credentials_med_scope()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", Token(3600));

        await Henter(handler).HentAsync();

        handler.SisteKropp.Should().Contain("grant_type=client_credentials")
            .And.Contain("scope=annotations_api")
            .And.Contain("client_id=ArtskartAdmin");
    }

    /// <summary>
    /// 400 fra utstederen er enten <c>invalid_client</c> eller <c>invalid_scope</c>, og de
    /// ser like ut i en logg som bare sier «400». Meldingen må bære begge opplysningene.
    /// </summary>
    [Fact]
    public async Task Feilmeldingen_navngir_klient_scope_og_svaret()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", """{"error":"invalid_scope"}""", HttpStatusCode.BadRequest);

        var handling = async () => await Henter(handler).HentAsync();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should()
                .Contain("ArtskartAdmin").And
                .Contain("annotations_api").And
                .Contain("invalid_scope");
    }

    // --- Kilden -----------------------------------------------------------

    [Fact]
    public async Task Globalsettet_hentes_med_tom_datasettid()
    {
        var handler = Tjeneste(Annotasjoner(1, 2, 3));

        var globale = await Kilde(handler).LoadGlobalAsync();

        globale.Should().HaveCount(3);
        handler.Kall.Should().Contain(x =>
            x.Contains("/annotations/forDataSet?gbifDataSetId=", StringComparison.Ordinal)
            && x.EndsWith('='));
    }

    [Fact]
    public async Task Nodens_sett_hentes_med_datasettid()
    {
        var handler = Tjeneste(Annotasjoner(7));
        var datasett = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var forNoden = await Kilde(handler).LoadForNodeAsync(135, datasett);

        forNoden.Should().HaveCount(1);
        handler.Kall.Should().Contain(x => x.Contains(datasett.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Henter_globalsettet_bare_en_gang()
    {
        var handler = Tjeneste(Annotasjoner(1, 2));
        var kilde = Kilde(handler);

        await kilde.LoadGlobalAsync();
        await kilde.LoadGlobalAsync();

        handler.Antall("/annotations/forDataSet").Should().Be(1, "settet er 17 MB og likt for alle noder");
    }

    /// <summary>
    /// En node uten <c>GbifDataSetId</c> skal få globalsettet, ikke en tom liste.
    ///
    /// DET ER IKKE EN OPTIMALISERING, MEN ADFERD. Matcheren anvender annotasjoner som
    /// gjelder hele datasettet UBETINGET på hver post, mens globalgrenen krever at
    /// filteret passer — og <c>GjelderHeleDatasettet</c> krever ingen datasettid. En tom
    /// liste her ville derfor sluppet unna annotasjoner Artskart 2 anvender.
    /// </summary>
    [Fact]
    public async Task Node_uten_datasettid_far_globalsettet_uten_et_nytt_kall()
    {
        var handler = Tjeneste(Annotasjoner(1, 2, 3, 4, 5));
        var kilde = Kilde(handler);

        var globale = await kilde.LoadGlobalAsync();
        var forNoden = await kilde.LoadForNodeAsync(135, Guid.Empty);

        forNoden.Should().HaveCount(5).And.BeEquivalentTo(globale);
        handler.Antall("/annotations/forDataSet").Should().Be(1, "det bufrede settet skal gjenbrukes");
    }

    [Fact]
    public async Task Sender_bearer_hodet()
    {
        var handler = Tjeneste(Annotasjoner(1));

        await Kilde(handler).LoadGlobalAsync();

        handler.SisteAutorisasjon.Should().Be("Bearer token-3600");
    }

    [Fact]
    public async Task Feil_status_fra_tjenesten_kaster_med_url_og_kode()
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", Token(3600));
        handler.Svar("/annotations/forDataSet", "", HttpStatusCode.Unauthorized);

        var handling = async () => await Kilde(handler).LoadGlobalAsync();

        (await handling.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("401").And.Contain("forDataSet");
    }

    // --- Innstillingene ---------------------------------------------------

    /// <summary>
    /// Uten hemmelighet skal kilden ikke registreres, og importen kjører uten
    /// annotasjoner slik den gjør i dag. Standardverdiene alene er ikke nok.
    /// </summary>
    [Fact]
    public void Er_ikke_konfigurert_uten_hemmelighet()
    {
        new AnnotationServiceOptions().ErKonfigurert.Should().BeFalse();
        Innstillinger().ErKonfigurert.Should().BeTrue();
    }

    [Fact]
    public void Standardverdiene_peker_pa_produksjon()
    {
        var standard = new AnnotationServiceOptions();

        standard.BaseUrl.Should().Be("https://artskart.artsdatabanken.no");
        standard.Authority.Should().Be("https://id.artsdatabanken.no");
        standard.ClientId.Should().Be("ArtskartAdmin");
        standard.Scope.Should().Be("annotations_api");
    }

    // --- Stillas ----------------------------------------------------------

    private static AnnotationTokenProvider Henter(Ruter handler) =>
        new(new Fabrikk(handler), Innstillinger(), NullLogger<AnnotationTokenProvider>.Instance);

    private static HttpAnnotationSource Kilde(Ruter handler) =>
        new(new Fabrikk(handler), Henter(handler), Innstillinger(),
            NullLogger<HttpAnnotationSource>.Instance);

    private static Ruter Tjeneste(string annotasjoner)
    {
        var handler = new Ruter();
        handler.Svar("/.well-known/openid-configuration", Oppdagelse);
        handler.Svar("/connect/token", Token(3600));
        handler.Svar("/annotations/forDataSet", annotasjoner);
        return handler;
    }

    /// <summary>Svarer ulikt per sti, og husker hva som ble spurt om.</summary>
    private sealed class Ruter : HttpMessageHandler
    {
        private readonly List<(string Sti, string Kropp, HttpStatusCode Kode)> _ruter = [];

        public List<string> Kall { get; } = [];

        public string? SisteKropp { get; private set; }

        public string? SisteAutorisasjon { get; private set; }

        public void Svar(string sti, string kropp, HttpStatusCode kode = HttpStatusCode.OK) =>
            _ruter.Add((sti, kropp, kode));

        public int Antall(string sti) =>
            Kall.Count(x => x.Contains(sti, StringComparison.Ordinal));

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();

            Kall.Add(url);
            SisteAutorisasjon = request.Headers.Authorization?.ToString();

            if (request.Content is not null)
            {
                SisteKropp = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            var rute = _ruter.Find(x => url.Contains(x.Sti, StringComparison.Ordinal));

            if (rute.Sti is null)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent($"Ingen rute for {url}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(rute.Kode)
            {
                Content = new StringContent(rute.Kropp, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Fabrikk(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
