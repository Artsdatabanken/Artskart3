using System.Text.Json;
using Artskart3.Core.Application.Import.Annotations;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Leser annotasjonene fra et frosset snapshot på disk: <c>globale.json</c> og én
/// <c>node-&lt;nodeId&gt;.json</c> per node, med samme JSON som tjenesten svarer.
/// Snapshotet hentes separat. Fase 10, plan 4.11.
///
/// HVORFOR DISK OG IKKE TJENESTEN. Annotasjonstjenesten er levende. Artskart 2 henter
/// den under kjøringen, og Artskart 3 kunne gjort det samme — men gullsettsidene kjører
/// åtte timer fra hverandre, så en annotasjon lagt til eller slettet i mellomtiden gir et
/// avvik som ikke har noe med porten å gjøre. Snapshotet gjør målingen reproduserbar.
///
/// FILNAVNENE ER EN KONTRAKT med PowerShell-skriptet: <c>globale.json</c> og
/// <c>node-{nodeId}.json</c>, pluss <c>manifest.json</c> med hentetidspunkt. Mangler en
/// nodefil, er det ikke en feil — en node kan ha null annotasjoner, og node 194 har det i
/// fiksturen fra 4. november 2026.
///
/// LASTES ÉN GANG PER FIL OG BUFRES. Det globale settet er 5 405 annotasjoner i 17 MB
/// JSON, og det leses for hver node ellers.
/// </summary>
public sealed class FileAnnotationSource : IAnnotationSource
{
    /// <summary>
    /// Tjenesten svarer med camelCase. Serialisereren settes opp én gang; standard
    /// <c>JsonSerializerOptions</c> ville krevd attributter på hver property i DTO-en, og
    /// DTO-en skal ligne tjenestens kontrakt, ikke bære vårt serialiseringsoppsett.
    /// </summary>
    private static readonly JsonSerializerOptions Oppsett = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _katalog;
    private readonly ILogger<FileAnnotationSource> _logger;
    private readonly Dictionary<string, IReadOnlyList<AnnotationDto>> _buffer = [];
    private readonly Lock _låse = new();

    public FileAnnotationSource(string katalog, ILogger<FileAnnotationSource> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(katalog);

        _katalog = katalog;
        _logger = logger;

        if (!Directory.Exists(katalog))
        {
            throw new DirectoryNotFoundException(
                $"Annotasjonsfiksturen finnes ikke: {katalog}. "
                + "Fjern Import:AnnotationFixtureDirectory for å bruke den levende annotasjonstjenesten.");
        }

        LoggManifest();
    }

    /// <summary>
    /// Disken er rask nok til å leses synkront, og resultatet bufres. Kontrakten er
    /// asynkron fordi den andre implementasjonen går over nettet.
    /// </summary>
    public Task<IReadOnlyList<AnnotationDto>> LoadGlobalAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Les("globale.json", påkrevd: true));

    /// <summary>
    /// <paramref name="gbifDataSetId"/> brukes ikke: snapshotet er navngitt etter noden,
    /// og filnavnet er kontrakten med den som henter snapshotet.
    /// </summary>
    public Task<IReadOnlyList<AnnotationDto>> LoadForNodeAsync(
        int nodeId, Guid gbifDataSetId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Les($"node-{nodeId}.json", påkrevd: false));

    private IReadOnlyList<AnnotationDto> Les(string filnavn, bool påkrevd)
    {
        lock (_låse)
        {
            if (_buffer.TryGetValue(filnavn, out var ferdig)) return ferdig;

            var sti = Path.Combine(_katalog, filnavn);

            if (!File.Exists(sti))
            {
                if (påkrevd)
                {
                    throw new FileNotFoundException(
                        $"Annotasjonsfiksturen mangler {filnavn}. Den er obligatorisk: det "
                        + "globale settet er de filterbaserte annotasjonene, og uten dem "
                        + "maaler riggen hull A5 mindre enn det er.", sti);
                }

                // En node kan ha null annotasjoner. Node 194 har det.
                _logger.LogInformation(
                    "Annotasjonsfiksturen har ingen {Fil} — noden har ingen annotasjoner.", filnavn);

                _buffer[filnavn] = [];

                return [];
            }

            var json = File.ReadAllText(sti);
            var annotasjoner = JsonSerializer.Deserialize<List<AnnotationDto>>(json, Oppsett) ?? [];

            _logger.LogInformation(
                "Annotasjonsfikstur {Fil}: {Antall} annotasjoner.", filnavn, annotasjoner.Count);

            AdvarOmUporterteFiltre(filnavn, annotasjoner);

            _buffer[filnavn] = annotasjoner;

            return annotasjoner;
        }
    }

    /// <summary>
    /// Polygon-, marine- og terrestrialfiltrene er ikke portert, og en annotasjon som
    /// bruker dem kan ikke avgjøres riktig. Ingen i fiksturen fra 4. november gjør det,
    /// men det er et faktum om dataene og ikke om koden — så det må sjekkes ved lasting,
    /// ikke antas.
    /// </summary>
    private void AdvarOmUporterteFiltre(string filnavn, List<AnnotationDto> annotasjoner)
    {
        var antall = annotasjoner.Count(AnnotationMatcher.HarUportertFilter);

        if (antall == 0) return;

        _logger.LogWarning(
            "{Antall} annotasjoner i {Fil} bruker et filter som ikke er portert "
            + "(PolygonWkt, Marine eller Terrestrial). De kan treffe feil poster. "
            + "Se AnnotationMatcher og plan 4.11.3 hull A8.", antall, filnavn);
    }

    /// <summary>
    /// Manifestet sier når fiksturen ble hentet. Det er verdt en logglinje: en gammel
    /// fikstur mot en ny cache-kopi er en kilde til avvik ingen vil lete etter.
    /// </summary>
    private void LoggManifest()
    {
        var sti = Path.Combine(_katalog, "manifest.json");

        if (!File.Exists(sti))
        {
            _logger.LogWarning(
                "Annotasjonsfiksturen i {Katalog} har ingen manifest.json, saa det er ikke "
                + "mulig aa se naar den ble hentet.", _katalog);

            return;
        }

        using var dokument = JsonDocument.Parse(File.ReadAllText(sti));

        var hentet = dokument.RootElement.TryGetProperty("HentetUtc", out var verdi)
            ? verdi.GetString()
            : "ukjent";

        _logger.LogInformation(
            "Annotasjonsfikstur fra {Katalog}, hentet {Hentet}.", _katalog, hentet);
    }
}
