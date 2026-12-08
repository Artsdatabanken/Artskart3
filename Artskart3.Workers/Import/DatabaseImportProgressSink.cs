using System.Data;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.Data.SqlClient;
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
///
/// ÉN SETNING, IKKE LES-SÅ-LEGG-TIL. Dette er en rettelse etter nulldagskjøringen
/// 29. november. Den gamle veien var
///
///     var rad = await ...FirstOrDefaultAsync(x =&gt; x.NodeId == _nodeId);
///     if (rad is null) { rad = new ImportProgress { ... }; Add(rad); }
///     rad.Observations += ...; await SaveChangesAsync();
///
/// og den feiler på to måter når to kjøringer er i gang samtidig. Begge leser null,
/// begge legger til, og den andre <c>SaveChanges</c> bryter primærnøkkelen. Den
/// tilføyde instansen blir da HENGENDE i endringssporeren, og neste runde kaster
/// «cannot be tracked because another instance with the same key value for {'NodeId'}
/// is already being tracked» — i praksis feilet hver node fra da av. 133 noder røk slik.
///
/// En <c>UPDATE</c> etterfulgt av <c>INSERT</c> når ingen rad ble truffet gjør
/// akkumuleringen i basen og rører ikke endringssporeren i det hele tatt. Da kan ikke
/// denne klassen lenger være kilden til en kaskade.
///
/// DEN HINDRER IKKE TO SAMTIDIGE KJØRINGER — det hører til vakten i <c>ImportJob</c>.
/// Her er poenget bare at skrivingen ikke skal velte, og at tellingen skal bli riktig.
/// </summary>
public sealed class DatabaseImportProgressSink : IImportProgressSink
{
    /// <summary>
    /// Akkumuleringen skjer i basen: <c>Observations = Observations + @antall</c>.
    ///
    /// Settes den i minnet framfor her, taper to samtidige skrivere den ene summen —
    /// og en resumepost som mangler poster er verre enn en som mangler helt, fordi
    /// den ser riktig ut.
    /// </summary>
    private const string Upsert = """
        UPDATE dbo.ImportProgress
        SET Observations = Observations + {1},
            LastCacheRowId = {2},
            Round = {3},
            UpdatedAt = {4},
            LastTrackInfoDateImported = {5}
        WHERE NodeId = {0};

        IF @@ROWCOUNT = 0
            INSERT INTO dbo.ImportProgress (NodeId, LastCacheRowId, Round, Observations, UpdatedAt, LastTrackInfoDateImported)
            VALUES ({0}, {2}, {3}, {1}, {4}, {5});
        """;

    /// <summary>
    /// Som <see cref="Upsert"/>, men krever at raden står på den runden VI skrev sist.
    ///
    /// DETTE ER DETEKTOREN. Treffer den ingen rad, har noen andre flyttet eller slettet
    /// resumemerket for noden mellom to av våre runder — altså kjører en annen import
    /// samtidig. Da skal noden stoppe med en forståelig feil framfor å dele merket med
    /// en fremmed: et <c>LastCacheRowId</c> fra en annen kjørings posisjon får neste
    /// kjøring til å hoppe stille over alt fram til det.
    ///
    /// Ingen INSERT her. Raden finnes, vi skrev den selv.
    /// </summary>
    private const string UpsertMedEier = """
        UPDATE dbo.ImportProgress
        SET Observations = Observations + {1},
            LastCacheRowId = {2},
            Round = {3},
            UpdatedAt = {4},
            LastTrackInfoDateImported = {6}
        WHERE NodeId = {0} AND Round = {5};
        """;

    private readonly IArtsKartDbContext _context;
    private readonly TimeProvider _klokke;
    private readonly ILogger _logger;
    private readonly int _nodeId;
    private readonly bool _inkrementelt;

    /// <summary>
    /// Runden vi skrev sist, eller <c>null</c> før første skriving i denne kjøringen.
    ///
    /// FØRSTE SKRIVING KAN IKKE KREVE NOE. Noden kan ha en rad fra en avbrutt kjøring
    /// som skal gjenopptas, og da er runden i basen ikke vår. Den adopteres. Fra andre
    /// skriving og utover er merket vårt, og da skal ingen andre ha rørt det.
    /// </summary>
    private int? _forventetRunde;

    /// <param name="context">Basen merket skrives til.</param>
    /// <param name="nodeId">Noden merket gjelder.</param>
    /// <param name="klokke">Gir <c>UpdatedAt</c>.</param>
    /// <param name="logger">Loggeren.</param>
    /// <param name="inkrementelt">
    /// Om kjøringen leser inkrementelt. Da lagres også tidsstempelet, fordi grensen der er
    /// paret (tidsstempel, rad-id).
    /// </param>
    public DatabaseImportProgressSink(
        IArtsKartDbContext context,
        int nodeId,
        TimeProvider klokke,
        ILogger logger,
        bool inkrementelt = false)
    {
        _context = context;
        _nodeId = nodeId;
        _klokke = klokke;
        _logger = logger;
        _inkrementelt = inkrementelt;
    }

    public async Task RoundPublishedAsync(ImportRoundSummary summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var nå = _klokke.GetUtcNow().UtcDateTime;

        var tidsstempel = new SqlParameter("@lastTrackInfoDateImported", SqlDbType.DateTime2)
        {
            Value = _inkrementelt && summary.LastTrackInfoDateImported is { } t ? t : DBNull.Value,
        };

        if (_forventetRunde is { } forventet)
        {
            var endret = await _context.Database.ExecuteSqlRawAsync(
                UpsertMedEier,
                [_nodeId, summary.Observations, summary.LastCacheRowId, summary.Round, nå, forventet, tidsstempel],
                cancellationToken);

            if (endret == 0)
            {
                throw new InvalidOperationException(
                    $"Resumemerket for node {_nodeId} sto ikke på runde {forventet} da runde "
                    + $"{summary.Round} skulle skrives. En annen importkjoring har roert "
                    + "dbo.ImportProgress for samme node. Stopper noden framfor aa dele "
                    + "merket: et LastCacheRowId fra en annen kjoring ville fatt neste "
                    + "kjoring til aa hoppe stille over poster.");
            }
        }
        else
        {
            await _context.Database.ExecuteSqlRawAsync(
                Upsert,
                [_nodeId, summary.Observations, summary.LastCacheRowId, summary.Round, nå, tidsstempel],
                cancellationToken);
        }

        _forventetRunde = summary.Round;

        if (!_logger.IsEnabled(LogLevel.Debug)) return;

        // SUMMEN LESES BARE NÅR DEBUG ER PÅ. Den står nå i basen og ikke i minnet, så
        // den koster en rundtur - men bare én per publiserte runde, altså per 250 000
        // poster, og bare når noen faktisk ser på den.
        var totalt = await _context.Set<ImportProgress>()
            .AsNoTracking()
            .Where(x => x.NodeId == _nodeId)
            .Select(x => x.Observations)
            .FirstOrDefaultAsync(cancellationToken);

        _logger.LogDebug(
            "Node {Node}: vannmerke satt til cache-rad {Rad} etter runde {Runde} ({Antall} poster totalt)",
            _nodeId, summary.LastCacheRowId, summary.Round, totalt);
    }
}
