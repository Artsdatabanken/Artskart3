using System.Text.Json;
using Artskart3.Workers.DataSources;

namespace Artskart3.Workers.Organizations;

/// <summary>Ett institusjonsdokument fra Artskart 2s <c>Institutions</c>-samling.</summary>
public sealed class InstitutionDocument
{
    /// <summary>Institusjonskoden, for eksempel «TROM».</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Artskart 2s relasjonelle id. Leses til bokføring, ikke til oppslag.</summary>
    public int RId { get; set; }

    /// <summary>Historiske koder som fortsatt står i kildedataene.</summary>
    public List<string> Aliases { get; set; } = [];
}

/// <summary>Hvor institusjonsaliasene kommer fra.</summary>
public interface IInstitutionAliasSource
{
    /// <summary>Hvor dataene kom fra, til bokføring.</summary>
    string Describe();

    /// <summary>
    /// Institusjonsdokumentene for de oppgitte kodene.
    /// </summary>
    /// <param name="koder">Institusjonskodene som skal slås opp.</param>
    /// <param name="cancellationToken">Avbryter lesingen.</param>
    Task<IReadOnlyList<InstitutionDocument>> ReadAsync(
        IReadOnlyCollection<string> koder, CancellationToken cancellationToken = default);
}

/// <summary>
/// Leser institusjonsaliasene fra Artskart 2s RavenDB.
///
/// HVORFOR RAVEN OG IKKE SQL-INDEKSEN. Aliasene finnes ikke i noen tabell i
/// Artskart 2s indeks — de ligger som en liste på institusjonsdokumentet i Raven,
/// <c>Institution.Aliases</c>. Artskart 3s <c>OrganizationAlias</c> er en speiling av
/// nettopp den listen.
///
/// DOKUMENT-ID-EN ER KODEN. <c>Institution.InstitutionCode</c> sin setter gjør
/// <c>Id = "Institutions/" + value</c>, så dokumentene heter <c>Institutions/TROM</c>.
/// Derfor slås de opp på id framfor å liste samlingen: kodene har vi alt, de står på de
/// 57 utgiverradene i vår egen base.
///
/// <c>/queries</c> OG IKKE <c>/docs</c>, av samme grunn som for datakildene:
/// <c>docs?id=</c> er ETT oppslag som svarer med dokumentet direkte, mens multi-get på
/// flere id-er er <c>/queries</c> — og bare den svarer <c>{"Results":[ … ]}</c>.
/// </summary>
public sealed class RavenInstitutionSource(
    HttpClient klient,
    DataSourceMirrorOptions innstillinger,
    ILogger<RavenInstitutionSource> logger) : IInstitutionAliasSource
{
    private const string Samling = "Institutions";

    public string Describe() =>
        $"RavenDB {innstillinger.BaseAddress} database {innstillinger.Database} ({Samling})";

    public async Task<IReadOnlyList<InstitutionDocument>> ReadAsync(
        IReadOnlyCollection<string> koder, CancellationToken cancellationToken = default)
    {
        var funnet = new List<InstitutionDocument>();

        foreach (var del in Del(koder, innstillinger.BatchSize))
        {
            funnet.AddRange(await LesBunt(del, cancellationToken));
        }

        logger.LogInformation(
            "Leste {Antall} institusjoner av {Spurt} forespurte fra {Kilde}.",
            funnet.Count, koder.Count, Describe());

        return funnet;
    }

    private async Task<List<InstitutionDocument>> LesBunt(
        List<string> koder, CancellationToken cancellationToken)
    {
        var ider = string.Join('&', koder
            .Select(x => $"id={Uri.EscapeDataString($"{Samling}/{x}")}"));

        var adresse = $"databases/{innstillinger.Database}/queries?{ider}";

        using var svar = await klient.GetAsync(adresse, cancellationToken);

        if (!svar.IsSuccessStatusCode)
        {
            var kropp = await svar.Content.ReadAsStringAsync(cancellationToken);

            throw new InvalidOperationException(
                $"RavenDB svarte {(int)svar.StatusCode} på {koder.Count} institusjoner. "
                + $"Kropp: {Kort(kropp)}");
        }

        await using var strøm = await svar.Content.ReadAsStreamAsync(cancellationToken);

        using var dokument = await JsonDocument.ParseAsync(
            strøm, cancellationToken: cancellationToken);

        if (!dokument.RootElement.TryGetProperty("Results", out var resultater))
        {
            throw new InvalidOperationException(
                "RavenDB-svaret på institusjonene manglet «Results». Endepunktformen må "
                + "verifiseres mot serveren.");
        }

        var bunt = new List<InstitutionDocument>();

        foreach (var element in resultater.EnumerateArray())
        {
            // HULL KOMMER SOM null. En kode vi har en organisasjon for, men som ikke
            // finnes i Raven, er ikke en feil — den har bare ingen alias.
            if (element.ValueKind != JsonValueKind.Object) continue;

            var kode = Tekst(element, "InstitutionCode") ?? KodeFraNøkkel(element);

            if (string.IsNullOrWhiteSpace(kode)) continue;

            bunt.Add(new InstitutionDocument
            {
                Code = kode,
                RId = element.TryGetProperty("RId", out var rid)
                      && rid.ValueKind == JsonValueKind.Number
                    ? rid.GetInt32()
                    : 0,
                Aliases = Liste(element, "Aliases")
            });
        }

        return bunt;
    }

    private static string? Tekst(JsonElement element, string navn) =>
        element.TryGetProperty(navn, out var verdi) && verdi.ValueKind == JsonValueKind.String
            ? verdi.GetString()
            : null;

    /// <summary>
    /// Koden fra dokumentnøkkelen, når <c>InstitutionCode</c> mangler i kroppen.
    ///
    /// SAMME FORSIKRING SOM FOR DATAKILDENE: id-en er <c>Institutions/TROM</c>, så koden
    /// kan alltid utledes av nøkkelen framfor å la dokumentet falle ut stille.
    /// </summary>
    private static string? KodeFraNøkkel(JsonElement element)
    {
        if (!element.TryGetProperty("@metadata", out var metadata)) return null;

        var nøkkel = Tekst(metadata, "@id");

        if (string.IsNullOrWhiteSpace(nøkkel)) return null;

        var skille = nøkkel.LastIndexOf('/');

        return skille >= 0 && skille < nøkkel.Length - 1 ? nøkkel[(skille + 1)..] : null;
    }

    private static List<string> Liste(JsonElement element, string navn)
    {
        if (!element.TryGetProperty(navn, out var verdi)
            || verdi.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. verdi.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString()!)
            .Where(x => !string.IsNullOrWhiteSpace(x))];
    }

    private static IEnumerable<List<string>> Del(IReadOnlyCollection<string> alle, int størrelse)
    {
        var buffer = new List<string>(størrelse);

        foreach (var x in alle)
        {
            buffer.Add(x);

            if (buffer.Count < størrelse) continue;

            yield return [.. buffer];
            buffer.Clear();
        }

        if (buffer.Count > 0) yield return buffer;
    }

    private static string Kort(string tekst) =>
        tekst.Length <= 300 ? tekst : tekst[..300] + " …";
}
