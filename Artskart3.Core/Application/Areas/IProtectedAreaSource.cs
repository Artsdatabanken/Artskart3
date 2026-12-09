namespace Artskart3.Core.Application.Areas;

/// <summary>
/// Kilden til verneområder. Artskart 2 henter dem fra Miljødirektoratets ArcGIS-tjeneste,
/// og Artskart 3 gjør det samme — se plan 4.12.10.
///
/// GRENSESNITTET LEVERER ÉN SIDE AV GANGEN. Full henting er 124 MB, og hele settet skal
/// ikke ligge i minnet samtidig. Oppdateringstjenesten behandler og skriver hver side
/// før den ber om neste.
/// </summary>
public interface IProtectedAreaSource
{
    /// <summary>
    /// Verneområdene fra kilden, side for side, i den rekkefølgen tjenesten gir dem.
    ///
    /// Kaster <see cref="ProtectedAreaSourceUnavailableException"/> hvis tjenesten ikke
    /// svarer. Jobben skal da hoppe over dagens kjøring — det er ingen retry, se
    /// plan 4.12.10.
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<ProtectedArea>> ReadAllAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Kilden svarte ikke. Egen type fordi jobben skiller den fra en feil i vår egen kode:
/// en utilgjengelig tjeneste er forventet og skal logges rolig, mens alt annet skal
/// boble opp.
/// </summary>
public sealed class ProtectedAreaSourceUnavailableException : Exception
{
    public ProtectedAreaSourceUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
