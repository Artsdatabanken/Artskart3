namespace Artskart3.Core.Application.Import;

/// <summary>
/// Tilstanden per node, lagret i <c>ImportState</c>. Plan 4.7.1.
///
/// EN RAD PER NODE, og nøkkelen er nodenummeret selv — samme id som
/// <c>DataSource.Id</c> og <c>Observation.NodeId</c>.
///
/// DEN LESES FØR OG SKRIVES ETTER HVER NODE, aldri midt i. Vannmerket som gjør en
/// avbrutt node gjenopptakbar er et annet og finere merke (<c>ImportProgress</c>, satt
/// per publiserte runde); dette er merket som gjør neste <em>kjøring</em> inkrementell.
/// </summary>
public interface IImportStateStore
{
    /// <summary>
    /// Tilstanden for noden, eller <c>null</c> om raden ikke finnes. En manglende rad
    /// behandles som en node som aldri er kjørt.
    /// </summary>
    Task<ImportNodeState?> HentAsync(int nodeId, CancellationToken cancellationToken);

    /// <summary>
    /// Skriver utfallet av en fullført node: vannmerke, tellinger, datoer og en
    /// nullstilt feilteller. Oppretter raden om den mangler.
    /// </summary>
    Task LagreSuksessAsync(ImportNodeOutcome utfall, CancellationToken cancellationToken);

    /// <summary>
    /// Øker feiltelleren og deaktiverer kilden ved hver femte feil, etter reglene i
    /// <see cref="ImportStateRules"/>. Vannmerket røres ikke — en feilet kjøring har
    /// ikke flyttet grensen for hva som er importert.
    /// </summary>
    Task LagreFeilAsync(
        int nodeId,
        string feilmelding,
        CancellationToken cancellationToken);
}

/// <summary>
/// Det en fullført node har å fortelle <c>ImportState</c>.
/// </summary>
/// <param name="NodeId">Noden.</param>
/// <param name="Imported">Antall poster importert.</param>
/// <param name="Rejected">Antall poster avvist.</param>
/// <param name="LastTrackInfoDateImported">
/// Det nye vannmerket: høyeste <c>TrackInfoDateImported</c> kjøringen så.
///
/// <c>null</c> NÅR NODEN IKKE LESTE NOEN POSTER, og da skal vannmerket stå som det var.
/// En inkrementell kjøring uten nye poster er det normale utfallet natt etter natt, og
/// den skal ikke flytte grensen bakover.
/// </param>
/// <param name="LastRecordDateLastModified">
/// Siste postens <c>DateLastModified</c>. Artskart 2 bruker den sammen med
/// <paramref name="LastCatalogNumber"/> til gjenoppretting, og de er med for at en base
/// som senere leses av Artskart 2 skal se det den forventer.
/// </param>
/// <param name="LastCatalogNumber">Siste importerte katalognummer.</param>
/// <param name="EndretNoe">
/// Om kjøringen faktisk skrev noe. Styrer
/// <c>DateLastProcessedWithChangeInRecords</c>, som er feltet Artskart 2 bruker til å
/// se når en kilde sist leverte data — ikke bare når den sist ble forsøkt.
/// </param>
public sealed record ImportNodeOutcome(
    int NodeId,
    int Imported,
    int Rejected,
    DateTime? LastTrackInfoDateImported,
    DateTime? LastRecordDateLastModified,
    string? LastCatalogNumber,
    bool EndretNoe);
