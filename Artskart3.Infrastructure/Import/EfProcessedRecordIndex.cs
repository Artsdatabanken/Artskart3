using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Leser <c>HashCode</c> og <c>ProcessEngineId</c> for en bunt poster.
/// Speiler <c>SqlObservationService.GetObservationProcessInfos</c> i Artskart 2.
///
/// DUBLETTER UTELATES, og det er Artskart 2s valg — kommentaren der sier «kun
/// enkeltposter». Har noden to rader med samme <c>occurrenceID</c>, er det ikke mulig å
/// si hvilken av dem posten svarer til, og å hoppe over den ville frosset nettopp de
/// radene som er feil. De tolkes om hver kjøring i stedet.
///
/// SPØRRINGEN ER AVGRENSET TIL NODEN. <c>occurrenceID</c> er bare unik innenfor en kilde;
/// to noder kan ha samme id for ulike funn.
/// </summary>
public sealed class EfProcessedRecordIndex(IArtsKartDbContext context) : IProcessedRecordIndex
{
    /// <summary>
    /// Hvor mange id-er som sendes i én <c>IN</c>-liste. SQL Server tar 2 100 parametere,
    /// og EF pakker en lang liste som en tabellverdi — men en bunt på 250 000 id-er i én
    /// spørring er fortsatt en spørringsplan ingen vil se.
    /// </summary>
    private const int Porsjon = 5000;

    public async Task<IProcessedRecordLookup> HentAsync(
        int nodeId,
        IReadOnlyCollection<string> occurrenceIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(occurrenceIds);

        if (occurrenceIds.Count == 0) return Oppslag.Tomt;

        var treff = new List<ProcessedRecordInfo>();

        foreach (var porsjon in occurrenceIds.Chunk(Porsjon))
        {
            var rader = await context.Set<Observation>()
                .AsNoTracking()
                .Where(x => x.NodeId == nodeId && x.OccurrenceId != null && porsjon.Contains(x.OccurrenceId))
                .Select(x => new ProcessedRecordInfo(x.OccurrenceId!, x.ProxyId, x.HashCode, x.ProcessEngineId))
                .ToListAsync(cancellationToken);

            treff.AddRange(rader);
        }

        return new Oppslag(treff);
    }

    private sealed class Oppslag : IProcessedRecordLookup
    {
        public static readonly Oppslag Tomt = new([]);

        private readonly Dictionary<string, ProcessedRecordInfo> _etter;

        public Oppslag(List<ProcessedRecordInfo> treff)
        {
            // GRUPPER OG KAST DUBLETTENE. ToDictionary ville kastet på dem, og det ville
            // vært å stoppe en kjøring for data vi vet finnes — node 1010 har dubletter.
            _etter = treff
                .GroupBy(x => x.OccurrenceId, StringComparer.Ordinal)
                .Where(x => !x.Skip(1).Any())
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
        }

        public int Count => _etter.Count;

        public ProcessedRecordInfo? Finn(string? occurrenceId) =>
            string.IsNullOrEmpty(occurrenceId) ? null : _etter.GetValueOrDefault(occurrenceId);
    }
}
