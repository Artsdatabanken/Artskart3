using System.Text.Json;
using System.Text.Json.Serialization;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Workers.DataSources;

/// <summary>Ett datakildedokument fra Artskart 2s <c>SourceDataBases</c>-samling.</summary>
public sealed class DataSourceDocument
{
    public int Id { get; set; }

    public string? Name { get; set; }

    /// <summary>
    /// ENUM, IKKE INT. Raven lagrer verdien som enum-NAVNET — «GbifIpt», ikke 1 — fordi
    /// Artskart 2 lagrer <c>RemoteDataSourceTypeEnum</c> gjennom RavenDBs klient, som
    /// serialiserer enums som strenger. Deklarert som int feilet tolkningen med
    /// «The JSON value could not be converted to System.Int32».
    ///
    /// Konverteren tar både navn og tall, så begge formene i basen leses.
    /// A2s fem medlemmer er verifisert like våre, i samme rekkefølge.
    /// </summary>
    public RemoteDataSourceType RemoteDataSourceType { get; set; }

    public int RecordsBatchSize { get; set; }

    public int RemoteDataSourceV { get; set; }

    public string? RemoteDataSourceAdress { get; set; }

    public string? GbifIptArchiveName { get; set; }

    public string? Notes { get; set; }

    public bool IsDeleted { get; set; }

    public bool IsEditedNameOrNotes { get; set; }

    public bool NonValidOccuranceIds { get; set; }

    public string? GbifApiQuery { get; set; }

    public string? HarvestPropertyOverrides { get; set; }

    /// <summary>
    /// Feltet som MÅ bli riktig. Har en node overstyringer i Artskart 2 og vi ikke
    /// kopierer dem, tolker de to motorene feltene ulikt — og avviket ser ut som en
    /// portfeil. <c>09-LeggTilNodeIGullsett.sql</c> har en egen advarsel om det.
    /// </summary>
    public string? ImportPropertyOverrides { get; set; }

    public int UpdateFrequencyInDays { get; set; }

    public Guid GbifDataSetId { get; set; }

    public string? GbifDoi { get; set; }

    public Guid GbifPublisherId { get; set; }

    public bool IsSensitive { get; set; }
}

/// <summary>Hvor datakildene kommer fra.</summary>
public interface IDataSourceDocumentSource
{
    /// <summary>Hvor dataene kom fra, til bokføring.</summary>
    string Describe();

    /// <summary>Dokumentene registeret har, i id-rekkefølge.</summary>
    /// <param name="cancellationToken">Avbryter lesingen.</param>
    Task<IReadOnlyList<DataSourceDocument>> ReadAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Leser datakilderegisteret fra Artskart 2s RavenDB over HTTP.
///
/// HVORFOR ID-OPPSLAG OG IKKE EN SAMLINGSSPØRRING. Taksonomispeilingen bruker
/// <c>streams/docs?startsWith=</c>, men den formen er dokumentert som uverifisert — den
/// ble skrevet uten en server å prøve mot. For datakildene finnes det derimot bevis:
/// <c>Scripts/ImportCompare/10-FrysAnnotasjoner.ps1</c> henter
/// <c>docs?id=SourceDataBases/&lt;node&gt;</c> fra denne serveren og får svar. Derfor
/// slås id-ene opp direkte, i bunter.
///
/// MEN BEVISET DEKKER ÉN ID, IKKE FLERE. Skriptet henter én node per kall. Multi-get på
/// flere id-er er et annet endepunkt i Raven 3.5 — <c>/queries</c>, ikke <c>/docs</c> —
/// og det var denne forskjellen som gjorde at speilingen feilet mot en kjørende server.
/// Enhetstestene fanget det ikke: attrappen svarer <c>Results</c> uansett adresse.
///
/// 999 ID-ER, SOM I ARTSKART 2. <c>GetDataSourcesById(Enumerable.Range(1, 999))</c> er
/// hvordan Artskart 2 selv lister registeret. Hull i nummereringen er normalt — Raven
/// svarer <c>null</c> for en id som ikke finnes, og de hoppes over.
///
/// ALT RAVEN-SPESIFIKT LIGGER HER. Resten av løsningen kjenner bare
/// <see cref="IDataSourceDocumentSource"/>, så når RavenDB fjernes er det denne filen
/// som byttes ut.
/// </summary>
public sealed class RavenDataSourceSource : IDataSourceDocumentSource
{
    /// <summary>Raven svarer PascalCase, altså samme navn som propertyene.</summary>
    private static readonly JsonSerializerOptions Oppsett = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,

        // Leser enums fra navn. JsonStringEnumConverter tar tall også, så en base som
        // inneholder begge formene fungerer.
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _klient;
    private readonly DataSourceMirrorOptions _innstillinger;
    private readonly ILogger<RavenDataSourceSource> _logger;

    public RavenDataSourceSource(
        HttpClient klient,
        DataSourceMirrorOptions innstillinger,
        ILogger<RavenDataSourceSource> logger)
    {
        _klient = klient;
        _innstillinger = innstillinger;
        _logger = logger;
    }

    public string Describe() =>
        $"RavenDB {_innstillinger.BaseAddress} database {_innstillinger.Database}";

    public async Task<IReadOnlyList<DataSourceDocument>> ReadAllAsync(
        CancellationToken cancellationToken = default)
    {
        var funnet = new List<DataSourceDocument>();

        for (var fra = 1; fra <= _innstillinger.MaxNodeId; fra += _innstillinger.BatchSize)
        {
            var til = Math.Min(fra + _innstillinger.BatchSize - 1, _innstillinger.MaxNodeId);

            funnet.AddRange(await LesBunt(fra, til, cancellationToken));
        }

        _logger.LogInformation(
            "Leste {Antall} datakilder fra {Kilde} (id 1-{Maks}).",
            funnet.Count, Describe(), _innstillinger.MaxNodeId);

        return funnet;
    }

    private async Task<List<DataSourceDocument>> LesBunt(
        int fra, int til, CancellationToken cancellationToken)
    {
        var ider = string.Join('&', Enumerable.Range(fra, til - fra + 1)
            .Select(x => $"id={Uri.EscapeDataString($"{_innstillinger.Collection}/{x}")}"));

        // /queries OG IKKE /docs. I RavenDB 3.5 er `docs?id=` ETT oppslag som svarer
        // med dokumentet direkte, uten innpakning. Multi-get pa flere id-er er /queries,
        // og DEN svarer {"Results":[ ... ]}. Ba vi om 50 id-er mot /docs, tok serveren
        // den forste og svarte med et dokument uten «Results» - som er noyaktig feilen
        // riggen traff. Bekreftet mot Raven.Client.Lightweight 3.5.9, som inneholder
        // bade /docs?id= og /queries.
        var adresse = $"databases/{_innstillinger.Database}/queries?{ider}";

        using var svar = await _klient.GetAsync(adresse, cancellationToken);

        if (!svar.IsSuccessStatusCode)
        {
            var kropp = await svar.Content.ReadAsStringAsync(cancellationToken);

            throw new InvalidOperationException(
                $"RavenDB svarte {(int)svar.StatusCode} på id {fra}-{til}. Kropp: {Kort(kropp)}");
        }

        await using var strøm = await svar.Content.ReadAsStreamAsync(cancellationToken);

        using var dokument = await JsonDocument.ParseAsync(strøm, cancellationToken: cancellationToken);

        // Raven 3.5 svarer {"Results":[ … ]} på docs?id=. Hull i nummereringen kommer
        // tilbake som null-elementer, ikke som en kortere liste.
        if (!dokument.RootElement.TryGetProperty("Results", out var resultater))
        {
            throw new InvalidOperationException(
                $"RavenDB-svaret på id {fra}-{til} manglet «Results». Endepunktformen må "
                + "verifiseres mot serveren.");
        }

        var bunt = new List<DataSourceDocument>();

        foreach (var element in resultater.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;

            var kilde = element.Deserialize<DataSourceDocument>(Oppsett);

            if (kilde is null) continue;

            // IDEN KAN STÅ I KROPPEN ELLER BARE I NØKKELEN. Artskart 2s dokumenter har
            // begge, men en node uten Id i kroppen må ikke bli node 0 — den ville
            // overskrevet en annen rad.
            if (kilde.Id == 0)
            {
                kilde.Id = IdFraNøkkel(element) ?? 0;
            }

            if (kilde.Id == 0)
            {
                _logger.LogWarning("Datakilde uten brukbar id, hoppes over.");

                continue;
            }

            bunt.Add(kilde);
        }

        return bunt;
    }

    /// <summary>
    /// Id-en fra <c>@metadata.@id</c>, altså «SourceDataBases/43» → 43.
    /// </summary>
    private static int? IdFraNøkkel(JsonElement element)
    {
        if (!element.TryGetProperty("@metadata", out var metadata)) return null;
        if (!metadata.TryGetProperty("@id", out var nøkkel)) return null;

        var tekst = nøkkel.GetString();
        var skille = tekst?.LastIndexOf('/') ?? -1;

        return skille >= 0 && int.TryParse(tekst![(skille + 1)..], out var id) ? id : null;
    }

    private static string Kort(string tekst) =>
        tekst.Length <= 300 ? tekst : tekst[..300] + "…";
}
