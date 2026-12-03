using Artskart3.Core.Application.Configuration;
using Microsoft.Extensions.Options;

namespace Artskart3.Core.Application.Services.Implementations;

/// <summary>
/// Felles tak for fasett-tellingene i hele prosessen, med en tidsgrense per telling.
/// Registreres som singleton. Med flere API-instanser har hver av dem sitt eget tak.
/// </summary>
public sealed class FacetQueryLimiter
{
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _timeout;

    public FacetQueryLimiter(IOptions<FacetCountOptions> options)
    {
        var slots = Math.Max(1, options.Value.MaxTotalConcurrency);
        _slots = new SemaphoreSlim(slots, slots);
        _timeout = TimeSpan.FromSeconds(Math.Max(1, options.Value.QueryTimeoutSeconds));
    }

    /// <summary>
    /// Kjører tellingen når det er ledig plass. Ventetiden regnes ikke med i tidsgrensen.
    /// Må ikke kalles inne i en annen telling: med alle plassene opptatt ville de ventet på
    /// hverandre.
    /// </summary>
    /// <exception cref="TimeoutException">Tellingen brukte for lang tid.</exception>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);

            try
            {
                return await query(timeout.Token);
            }
            // SqlClient kan kaste SqlException ved avbrudd, ikke bare OperationCanceledException.
            catch (Exception ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Fasett-tellingen brukte mer enn {_timeout.TotalSeconds} sekunder.", ex);
            }
        }
        finally
        {
            _slots.Release();
        }
    }
}
