namespace Artskart3.Core.Domain.Entities;

/// <summary>
/// Hvor langt importen er kommet i én node, slik at en avbrutt kjøring kan fortsette
/// der den slapp i stedet for å begynne på noden på nytt (plan 4.7.4).
///
/// ÉN RAD PER NODE, og <see cref="NodeId"/> er nøkkelen. Vannmerket er ikke en historikk —
/// det er den ene grensen neste kjøring skal starte etter.
///
/// DEN LIGGER I INDEKSBASEN MED VILJE, ikke i en fil ved siden av. Nullstilling av en
/// node sletter nodens rader i denne basen, og et vannmerke utenfor ville overlevd
/// nullstillingen: neste kjøring ville da hoppet stille over alt fram til det gamle
/// merket og etterlatt en node som ser ferdig ut med halve datagrunnlaget.
/// Slettes nodens observasjoner, skal raden her slettes i samme operasjon.
///
/// <see cref="LastCacheRowId"/> FLYTTES BARE ETTER EN PUBLISERT RUNDE. Publiseringen er
/// idempotent — ti <c>MERGE ... WITH (HOLDLOCK)</c> på <c>ProxyId</c> — så en runde som
/// leses om igjen etter et hardt avbrudd oppdaterer framfor å duplisere. Prisen for et
/// avbrudd er derfor høyst én upublisert bunt, aldri en halvskrevet node.
/// </summary>
public class ImportProgress
{
    /// <summary>Noden dette vannmerket gjelder. Primærnøkkel.</summary>
    public int NodeId { get; set; }

    /// <summary>
    /// Cache-radens <c>Id</c> for den siste posten i den sist publiserte runden.
    /// Neste kjøring leser poster med en høyere id.
    /// </summary>
    public int LastCacheRowId { get; set; }

    /// <summary>
    /// <c>TrackInfoDateImported</c> for samme post, satt bare når kjøringen var
    /// inkrementell. Den inkrementelle lesingen sorterer på (tidsstempel, id), så der er
    /// det paret som er grensen. <c>null</c> betyr at merket er fra en full lesing.
    /// </summary>
    public DateTime? LastTrackInfoDateImported { get; set; }

    /// <summary>Rundenummeret som sist ble publisert, fra 1. Bare til for logging.</summary>
    public int Round { get; set; }

    /// <summary>Antall observasjoner som er publisert i noden så langt.</summary>
    public int Observations { get; set; }

    /// <summary>Når raden sist ble skrevet, i UTC.</summary>
    public DateTime UpdatedAt { get; set; }
}
