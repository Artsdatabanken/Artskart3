using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Artskart3.Core.Application.Import.Writing;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Bearer-tokenet <c>annotations/forDataSet</c> krever.
/// </summary>
public interface IAnnotationTokenProvider
{
    /// <summary>Et gyldig token, fra bufferet hvis det er friskt nok.</summary>
    /// <param name="cancellationToken">Avbryter hentingen.</param>
    Task<string> HentAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// OAuth2 client credentials mot <c>id.artsdatabanken.no</c>, som i Artskart 2.
///
/// ENDEPUNKTET OPPDAGES, IKKE HARDKODES. Artskart 2 bruker IdentityModel, som slår opp
/// <c>/.well-known/openid-configuration</c>, og <c>10-FrysAnnotasjoner.ps1</c> gjør det
/// samme. Målt 25. november 2026: utstederen svarer
/// <c>token_endpoint = https://id.artsdatabanken.no/connect/token</c> og oppgir
/// <c>client_credentials</c> blant <c>grant_types_supported</c>.
///
/// TOKENET BUFRES MED MARGIN. En importkjøring henter annotasjoner for 39 noder, og uten
/// buffer blir det 78 tokenkall. Marginen er der fordi et token som utløper mellom
/// forespørselen og tjenestens validering gir 401 midt i en kjøring — og den feilen ser
/// ut som manglende tilgang, ikke som en utløpt klokke.
/// </summary>
public sealed class AnnotationTokenProvider : IAnnotationTokenProvider
{
    /// <summary>Hentes på nytt når det er mindre enn dette igjen av levetiden.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    /// <summary>Navnet klienten registreres under.</summary>
    public const string KlientNavn = "annotasjonstoken";

    private readonly IHttpClientFactory _fabrikk;
    private readonly AnnotationServiceOptions _innstillinger;
    private readonly ILogger<AnnotationTokenProvider> _logger;
    private readonly SemaphoreSlim _lås = new(1, 1);

    private string? _token;
    private DateTimeOffset _utløper = DateTimeOffset.MinValue;
    private string? _tokenEndepunkt;

    /// <summary>
    /// FABRIKKEN OG IKKE EN FERDIG KLIENT. Denne er singleton, fordi tokenbufferet skal
    /// deles. En singleton som holder på én <c>HttpClient</c> fra fabrikken holder også
    /// handleren dens i live for alltid, og da roteres aldri DNS — en worker som står i
    /// ukesvis mister forbindelsen når utstederen flytter.
    /// </summary>
    public AnnotationTokenProvider(
        IHttpClientFactory fabrikk,
        AnnotationServiceOptions innstillinger,
        ILogger<AnnotationTokenProvider> logger)
    {
        _fabrikk = fabrikk;
        _innstillinger = innstillinger;
        _logger = logger;
    }

    public async Task<string> HentAsync(CancellationToken cancellationToken = default)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _utløper - Margin)
        {
            return _token;
        }

        await _lås.WaitAsync(cancellationToken);

        try
        {
            // En annen tråd kan ha hentet det mens vi ventet.
            if (_token is not null && DateTimeOffset.UtcNow < _utløper - Margin)
            {
                return _token;
            }

            var endepunkt = _tokenEndepunkt ??= await FinnTokenEndepunktAsync(cancellationToken);

            using var klient = _fabrikk.CreateClient(KlientNavn);

            using var svar = await klient.PostAsync(
                endepunkt,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = _innstillinger.ClientId,
                    ["client_secret"] = _innstillinger.ClientSecret,
                    ["scope"] = _innstillinger.Scope
                }),
                cancellationToken);

            // MELDINGEN MÅ SKILLE DE TO FEILENE. 400 invalid_client er feil
            // legitimasjon, 400 invalid_scope er feil scope, og begge ser like ut i en
            // logg som bare sier «400». Kroppen navngir hvilken.
            if (!svar.IsSuccessStatusCode)
            {
                var kropp = await svar.Content.ReadAsStringAsync(cancellationToken);

                throw new InvalidOperationException(
                    $"Fikk ikke token fra {endepunkt}: {(int)svar.StatusCode} {svar.ReasonPhrase}. "
                    + $"Klient {_innstillinger.ClientId}, scope {_innstillinger.Scope}. Svar: {kropp}");
            }

            var innhold = await svar.Content.ReadFromJsonAsync<Tokensvar>(cancellationToken)
                ?? throw new InvalidOperationException($"Tomt tokensvar fra {endepunkt}.");

            if (string.IsNullOrWhiteSpace(innhold.AccessToken))
            {
                throw new InvalidOperationException($"Tokensvaret fra {endepunkt} manglet access_token.");
            }

            _token = innhold.AccessToken;
            _utløper = DateTimeOffset.UtcNow.AddSeconds(innhold.ExpiresIn);

            _logger.LogInformation(
                "Hentet annotasjonstoken for klient {Klient}, gyldig i {Sekunder} s.",
                _innstillinger.ClientId, innhold.ExpiresIn);

            return _token;
        }
        finally
        {
            _lås.Release();
        }
    }

    private async Task<string> FinnTokenEndepunktAsync(CancellationToken cancellationToken)
    {
        var url = $"{_innstillinger.Authority.TrimEnd('/')}/.well-known/openid-configuration";

        using var klient = _fabrikk.CreateClient(KlientNavn);

        var oppdagelse = await klient.GetFromJsonAsync<Oppdagelse>(url, cancellationToken)
            ?? throw new InvalidOperationException($"Tomt oppdagelsesdokument fra {url}.");

        if (string.IsNullOrWhiteSpace(oppdagelse.TokenEndpoint))
        {
            throw new InvalidOperationException($"Oppdagelsesdokumentet fra {url} manglet token_endpoint.");
        }

        _logger.LogInformation("Annotasjonstoken hentes fra {Endepunkt}.", oppdagelse.TokenEndpoint);

        return oppdagelse.TokenEndpoint;
    }

    private sealed record Oppdagelse
    {
        [JsonPropertyName("token_endpoint")]
        public string? TokenEndpoint { get; init; }
    }

    private sealed record Tokensvar
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; init; }
    }
}
