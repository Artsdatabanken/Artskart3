using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Services.Interfaces;

public interface IFilterUsageService
{
    /// <summary>
    /// Teller filteret som tatt i bruk, eller som brukt når <paramref name="used"/> er sann.
    /// </summary>
    Task RecordAsync(IObservationFilter? filter, bool used, CancellationToken cancellationToken = default);
}
