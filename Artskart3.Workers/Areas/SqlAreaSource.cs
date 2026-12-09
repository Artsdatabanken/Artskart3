using Microsoft.Data.SqlClient;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace Artskart3.Workers.Areas;

/// <summary>Ett område fra kilderegisteret.</summary>
public sealed class AreaDocument
{
    public int Id { get; init; }

    public string DocumentId { get; init; } = string.Empty;

    public string Fid { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public int AreaTypeId { get; init; }

    public string ParentFid { get; init; } = string.Empty;

    public DateTime SyncDateTime { get; init; }

    public string Bbox { get; init; } = string.Empty;

    public DateTime TimeStamp { get; init; }

    public bool IsCurrent { get; init; }

    public int ZoomLevel { get; init; }

    public Geometry? WktPolygon { get; init; }


}

/// <summary>Hvor områdene kommer fra.</summary>
public interface IAreaSource
{
    /// <summary>Hvor dataene kom fra, til bokføring.</summary>
    string Describe();

    /// <summary>Antall områder kilden har. Leses først, så framdriften kan logges.</summary>
    /// <param name="cancellationToken">Avbryter oppslaget.</param>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Områdene i id-rekkefølge, i bunter.
    /// </summary>
    /// <param name="etterId">Les områder med høyere Id enn denne. 0 for å begynne forfra.</param>
    /// <param name="antall">Høyeste antall i bunten.</param>
    /// <param name="cancellationToken">Avbryter lesingen.</param>
    Task<IReadOnlyList<AreaDocument>> ReadBatchAsync(
        int etterId, int antall, CancellationToken cancellationToken = default);
}

/// <summary>
/// Leser områderegisteret fra en eksisterende Artskart 3-indeks.
///
/// IKKE FRA ARTSKART 2s INDEKS. Det var min første antagelse, men <c>Area</c> der mangler
/// <c>ZoomLevel</c> — kolonnen er Artskart 3s egen. Peker konfigurasjonen på en A2-base,
/// feiler denne spørringen på manglende kolonne. Se <see cref="AreaMirrorOptions"/>.
///
/// GEOMETRIEN LESES SOM WKB, ikke som <c>geometry</c>. Da trengs ingen
/// <c>Microsoft.SqlServer.Types</c>-avhengighet, og <c>NetTopologySuite</c> bygger
/// geometrien selv — samme vei importen skriver den
/// (<c>geometry::STGeomFromWKB(@wkb, 25833)</c>).
///
/// SRID-EN SETTES AV OSS, ikke av kilden. <c>STAsBinary()</c> bærer ikke SRID, og
/// kildens kan være 32633 der vår er 25833. Koordinatene er identiske — ommerkingen var
/// nettopp bare en merkelapp — så vi setter vår egen og slipper en transformasjon som
/// ikke skal skje.
///
/// LESES I BUNTER PÅ Id, ikke med OFFSET. En stabil nøkkel gjør at en avbrutt kjøring
/// kan fortsette, og unngår at samme rad leses to ganger hvis kilden endrer seg under
/// lesingen.
/// </summary>
public sealed class SqlAreaSource(
    string connectionString,
    int srid,
    ILogger<SqlAreaSource> logger) : IAreaSource
{
    /// <summary>
    /// Kolonnene som leses.
    ///
    /// <c>Centroid</c> ER IKKE MED. Den er en beregnet kolonne i målbasen,
    /// <c>[WktPolygon].[STCentroid]()</c>, og SQL Server avviser et forsøk på å skrive
    /// den. Testen fanget det — «The column "Centroid" cannot be modified because it is
    /// either a computed column or is the result of a UNION operator.»
    /// </summary>
    private const string Kolonner = """
        Id, DocumentId, Fid, Name, AreaTypeId, ParentFid, SyncDateTime, Bbox,
        TimeStamp, IsCurrent, ZoomLevel,
        WktPolygon.STAsBinary() AS PolygonWkb
        """;

    public string Describe()
    {
        var bygger = new SqlConnectionStringBuilder(connectionString);

        return $"SQL {bygger.DataSource} database {bygger.InitialCatalog}";
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand("SELECT COUNT(*) FROM dbo.Area;", tilkobling);

        return Convert.ToInt32(await kommando.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<AreaDocument>> ReadBatchAsync(
        int etterId, int antall, CancellationToken cancellationToken = default)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand($"""
            SELECT TOP (@antall) {Kolonner}
            FROM dbo.Area
            WHERE Id > @etter
            ORDER BY Id;
            """, tilkobling);

        kommando.Parameters.AddWithValue("@antall", antall);
        kommando.Parameters.AddWithValue("@etter", etterId);

        await using var leser = await kommando.ExecuteReaderAsync(cancellationToken);

        var leserWkb = new WKBReader();
        var områder = new List<AreaDocument>();

        while (await leser.ReadAsync(cancellationToken))
        {
            områder.Add(new AreaDocument
            {
                Id = leser.GetInt32(0),
                DocumentId = leser.IsDBNull(1) ? string.Empty : leser.GetString(1),
                Fid = leser.IsDBNull(2) ? string.Empty : leser.GetString(2),
                Name = leser.IsDBNull(3) ? string.Empty : leser.GetString(3),
                AreaTypeId = leser.GetInt32(4),
                ParentFid = leser.IsDBNull(5) ? string.Empty : leser.GetString(5),
                SyncDateTime = leser.GetDateTime(6),
                Bbox = leser.IsDBNull(7) ? string.Empty : leser.GetString(7),
                TimeStamp = leser.GetDateTime(8),
                IsCurrent = leser.GetBoolean(9),
                ZoomLevel = leser.GetInt32(10),
                WktPolygon = LesGeometri(leser, 11, leserWkb)
            });
        }

        if (områder.Count > 0)
        {
            logger.LogDebug(
                "Leste {Antall} områder etter Id {Etter}.", områder.Count, etterId);
        }

        return områder;
    }

    private Geometry? LesGeometri(SqlDataReader leser, int kolonne, WKBReader leserWkb)
    {
        if (leser.IsDBNull(kolonne)) return null;

        var geometri = leserWkb.Read((byte[])leser[kolonne]);

        // SRID settes her og ikke av WKB-en, som ikke bærer den.
        geometri.SRID = srid;

        return geometri;
    }
}
