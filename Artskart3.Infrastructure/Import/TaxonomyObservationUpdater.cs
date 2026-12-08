using System.Data.Common;
using System.Globalization;
using System.Text;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Steps;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import.Writing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Retter postene etter en taksonomiendring, uten å lese nodene om. Port av Artskart 2s
/// <c>TaxonomyMaintenanceService.UpdateObservations</c>.
///
/// FOR HVERT ENDRET TAKSON, som i Artskart 2:
///
/// <list type="number">
/// <item>Poster der navnet nå hører til taksonet, men <c>TaxonId</c> er et annet, flyttes</item>
/// <item>Hierarkiet (<c>ObservationTaxons</c>) rettes</item>
/// <item>Artsgruppen rettes</item>
/// <item>Kategorien rettes, for Svalbard og fastlandet hver for seg</item>
/// </list>
///
/// Bare poster med feil verdi røres. Navneoppslaget kjøres ikke på nytt: en post beholder
/// navnet den fikk, slik den gjør i Artskart 2.
///
/// I TILLEGG TIL ARTSKART 2: <c>ObservationTaxonHierarchy</c> og
/// <c>ObservationEntityIndex</c> bygges om for de samme postene, med de samme setningene
/// importen bruker.
///
/// I TILLEGG TIL ARTSKART 2: poster som flyttes til et annet takson eller får et annet
/// hierarki, legges i <c>ReprocessQueue</c>. Sensitivitetsreglene treffer på navnene i
/// hierarkiet, og maskeringen kan ikke endres med en UPDATE. Køen tolkes om fra cachen
/// samme natt. Endret kategori eller artsgruppe alene påvirker ikke sensitiviteten.
/// </summary>
public sealed class TaxonomyObservationUpdater
{
    private const int Buntstørrelse = 10_000;

    private static readonly TimeSpan Tidsgrense = TimeSpan.FromHours(1);

    private readonly ArtskartDbContext _db;
    private readonly ImportStatusForRegionStep _kategoriregel;
    private readonly ILogger<TaxonomyObservationUpdater> _logger;

    public TaxonomyObservationUpdater(
        ArtskartDbContext db,
        ICategoryLookup kategorier,
        ILogger<TaxonomyObservationUpdater> logger)
    {
        _db = db;
        _kategoriregel = new ImportStatusForRegionStep(kategorier);
        _logger = logger;
    }

    /// <summary>Retter postene på de endrede taksonene. Gir tilbake antall poster rettet.</summary>
    public async Task<int> OppdaterAsync(IReadOnlyCollection<int> endredeTaksoner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endredeTaksoner);

        var ider = endredeTaksoner.Distinct().ToArray();
        if (ider.Length == 0) return 0;

        var forventet = await Forventet(ider, cancellationToken);
        if (forventet.Count == 0) return 0;

        await _db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await Kjør(Oppsett, cancellationToken);

            foreach (var bunt in forventet.Chunk(1000))
            {
                await Kjør(SettInnEndret(bunt), cancellationToken);
            }

            await Kjør(Forfedre, cancellationToken);
            await Kjør(FinnBerørte, cancellationToken);

            var rettet = 0;

            while (true)
            {
                var iBunten = await Kjør(NesteBunt, cancellationToken);
                if (iBunten == 0) break;

                await using var transaksjon = _db.Database.CurrentTransaction is null
                    ? await _db.Database.BeginTransactionAsync(cancellationToken)
                    : null;

                await Kjør(RettPostene, cancellationToken);

                foreach (var steg in DerivedTableSql.TaxonomySteps)
                {
                    await Kjør(steg.Sql, cancellationToken);
                }

                await Kjør(FerdigMedBunten, cancellationToken);

                if (transaksjon is not null) await transaksjon.CommitAsync(cancellationToken);

                rettet += iBunten;
            }

            _logger.LogInformation(
                "Taksonomiendringen rettet {Poster} poster på {Taksoner} endrede taksoner",
                rettet, forventet.Count);

            return rettet;
        }
        finally
        {
            await _db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Artsgruppen og kategoriene postene på hvert takson skal ha. Slettede taksoner er
    /// ikke med: postene deres flyttes når navnet deres behandles under det nye taksonet.
    /// </summary>
    private async Task<List<Forventning>> Forventet(int[] ider, CancellationToken cancellationToken)
    {
        var taksoner = await _db.Taxons
            .AsNoTracking()
            .Where(x => ider.Contains(x.Id) && !x.IsDeleted)
            .Select(x => new { x.Id, x.TaxonGroupId })
            .ToListAsync(cancellationToken);

        var egenskaper = (await _db.TaxonProperties
                .AsNoTracking()
                .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
                .Select(x => new { TaxonId = x.TaxonId!.Value, x.Prefix, x.Context, x.Tag })
                .ToListAsync(cancellationToken))
            .ToLookup(
                x => x.TaxonId,
                x => new TaxonPropertyInfo(x.Prefix, x.Context, x.Tag));

        return
        [
            .. taksoner.Select(x =>
            {
                var egne = egenskaper[x.Id].ToList();

                return new Forventning(
                    x.Id,
                    x.TaxonGroupId,
                    _kategoriregel.KategoriFor(egne, påSvalbard: false)?.Id,
                    _kategoriregel.KategoriFor(egne, påSvalbard: true)?.Id);
            })
        ];
    }

    /// <summary>
    /// Legger poster som er avvist fordi navnet ikke fant noe takson, i
    /// <c>ReprocessQueue</c> — men bare de med et navn som treffer nå. Artskart 2s
    /// <c>RetryTaxons</c>, automatisk og avgrenset.
    ///
    /// AVGRENSET TIL NAVN SOM TREFFER. Basen har over 2,3 millioner slike avvisninger
    /// (7.12.2026); alle i køen etter hver speiling ville vært en full natt. Navnet står
    /// i <c>ErrorContext</c>, normalisert som oppslaget bruker det.
    ///
    /// Poster som er importert siden, eller alt står i køen, hoppes over.
    /// </summary>
    /// <param name="treffer">Om et navn finner et takson nå. Kalles én gang per navn.</param>
    /// <param name="cancellationToken">Avbryter spørringene.</param>
    /// <returns>Antall navn prøvd, antall som traff, og antall poster lagt i køen.</returns>
    public async Task<(int Navn, int Treff, int Poster)> LeggAvvisteNavnIKøAsync(
        Func<string, bool> treffer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(treffer);

        await _db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            var navn = new List<string>();

            await using (var les = LagKommando(AvvisteNavn))
            await using (var leser = await les.ExecuteReaderAsync(cancellationToken))
            {
                while (await leser.ReadAsync(cancellationToken)) navn.Add(leser.GetString(0));
            }

            var traff = navn.Where(treffer).ToList();
            if (traff.Count == 0) return (navn.Count, 0, 0);

            await using var skriv = LagKommando(AvvisteNavnTilKø);
            var parameter = skriv.CreateParameter();
            parameter.ParameterName = "@navn";
            parameter.Value = System.Text.Json.JsonSerializer.Serialize(traff);
            skriv.Parameters.Add(parameter);

            var lagt = await skriv.ExecuteScalarAsync(cancellationToken);

            return (navn.Count, traff.Count, lagt is int antall ? antall : 0);
        }
        finally
        {
            await _db.Database.CloseConnectionAsync();
        }
    }

    private const string AvvistNavn = """
        CASE WHEN CHARINDEX(N' - ', p.ErrorContext) > 0
             THEN LEFT(p.ErrorContext, CHARINDEX(N' - ', p.ErrorContext) - 1)
             ELSE p.ErrorContext END
        """;

    private static readonly string AvvisteNavnBetingelse = $"""
        p.ValidationCode = {(int)RecordValidationCode.NoTaxonomicMatch}
        AND p.NotificationCode = {(int)RecordNotificationCode.NotAbleToMatchTaxonomy}
        """;

    /// <summary>De ulike navnene som er avvist uten treff.</summary>
    public static readonly string AvvisteNavn = $"""
        SELECT DISTINCT {AvvistNavn}
        FROM dbo.ProcessRecordResult p
        WHERE {AvvisteNavnBetingelse} AND p.ErrorContext IS NOT NULL;
        """;

    /// <summary>
    /// Postene med et av navnene i <c>@navn</c> (JSON-liste). <c>RecordId</c> er cachens
    /// ProxyId, det køen leser på. Lengre id-er enn køens kolonne kan ikke være en ekte
    /// ProxyId og tas ikke med.
    /// </summary>
    public static readonly string AvvisteNavnTilKø = $"""
        INSERT INTO dbo.ReprocessQueue (NodeId, ProxyId, Reason, QueuedAt)
        SELECT a.SourceDataId, a.RecordId, N'RetryTaxons', SYSUTCDATETIME()
        FROM (
            SELECT DISTINCT r.SourceDataId, r.RecordId
            FROM dbo.RejectedRecord r
            INNER JOIN dbo.ProcessRecordResult p ON p.RejectedRecord_Id = r.Id
            WHERE {AvvisteNavnBetingelse}
              AND {AvvistNavn} IN (SELECT value FROM OPENJSON(@navn))
              AND LEN(r.RecordId) BETWEEN 1 AND 255
        ) a
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Observation o WHERE o.ProxyId = a.RecordId)
          AND NOT EXISTS (SELECT 1 FROM dbo.ReprocessQueue q
                          WHERE q.NodeId = a.SourceDataId AND q.ProxyId = a.RecordId);

        SELECT @@ROWCOUNT;
        """;

    private DbCommand LagKommando(string sql)
    {
        var kommando = _db.Database.GetDbConnection().CreateCommand();
        kommando.CommandText = sql;
        kommando.CommandTimeout = (int)Tidsgrense.TotalSeconds;
        kommando.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();

        return kommando;
    }

    private async Task<int> Kjør(string sql, CancellationToken cancellationToken)
    {
        await using DbCommand kommando = _db.Database.GetDbConnection().CreateCommand();
        kommando.CommandText = sql;
        kommando.CommandTimeout = (int)Tidsgrense.TotalSeconds;
        kommando.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();

        var svar = await kommando.ExecuteScalarAsync(cancellationToken);

        return svar is int antall ? antall : 0;
    }

    private static string SettInnEndret(IEnumerable<Forventning> bunt)
    {
        static string Tall(int? verdi) =>
            verdi?.ToString(CultureInfo.InvariantCulture) ?? "NULL";

        var sql = new StringBuilder(
            "INSERT INTO #Endret (TaxonId, TaxonGroupId, NorgeKategori, SvalbardKategori) VALUES ");

        sql.AppendJoin(", ", bunt.Select(x =>
            $"({Tall(x.TaxonId)}, {Tall(x.TaxonGroupId)}, {Tall(x.NorgeKategori)}, {Tall(x.SvalbardKategori)})"));

        return sql.Append(';').ToString();
    }

    /// <summary>Kategorien posten skal ha, avhengig av om lokaliteten ligger på Svalbard.</summary>
    private static string Kategori =>
        $"""
         CASE WHEN EXISTS (
                  SELECT 1 FROM dbo.LocationAreas la
                  INNER JOIN dbo.Area a ON a.Id = la.AreaId
                  WHERE la.LocationId = o.LocationId
                    AND a.Fid IN ({string.Join(", ", ImportStatusForRegionStep.SvalbardFider.Order().Select(x => $"'{x}'"))}))
              THEN e.SvalbardKategori ELSE e.NorgeKategori END
         """;

    private const string Oppsett = """
        DROP TABLE IF EXISTS #Endret, #Forfedre, #Berorte, #Bunt, #stg_Observation, #EndredeLokaliteter;

        CREATE TABLE #Endret (
            TaxonId INT NOT NULL PRIMARY KEY,
            TaxonGroupId INT NOT NULL,
            NorgeKategori INT NULL,
            SvalbardKategori INT NULL);

        CREATE TABLE #Forfedre (TaxonId INT NOT NULL, Forfader INT NOT NULL, PRIMARY KEY (TaxonId, Forfader));
        CREATE TABLE #Berorte (ObservationId INT NOT NULL PRIMARY KEY);
        CREATE TABLE #Bunt (ObservationId INT NOT NULL PRIMARY KEY);
        """;

    /// <summary>Hierarkiet slik importen skriver det i <c>ObservationTaxons</c>.</summary>
    private const string Forfedre = """
        INSERT INTO #Forfedre (TaxonId, Forfader)
        SELECT DISTINCT e.TaxonId, f.Id
        FROM #Endret e
        INNER JOIN dbo.Taxon t ON t.Id = e.TaxonId
        CROSS APPLY STRING_SPLIT(t.TaxonIdHiarchy, ',') AS deler
        INNER JOIN dbo.Taxon f ON f.Id = TRY_CAST(deler.value AS INT);
        """;

    /// <summary>
    /// Først postene som skal flyttes, så postene på taksonet der artsgruppe, kategori
    /// eller hierarki avviker. <c>EXCEPT</c> sammenlikner NULL som lik.
    /// </summary>
    private static string FinnBerørte =>
        $"""
         INSERT INTO #Berorte (ObservationId)
         SELECT DISTINCT o.Id
         FROM #Endret e
         INNER JOIN dbo.TaxonName n ON n.TaxonId = e.TaxonId AND n.IsDeleted = 0
         INNER JOIN dbo.Observation o ON o.MatchedScientificNameId = n.Id
         WHERE o.TaxonId <> e.TaxonId
           AND o.IsDeleted = 0;

         INSERT INTO #Berorte (ObservationId)
         SELECT o.Id
         FROM #Endret e
         INNER JOIN dbo.Observation o ON o.TaxonId = e.TaxonId
         CROSS APPLY (SELECT {Kategori} AS Kategori) k
         WHERE o.IsDeleted = 0
           AND NOT EXISTS (SELECT 1 FROM #Berorte b WHERE b.ObservationId = o.Id)
           AND (o.TaxonGroupId <> e.TaxonGroupId
                OR EXISTS (SELECT o.CategoryId EXCEPT SELECT k.Kategori)
                OR EXISTS (SELECT ot.TaxonId FROM dbo.ObservationTaxons ot WHERE ot.ObservationId = o.Id
                           EXCEPT SELECT f.Forfader FROM #Forfedre f WHERE f.TaxonId = e.TaxonId)
                OR EXISTS (SELECT f.Forfader FROM #Forfedre f WHERE f.TaxonId = e.TaxonId
                           EXCEPT SELECT ot.TaxonId FROM dbo.ObservationTaxons ot WHERE ot.ObservationId = o.Id));
         """;

    private static string NesteBunt =>
        $"""
         DELETE FROM #Bunt;

         INSERT INTO #Bunt (ObservationId)
         SELECT TOP ({Buntstørrelse}) ObservationId FROM #Berorte ORDER BY ObservationId;

         SELECT @@ROWCOUNT;
         """;

    /// <summary>
    /// Takson, artsgruppe, kategori og hierarki. Taksonet flyttes først, så de andre
    /// verdiene regnes fra det nye.
    /// </summary>
    private static string RettPostene =>
        $"""
         INSERT INTO dbo.ReprocessQueue (NodeId, ProxyId, Reason, QueuedAt)
         SELECT o.NodeId, o.ProxyId, N'Taksonomi', SYSUTCDATETIME()
         FROM dbo.Observation o
         INNER JOIN #Bunt b ON b.ObservationId = o.Id
         INNER JOIN dbo.TaxonName n ON n.Id = o.MatchedScientificNameId AND n.IsDeleted = 0
         INNER JOIN #Endret e ON e.TaxonId = n.TaxonId
         WHERE (o.TaxonId <> n.TaxonId
                OR EXISTS (SELECT ot.TaxonId FROM dbo.ObservationTaxons ot WHERE ot.ObservationId = o.Id
                           EXCEPT SELECT f.Forfader FROM #Forfedre f WHERE f.TaxonId = n.TaxonId)
                OR EXISTS (SELECT f.Forfader FROM #Forfedre f WHERE f.TaxonId = n.TaxonId
                           EXCEPT SELECT ot.TaxonId FROM dbo.ObservationTaxons ot WHERE ot.ObservationId = o.Id))
           AND LEN(o.ProxyId) BETWEEN 1 AND 255
           AND NOT EXISTS (SELECT 1 FROM dbo.ReprocessQueue q
                           WHERE q.NodeId = o.NodeId AND q.ProxyId = o.ProxyId);

         UPDATE o
         SET o.TaxonId = n.TaxonId
         FROM dbo.Observation o
         INNER JOIN #Bunt b ON b.ObservationId = o.Id
         INNER JOIN dbo.TaxonName n ON n.Id = o.MatchedScientificNameId AND n.IsDeleted = 0
         INNER JOIN #Endret e ON e.TaxonId = n.TaxonId
         WHERE o.TaxonId <> n.TaxonId;

         UPDATE o
         SET o.TaxonGroupId = e.TaxonGroupId,
             o.CategoryId = k.Kategori,
             o.UpdatedAt = SYSUTCDATETIME()
         FROM dbo.Observation o
         INNER JOIN #Bunt b ON b.ObservationId = o.Id
         INNER JOIN #Endret e ON e.TaxonId = o.TaxonId
         CROSS APPLY (SELECT {Kategori} AS Kategori) k;

         DELETE ot
         FROM dbo.ObservationTaxons ot
         INNER JOIN #Bunt b ON b.ObservationId = ot.ObservationId;

         INSERT INTO dbo.ObservationTaxons (ObservationId, TaxonId)
         SELECT o.Id, f.Forfader
         FROM dbo.Observation o
         INNER JOIN #Bunt b ON b.ObservationId = o.Id
         INNER JOIN #Forfedre f ON f.TaxonId = o.TaxonId;

         DROP TABLE IF EXISTS #stg_Observation;

         SELECT o.ProxyId
         INTO #stg_Observation
         FROM dbo.Observation o
         INNER JOIN #Bunt b ON b.ObservationId = o.Id;
         """;

    private const string FerdigMedBunten = """
        DELETE x
        FROM #Berorte x
        INNER JOIN #Bunt b ON b.ObservationId = x.ObservationId;
        """;

    private sealed record Forventning(int TaxonId, int TaxonGroupId, int? NorgeKategori, int? SvalbardKategori);
}
