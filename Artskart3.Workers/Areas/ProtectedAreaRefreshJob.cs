using Artskart3.Core.Application.Areas;

namespace Artskart3.Workers.Areas;

/// <summary>
/// Hangfire-inngangen til oppdateringen av verneområder. Tynn med vilje; arbeidet ligger
/// i <see cref="ProtectedAreaRefreshService"/>.
///
/// DAGLIG. Full henting er målt til 83 sekunder og 124 MB (plan 4.12.10), så det er
/// billig nok å gjøre hver dag — og det er den eneste måten å fange at et verneområde
/// har byttet navn eller fått justert grense, siden kilden ikke har noe tidsstempel å
/// spørre på.
///
/// INGEN RETRY. Er tjenesten utilgjengelig, logges det og dagens kjøring hoppes over.
/// Områdedata er ikke ferskvare på timenivå, og Hangfire ville ellers køet opp forsøk
/// mot en tjeneste vi ikke eier. Unntaket svelges derfor her i stedet for å boble opp —
/// bobler det opp, markerer Hangfire jobben som feilet og prøver igjen.
/// </summary>
public class ProtectedAreaRefreshJob
{
    private readonly ProtectedAreaRefreshService _tjeneste;
    private readonly ILogger<ProtectedAreaRefreshJob> _logger;

    public ProtectedAreaRefreshJob(
        ProtectedAreaRefreshService tjeneste,
        ILogger<ProtectedAreaRefreshJob> logger)
    {
        _tjeneste = tjeneste;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _tjeneste.RefreshAsync(cancellationToken);
        }
        catch (ProtectedAreaSourceUnavailableException e)
        {
            _logger.LogWarning(
                e, "Verneområder: kilden er utilgjengelig. Hopper over dagens kjøring.");
        }
    }
}
