namespace Artskart3.Core.Domain.Entities;

/// <summary>
/// En post som skal tolkes på nytt fra cachen, uten at hele noden leses. Køen tømmes
/// av importen etter de ordinære nodene, og raden slettes når posten er publisert.
///
/// FYLLES MED SQL når referansedata eller regler har endret seg på en måte som rører
/// allerede importerte poster, for eksempel atferdene som manglet i <c>Behavior</c>.
/// </summary>
public class ReprocessQueueItem
{
    public int NodeId { get; set; }

    /// <summary>Postens <c>ProxyId</c>, som i cachen og i <c>Observation</c>.</summary>
    public string ProxyId { get; set; } = string.Empty;

    /// <summary>Hvorfor posten står i køen. Bare til for logging og oppfølging.</summary>
    public string? Reason { get; set; }

    /// <summary>Når posten ble lagt i køen, i UTC.</summary>
    public DateTime QueuedAt { get; set; }
}
