namespace Artskart3.Core.Application.Services.Interfaces;

/// <summary>
/// Utsteder og slår opp anonyme eksportidentiteter.
///
/// Tokenet er bare en nøkkel til en ID serveren selv har laget. Uten det kunne
/// hvem som helst sendt en annen brukers sub i X-Anonymous-User-Id-headeren og
/// lest, lastet ned eller overtatt eksportene deres.
/// </summary>
public interface IAnonymousUserTokenService
{
    /// <summary>Lager et nytt tilfeldig token knyttet til en fersk ID.</summary>
    Task<string> CreateTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>Returnerer ID-en tokenet er utstedt for, eller null for ukjente token.</summary>
    Task<Guid?> GetUserIdAsync(string? token, CancellationToken cancellationToken = default);
}

