using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Import;

/// <summary>
/// Skriver vannmerket til <see cref="ImportProgress"/> etter hver publiserte runde, slik
/// at en avbrutt node kan fortsette der den slapp.
///
/// SKRIVES ETTER PUBLISERINGEN, ALDRI FØR. <c>ImportBatchProcessor</c> kaller denne først
/// når runden står i databasen, og det er hele sikkerheten i opplegget: merket kan ligge
/// bak det som faktisk er skrevet, og det koster da en runde som leses om igjen, men det
/// kan aldri ligge foran og etterlate et hull ingen oppdager.
///
/// ÉN RAD, OPPDATERT PÅ STEDET. Noden er nøkkelen, så en lang kjøring etterlater ikke
/// 155 rader — den etterlater én, med det siste merket.
/// </summary>
public sealed class DatabaseImportProgressSink : IImportProgressSink
{
    private readonly IArtsKartDbContext _context;
    private readonly TimeProvider _klokke;
    private readonly ILogger _logger;
    private readonly int _nodeId;

    public DatabaseImportProgressSink(
        IArtsKartDbContext context,
        int nodeId,
        TimeProvider klokke,
        ILogger logger)
    {
        _context = context;
        _nodeId = nodeId;
        _klokke = klokke;
        _logger = logger;
    }

    public async Task RoundPublishedAsync(ImportRoundSummary summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var rad = await _context.Set<ImportProgress>()
            .FirstOrDefaultAsync(x => x.NodeId == _nodeId, cancellationToken);

        if (rad is null)
        {
            rad = new ImportProgress { NodeId = _nodeId };
            _context.Set<ImportProgress>().Add(rad);
        }

        // Antallet legges til framfor å settes: ved en gjenopptakelse bærer raden alt
        // det som ble publisert før avbruddet, og summen skal gjelde hele noden.
        rad.Observations += summary.Observations;
        rad.LastCacheRowId = summary.LastCacheRowId;
        rad.Round = summary.Round;
        rad.UpdatedAt = _klokke.GetUtcNow().UtcDateTime;

        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogDebug(
            "Node {Node}: vannmerke satt til cache-rad {Rad} etter runde {Runde} ({Antall} poster totalt)",
            _nodeId, rad.LastCacheRowId, rad.Round, rad.Observations);
    }
}
