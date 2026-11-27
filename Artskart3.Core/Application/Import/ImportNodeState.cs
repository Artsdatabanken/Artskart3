namespace Artskart3.Core.Application.Import;

/// <summary>
/// Det importen trenger å vite om en node før den starter, lest fra
/// <c>ImportState</c>-raden med <c>Id = nodeId</c>. Plan 4.7.1.
///
/// IKKE HELE RADEN. <c>ImportState</c> har sytten felt, og de fleste er tellinger
/// importen skriver uten å lese. Dette er de fire som styrer hva som skjer.
/// </summary>
/// <param name="NodeId">
/// Nodenummeret. Samme id som <c>DataSource.Id</c>, <c>ImportState.Id</c> og
/// <c>Observation.NodeId</c>.
/// </param>
/// <param name="UpdateMode">Hva kilden står i. Avgjør om noden kjøres i det hele tatt.</param>
/// <param name="TrackDateOfLastRecordProcessed">
/// Vannmerket for inkrementell lesing: siste <c>TrackInfoDateImported</c> importen har
/// sett. <c>null</c> betyr at noden aldri er kjørt, og da er full import eneste
/// mulighet.
///
/// DEFAULT-DATOEN ER OGSÅ «ALDRI». Artskart 2 lagrer kolonnen som <c>datetime</c> uten
/// null, så en node som aldri er kjørt står med <c>0001-01-01</c> eller
/// <c>1753-01-01</c> framfor <c>NULL</c>. <see cref="IImportStateStore"/> normaliserer
/// det til <c>null</c>, for ellers ville en slik rad gitt en inkrementell lesing med et
/// vannmerke før alle poster — altså en full lesing som rapporterer seg som
/// inkrementell.
/// </param>
/// <param name="FailCount">
/// Antall feil på rad. Hver femte deaktiverer kilden, se <see cref="ImportStateRules"/>.
/// </param>
/// <param name="DateLastProcessedFinished">
/// Da noden sist ble fullført, eller <c>null</c> om den aldri er det. Hopp-over-uendret
/// måler annotasjonenes alder mot denne.
/// </param>
public sealed record ImportNodeState(
    int NodeId,
    ImportUpdateMode UpdateMode,
    DateTime? TrackDateOfLastRecordProcessed,
    int FailCount,
    DateTime? DateLastProcessedFinished = null);
