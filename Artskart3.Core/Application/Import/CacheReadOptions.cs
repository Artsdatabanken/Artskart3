namespace Artskart3.Core.Application.Import;

/// <summary>
/// Hva som skal leses fra én cache-node.
/// </summary>
public class CacheReadOptions
{
    /// <summary>Hvilke poster som skal med. Standard er alle, som i normal import.</summary>
    public CacheEntityStatus EntityStatus { get; set; } = CacheEntityStatus.All;

    /// <summary>
    /// Vannmerke for inkrementell lesing: bare poster med
    /// <c>TrackInfoDateImported</c> strengt større enn denne tas med. <c>null</c>
    /// leser hele noden.
    ///
    /// Satt vannmerke endrer også rekkefølgen — se <c>CacheRecordReader</c>.
    /// </summary>
    public DateTime? ChangedAfter { get; set; }

    /// <summary>
    /// Øvre grense for antall poster. Brukes av gullsettene i paritetsriggen, der
    /// node 1010 er begrenset til 200 000 poster. <c>null</c> betyr ingen grense.
    /// </summary>
    public int? MaxRecords { get; set; }

    /// <summary>
    /// Gjenopptakelsespunkt: bare poster med en cache-rad-<c>Id</c> strengt større enn
    /// denne leses. <c>0</c> leser noden fra begynnelsen.
    ///
    /// LESEREN PAGINERER PÅ NØKKEL, så dette er ikke et hopp over en offset - det er
    /// den samme grensen hver batch allerede bruker, bare satt fra utsiden. En node som
    /// ble avbrutt etter runde 12 fortsetter der runde 12 sluttet.
    ///
    /// VIRKER IKKE SAMMEN MED <see cref="ChangedAfter"/>. Den inkrementelle stien
    /// sorterer på <c>(TrackInfoDateImported, Id)</c>, og en rad-id alene plasserer
    /// ingen entydig grense i den rekkefølgen. <c>CacheRecordReader</c> kaster
    /// framfor å lese feil.
    /// </summary>
    public int StartAfterCacheRowId { get; set; }

    /// <summary>
    /// Sammen med <see cref="StartAfterCacheRowId"/>: grensen en inkrementell lesing
    /// gjenopptas etter. Den sorterer på (TrackInfoDateImported, Id), så begge må med.
    /// </summary>
    public DateTime? StartAfterTrackInfoDateImported { get; set; }

    /// <summary>
    /// Bare disse postene, for omtolkning fra <c>ReprocessQueue</c>. <c>null</c> leser
    /// alle. Oppslaget går på cachens indeks <c>IX_Nid_Pid (NodeId, ProxyId)</c>.
    /// </summary>
    public IReadOnlyCollection<string>? ProxyIds { get; set; }

    /// <summary>
    /// Antall rader per spørring mot cachen. Hver rad bærer en komprimert blob, så
    /// dette styrer minnebruken under lesing mer enn noe annet.
    /// </summary>
    public int BatchSize { get; set; } = 5000;
}
