using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// <c>ImportState</c> lest og skrevet gjennom EF. Plan 4.7.1.
///
/// KOLONNENE ER IKKE NULLBARE, og det er arven fra Artskart 2: datoene er
/// <c>datetime</c> uten null, så en node som aldri er kjørt står med en standarddato
/// framfor <c>NULL</c>. <see cref="ErAldri"/> normaliserer det, og det er ikke
/// kosmetikk — uten den ville en slik rad gitt en inkrementell lesing med et vannmerke
/// før alle poster, altså en full lesing som rapporterte seg som inkrementell og aldri
/// hoppet over slettemerkede poster.
/// </summary>
public class EfImportStateStore : IImportStateStore
{
    /// <summary>
    /// Alt før dette regnes som «aldri kjørt». <c>datetime</c> i SQL Server starter på
    /// 1753-01-01, og Artskart 2 skriver dels den, dels <c>0001-01-01</c> fra .NET.
    /// Grensen er satt godt over begge og godt under enhver ekte
    /// <c>TrackInfoDateImported</c> — den eldste i cachen er fra 2007.
    /// </summary>
    private static readonly DateTime Aldri = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly IArtsKartDbContext _context;
    private readonly TimeProvider _klokke;

    public EfImportStateStore(IArtsKartDbContext context, TimeProvider klokke)
    {
        _context = context;
        _klokke = klokke;
    }

    public async Task<ImportNodeState?> HentAsync(int nodeId, CancellationToken cancellationToken)
    {
        var rad = await _context.Set<ImportState>()
            .AsNoTracking()
            .Where(x => x.Id == nodeId)
            .Select(x => new
            {
                x.Id,
                x.UpdateMode,
                x.TrackDateOfLastRecordProcessed,
                x.FailCount,
                x.DateLastProcessedFinished
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (rad is null) return null;

        return new ImportNodeState(
            rad.Id,
            (ImportUpdateMode)rad.UpdateMode,
            ErAldri(rad.TrackDateOfLastRecordProcessed) ? null : rad.TrackDateOfLastRecordProcessed,
            rad.FailCount ?? 0,
            ErAldri(rad.DateLastProcessedFinished) ? null : rad.DateLastProcessedFinished);
    }

    public async Task LagreSuksessAsync(ImportNodeOutcome utfall, CancellationToken cancellationToken)
    {
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var rad = await HentEllerOpprettAsync(utfall.NodeId, cancellationToken);

        rad.ImportedNumberOfRecords = utfall.Imported;
        rad.RejectedNumberOfRecords = utfall.Rejected;
        rad.DateLastProcessed = nå;
        rad.DateLastProcessedFinished = nå;
        rad.LastProcessResult = "Success";
        rad.FailCount = ImportStateRules.EtterSuksess(rad.FailCount ?? 0);

        if (utfall.EndretNoe)
        {
            rad.DateLastProcessedWithChangeInRecords = nå;
        }

        // VANNMERKET FLYTTES BARE FRAMOVER. En natt uten nye poster gir `null` her, og
        // da skal grensen stå. Max-sjekken i tillegg: leste kjøringen en post som er
        // eldre enn merket — det kan skje når en kilde skriver om en gammel rad —
        // skal merket likevel ikke gå bakover, for da ville alt mellom blitt lest på
        // nytt neste natt.
        if (utfall.LastTrackInfoDateImported is { } nyttMerke
            && (ErAldri(rad.TrackDateOfLastRecordProcessed)
                || nyttMerke > rad.TrackDateOfLastRecordProcessed))
        {
            rad.TrackDateOfLastRecordProcessed = nyttMerke;
        }

        if (utfall.LastRecordDateLastModified is { } sistEndret)
        {
            rad.LastRecordDateLastModified = sistEndret;
        }

        if (!string.IsNullOrEmpty(utfall.LastCatalogNumber))
        {
            rad.LastRecordImportedCatalogNumber = utfall.LastCatalogNumber;
        }

        // EN FULLFØRT REINDEKSERING ER IKKE LENGER EN REINDEKSERING. Står modusen igjen
        // på ReIndex, ville hver natt blitt en full reimport av noden.
        if ((ImportUpdateMode)rad.UpdateMode is ImportUpdateMode.ReIndex or ImportUpdateMode.RetryTaxons)
        {
            rad.UpdateMode = (int)ImportUpdateMode.Ordinary;
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task LagreFeilAsync(int nodeId, string feilmelding, CancellationToken cancellationToken)
    {
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var rad = await HentEllerOpprettAsync(nodeId, cancellationToken);

        var (teller, modus) = ImportStateRules.EtterFeil(
            rad.FailCount ?? 0,
            (ImportUpdateMode)rad.UpdateMode);

        rad.FailCount = teller;
        rad.UpdateMode = (int)modus;
        rad.DateLastProcessed = nå;

        // KOLONNEN TAR 255 TEGN i Artskart 2s skjema. En stakksporing er lengre, og en
        // avkortet melding er bedre enn en INSERT som feiler oppå den feilen vi nettopp
        // fikk.
        rad.LastProcessResult = feilmelding.Length > 255 ? feilmelding[..255] : feilmelding;

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<int>> MarkerForTaksonomiomkjøringAsync(
        IReadOnlyCollection<int> taxonIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(taxonIds);

        if (taxonIds.Count == 0) return [];

        var ider = taxonIds.ToArray();

        // Oppslaget går på IX_Observation_TaxonId. NodeId er ikke i indeksen, så det
        // koster et nøkkeloppslag per treff — greit for en håndfull endrede taksoner,
        // og settet er tomt de nettene ingenting er endret i Artskart 2.
        var noder = await _context.Set<Observation>()
            .AsNoTracking()
            .Where(x => ider.Contains(x.TaxonId))
            .Select(x => x.NodeId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (noder.Count == 0) return [];

        var markerte = new List<int>();

        foreach (var nodeId in noder)
        {
            var rad = await _context.Set<ImportState>()
                .FirstOrDefaultAsync(x => x.Id == nodeId, cancellationToken);

            // INGEN RAD BETYR EN NODE SOM ALDRI ER KJØRT. Den leser alt ved
            // førstegangsimporten uansett, så det er ingenting å markere.
            if (rad is null) continue;

            var modus = (ImportUpdateMode)rad.UpdateMode;

            if (modus is ImportUpdateMode.Disabled
                      or ImportUpdateMode.Deleted
                      or ImportUpdateMode.ErrorDisabled)
            {
                continue;
            }

            // ReIndex er allerede en full omtolkning. Å skrive RetryTaxons over den ville
            // vært å gjøre en bredere kjøring smalere.
            if (modus is ImportUpdateMode.ReIndex) continue;

            rad.UpdateMode = (int)ImportUpdateMode.RetryTaxons;
            markerte.Add(nodeId);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return markerte;
    }

    private async Task<ImportState> HentEllerOpprettAsync(int nodeId, CancellationToken cancellationToken)
    {
        var rad = await _context.Set<ImportState>()
            .FirstOrDefaultAsync(x => x.Id == nodeId, cancellationToken);

        if (rad is not null) return rad;

        // ID-EN SETTES AV OSS. Kolonnen er `ValueGeneratedNever` fordi nodenummeret
        // kommer fra kilden, ikke fra databasen.
        rad = new ImportState { Id = nodeId, UpdateMode = (int)ImportUpdateMode.Ordinary };
        _context.Set<ImportState>().Add(rad);

        return rad;
    }

    private static bool ErAldri(DateTime verdi) => verdi < Aldri;
}
