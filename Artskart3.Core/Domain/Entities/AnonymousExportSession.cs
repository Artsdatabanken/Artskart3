using Artskart3.Core.Domain.Entities.Base;

namespace Artskart3.Core.Domain.Entities;

/// <summary>
/// Kobler et anonymt eksporttoken til ID-en eksportjobbene lagres under.
/// </summary>
public class AnonymousExportSession : BaseEntity
{
    /// <summary>Eieren av eksportjobbene. Laget av serveren, aldri sendt til klienten.</summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// SHA-256 av tokenet. Selve tokenet lagres ikke, så den som kan lese tabellen
    /// kan ikke utgi seg for brukerne.
    /// </summary>
    public byte[] TokenHash { get; init; } = null!;
}
