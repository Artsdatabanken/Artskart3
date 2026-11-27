using System.Net.Http.Headers;
using System.Text.Json;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Writing;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Henter annotasjonene fra den levende tjenesten. Fase 10, plan 4.11.
///
/// ETT ENDEPUNKT, TO NIVÅER. Begge kall går til <c>annotations/forDataSet</c>, slik
/// Artskart 2 gjør det: tom <c>gbifDataSetId</c> gir det globale, filterbaserte settet,
/// og en GUID gir datasettets. <c>10-FrysAnnotasjoner.ps1</c> henter de samme to URL-ene,
/// så snapshotkilden og denne leser identisk JSON.
///
/// RUTEN KREVER TOKEN. Målt mot både <c>artskart</c> og <c>artskart2</c>:
/// <c>api/annotations/forDataSet</c> svarer 401 uten bearer, mens API-ets
/// <c>api/public-annotations/forObservation</c> er åpen. Den åpne er ingen vei rundt —
/// den svarer per funn og gir ikke det globale settet matcheren trenger.
///
/// GLOBALSETTET BUFRES, NODENES GJØR DET IKKE. Det globale er 5 405 annotasjoner i 17 MB
/// og er likt for alle noder i kjøringen; å hente det per node ville vært 39 nedlastinger
/// av samme fil. Nodesettene er små og hentes én gang hver likevel.
/// </summary>
public sealed class HttpAnnotationSource : IAnnotationSource
{
    /// <summary>Tjenesten svarer camelCase, som snapshotkilden også forholder seg til.</summary>
    private static readonly JsonSerializerOptions Oppsett = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Navnet klienten registreres under.</summary>
    public const string KlientNavn = "annotasjonstjenesten";

    private readonly IHttpClientFactory _fabrikk;
    private readonly IAnnotationTokenProvider _token;
    private readonly AnnotationServiceOptions _innstillinger;
    private readonly ILogger<HttpAnnotationSource> _logger;
    private readonly SemaphoreSlim _lås = new(1, 1);

    private IReadOnlyList<AnnotationDto>? _globale;

    public HttpAnnotationSource(
        IHttpClientFactory fabrikk,
        IAnnotationTokenProvider token,
        AnnotationServiceOptions innstillinger,
        ILogger<HttpAnnotationSource> logger)
    {
        _fabrikk = fabrikk;
        _token = token;
        _innstillinger = innstillinger;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AnnotationDto>> LoadGlobalAsync(
        CancellationToken cancellationToken = default)
    {
        if (_globale is not null) return _globale;

        await _lås.WaitAsync(cancellationToken);

        try
        {
            // En annen node kan ha hentet settet mens vi ventet.
            if (_globale is not null) return _globale;

            _globale = await HentAsync(datasett: null, "globale (filterbaserte)", cancellationToken);

            return _globale;
        }
        finally
        {
            _lås.Release();
        }
    }

    public async Task<IReadOnlyList<AnnotationDto>> LoadForNodeAsync(
        int nodeId, Guid gbifDataSetId, CancellationToken cancellationToken = default)
    {
        // EN NODE UTEN GbifDataSetId FÅR GLOBALSETTET, og det er ikke en snarvei — det er
        // hva tjenesten faktisk svarer: GetForDataset(00000000-…) er identisk med
        // GetForDataset(null), målt på node 135 med 5 405 annotasjoner i begge.
        //
        // TOM LISTE VILLE VÆRT EN ADFERDSENDRING, ikke en optimalisering. Matcheren
        // anvender _heleDatasettet UBETINGET på hver post, mens globalgrenen krever at
        // Passer() slår til, og GjelderHeleDatasettet krever ingen GbifDataSetId. En
        // ufiltrert annotasjon i globalsettet ville derfor blitt anvendt gjennom
        // datasettgrenen og ikke nødvendigvis gjennom den globale. Snapshotkilden leverer
        // settet her, så denne må gjøre det samme.
        //
        // Det bufrede settet brukes i stedet for et nytt kall: samme svar, 17 MB spart.
        if (gbifDataSetId == Guid.Empty)
        {
            _logger.LogInformation(
                "Node {Node} har ingen GbifDataSetId. Bruker det globale settet som "
                + "datasettets annotasjoner, slik tjenesten selv svarer.", nodeId);

            return await LoadGlobalAsync(cancellationToken);
        }

        return await HentAsync(gbifDataSetId, $"node {nodeId}", cancellationToken);
    }

    private async Task<IReadOnlyList<AnnotationDto>> HentAsync(
        Guid? datasett, string beskrivelse, CancellationToken cancellationToken)
    {
        // Tom verdi og utelatt parameter er ikke det samme for tjenesten: skriptet som
        // fryser settet sender «?gbifDataSetId=» for de globale, og det gjør vi også.
        var url = $"{_innstillinger.BaseUrl.TrimEnd('/')}{_innstillinger.ApiPath}"
                  + $"/annotations/forDataSet?gbifDataSetId={datasett?.ToString() ?? string.Empty}";

        using var forespørsel = new HttpRequestMessage(HttpMethod.Get, url);

        forespørsel.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", await _token.HentAsync(cancellationToken));

        using var klient = _fabrikk.CreateClient(KlientNavn);

        using var svar = await klient.SendAsync(forespørsel, cancellationToken);

        if (!svar.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Annotasjonstjenesten svarte {(int)svar.StatusCode} {svar.ReasonPhrase} for "
                + $"{beskrivelse} ({url}).");
        }

        var json = await svar.Content.ReadAsStringAsync(cancellationToken);
        var annotasjoner = JsonSerializer.Deserialize<List<AnnotationDto>>(json, Oppsett) ?? [];

        _logger.LogInformation(
            "Annotasjonstjenesten: {Antall} annotasjoner for {Beskrivelse}.",
            annotasjoner.Count, beskrivelse);

        return annotasjoner;
    }
}
