namespace Artskart3.Core.Application.Import;

/// <summary>
/// Det index alt vet om en post, slik hopp-over-uendret trenger det.
/// Speiler Artskart 2s <c>ObservationProcessInfo</c>.
/// </summary>
/// <param name="OccurrenceId">Nøkkelen oppslaget gjøres på.</param>
/// <param name="ProxyId">Identiteten raden har i index.</param>
/// <param name="HashCode">Hashen cachen hadde da raden ble skrevet.</param>
/// <param name="ProcessEngineId">Tolkningsversjonen som skrev raden.</param>
public sealed record ProcessedRecordInfo(
    string OccurrenceId,
    string? ProxyId,
    int HashCode,
    int ProcessEngineId);

/// <summary>
/// Oppslaget for én bunt. Immutabelt etter oppbygging.
/// </summary>
public interface IProcessedRecordLookup
{
    /// <summary>
    /// Raden index har for denne <c>occurrenceID</c>-en, eller <c>null</c>.
    ///
    /// NULL BETYR «KAN IKKE HOPPES OVER», og det dekker tre ting: posten finnes ikke i
    /// index, den har ingen <c>occurrenceID</c>, eller id-en er en dublett i noden.
    /// </summary>
    /// <param name="occurrenceId">Postens <c>occurrenceID</c> fra cachen.</param>
    ProcessedRecordInfo? Finn(string? occurrenceId);

    /// <summary>Antall poster oppslaget kjenner. Til logg.</summary>
    int Count { get; }
}

/// <summary>
/// Henter tolkningstilstanden for en bunt poster. Fase 9, speiling av Artskart 2s
/// <c>SqlObservationService.GetObservationProcessInfos</c>.
///
/// ÉN SPØRRING PER BUNT, ikke én per post. Artskart 2 gjør det samme
/// (<c>RecordsProcessor.cs:79</c>), og med bunter på 250 000 poster er alternativet
/// utelukket.
/// </summary>
public interface IProcessedRecordIndex
{
    /// <summary>
    /// Slår opp hva index har for disse postene i denne noden.
    /// </summary>
    /// <param name="nodeId">Noden. Oppslaget er alltid avgrenset til én node.</param>
    /// <param name="occurrenceIds">Postenes <c>occurrenceID</c>-er.</param>
    /// <param name="cancellationToken">Avbryter oppslaget.</param>
    Task<IProcessedRecordLookup> HentAsync(
        int nodeId,
        IReadOnlyCollection<string> occurrenceIds,
        CancellationToken cancellationToken = default);
}
