using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Import.Writing;
using NetTopologySuite.Geometries;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Areas;

/// <summary>
/// Speiler områderegisteret inn i <c>dbo.Area</c>.
///
/// HVORFOR DET TRENGS. Artskart 3 har ingen importsti for grunnregisteret — kommuner,
/// fylker, havområder og Svalbard. <c>ProtectedAreaRefreshJob</c> henter verneområdene
/// fra Miljødirektoratet, men resten var arvet fra Artskart 2s base. Uten dem blir
/// <c>LocationAreas</c> tomt, og da virker verken områdefilteret, fasettallene eller
/// <c>Area.ObservationCount</c>.
///
/// RØRER IKKE <c>AreaType</c>, og det er en vakt og ikke en forglemmelse.
/// <c>SeedReferenceData</c> seeder de seks radene med <c>IsRequired = 1</c> på havområde,
/// slik <c>RequireOceanAreaForCoordinates</c> satte den. Kilden står fortsatt med 0 der.
/// Speilte vi <c>AreaType</c> også, ville kravet blitt overskrevet hver natt.
///
/// <c>ObservationCount</c> SPEILES IKKE. Den er et resultat av importen i VÅR base, ikke
/// en egenskap ved området. Kildens tall ville vært en løgn fra første natt.
///
/// UPSERT, ALDRI SLETTING. Et område som forsvinner fra kilden blir stående:
/// <c>LocationAreas</c> og <c>ObservationEntityIndex</c> peker på det, og en sletting
/// ville revet koblinger millioner av poster har.
/// </summary>
public sealed class AreaRefreshService(
    IAreaSource kilde,
    ArtskartDbContext db,
    AreaMirrorOptions innstillinger,
    ILogger<AreaRefreshService> logger)
{
    public async Task<AreaRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        var iKilden = await kilde.CountAsync(cancellationToken);

        logger.LogInformation(
            "Speiler {Antall} områder fra {Kilde}", iKilden, kilde.Describe());

        if (iKilden == 0)
        {
            // TOM KILDE ER EN FEIL, IKKE ET TOMT REGISTER — samme begrunnelse som for
            // datakildene. Et tomt områderegister ville gjort hele områdefilteret stille
            // virkningsløst.
            throw new InvalidOperationException(
                $"Områderegisteret i {kilde.Describe()} er tomt. Uten områder blir "
                + "LocationAreas tomt og områdefilteret virkningsløst; dette er en feil i "
                + "tilkoblingen, ikke et tomt register.");
        }

        int nye = 0, endrede = 0, geometriEndret = 0, lest = 0;
        var sisteId = 0;
        var nyeDokumenter = new List<AreaDocument>();

        while (true)
        {
            var bunt = await kilde.ReadBatchAsync(sisteId, innstillinger.BatchSize, cancellationToken);

            if (bunt.Count == 0) break;

            lest += bunt.Count;
            sisteId = bunt[^1].Id;

            var ider = bunt.Select(x => x.Id).ToArray();

            var eksisterende = await db.Set<Area>()
                .Where(x => ider.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

            foreach (var dokument in bunt)
            {
                if (eksisterende.TryGetValue(dokument.Id, out var rad))
                {
                    // GEOMETRIENDRINGEN MÅ SIES FRA OM. LocationAreas bygges av
                    // publiseringen per node, ikke globalt, så en endret områdegeometri
                    // gjør koblingene til eksisterende lokaliteter foreldet UTEN at noe
                    // oppdager det. Svalbard-omleggingen sto for 99 460 av 99 473
                    // LocationAreas-avvik i riggen — det er denne klassen feil.
                    var geometriErNy = !GeometriErLik(rad.WktPolygon, dokument.WktPolygon);
                    var varGjeldende = rad.IsCurrent;

                    Kopier(dokument, rad);

                    if (db.Entry(rad).State == EntityState.Modified) endrede++;

                    if (geometriErNy || varGjeldende != dokument.IsCurrent)
                    {
                        geometriEndret++;

                        logger.LogWarning(
                            "Område {Id} «{Navn}» (Fid {Fid}) har endret {Hva}. LocationAreas "
                            + "for eksisterende lokaliteter er nå foreldet og rettes først når "
                            + "nodene importeres om.",
                            rad.Id, dokument.Name, dokument.Fid,
                            geometriErNy ? "geometri" : "IsCurrent");
                    }
                }
                else
                {
                    // ID-ENE MÅ BEVARES, OG DA KAN IKKE EF SETTE DEM INN.
                    // `Area.Id` er en identity-kolonne, så EF utelater kolonnen helt og
                    // lar basen tildele en ny. Men id-ene er ikke en detalj:
                    // `LocationAreas`, `ObservationEntityIndex`, `HistoricalAreaLocation`
                    // og frontendens områdefilter peker på dem. Nye områder settes derfor
                    // inn med rå SQL under IDENTITY_INSERT, slik publiseringen også gjør
                    // det for geometri.
                    nyeDokumenter.Add(dokument);
                    nye++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);

            if (nyeDokumenter.Count > 0)
            {
                await SettInnAsync(nyeDokumenter, cancellationToken);
                nyeDokumenter.Clear();
            }

            // Endringssporingen holder geometriene i live ellers — 82 MB samlet.
            db.ChangeTracker.Clear();

            logger.LogInformation("Speilet {Lest} av {Totalt} områder", lest, iKilden);
        }

        logger.LogInformation(
            "Områdene er speilet: {Lest} lest, {Nye} nye, {Endrede} endret, "
            + "{GeometriEndret} med endret geometri eller IsCurrent.",
            lest, nye, endrede, geometriEndret);

        return new AreaRefreshResult(kilde.Describe(), lest, nye, endrede, geometriEndret);
    }

    /// <summary>
    /// Setter inn nye områder med id-ene fra kilden.
    ///
    /// GEOMETRIEN SENDES SOM WKB og bygges med <c>geometry::STGeomFromWKB(@wkb, @srid)</c>
    /// — samme vei <c>PublishSql</c> gjør det, og den som slipper en avhengighet til
    /// <c>Microsoft.SqlServer.Types</c>.
    ///
    /// SRID-EN TAS FRA GEOMETRIEN, ikke fra en konstant her: kilden har satt den, og
    /// <c>SqlAreaSource</c> er stedet valget hører.
    /// </summary>
    private async Task SettInnAsync(List<AreaDocument> områder, CancellationToken cancellationToken)
    {
        foreach (var område in områder)
        {
            var srid = område.WktPolygon?.SRID ?? ImportStagingSchema.Srid;

            await db.Database.ExecuteSqlRawAsync("""
                SET IDENTITY_INSERT dbo.Area ON;

                INSERT INTO dbo.Area
                    (Id, DocumentId, Fid, Name, AreaTypeId, ParentFid, SyncDateTime, Bbox,
                     TimeStamp, IsCurrent, ZoomLevel, WktPolygon,
                     ObservationCount, CreatedAt, UpdatedAt, IsDeleted)
                VALUES
                    ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7},
                     {8}, {9}, {10},
                     CASE WHEN {11} IS NULL THEN NULL ELSE geometry::STGeomFromWKB({11}, {12}).MakeValid() END,
                     NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);

                SET IDENTITY_INSERT dbo.Area OFF;
                """,
                [
                    område.Id, område.DocumentId, område.Fid, område.Name, område.AreaTypeId,
                    område.ParentFid, område.SyncDateTime, område.Bbox,
                    område.TimeStamp, område.IsCurrent, område.ZoomLevel,
                    // NULL, IKKE DBNull.Value: EF Core har ingen typemapping for
                    // DBNull og kaster paa den. Parameteren blir DBNull uansett.
                    område.WktPolygon?.AsBinary()!,
                    srid
                ]);
        }
    }

    /// <summary>
    /// Feltene kilden og entiteten deler. <c>ObservationCount</c> og
    /// <c>Id</c> er bevisst utenfor.
    /// </summary>
    private static void Kopier(AreaDocument fra, Area til)
    {
        til.DocumentId = fra.DocumentId;
        til.Fid = fra.Fid;
        til.Name = fra.Name;
        til.AreaTypeId = fra.AreaTypeId;
        til.ParentFid = fra.ParentFid;
        til.SyncDateTime = fra.SyncDateTime;
        til.Bbox = fra.Bbox;
        til.TimeStamp = fra.TimeStamp;
        til.IsCurrent = fra.IsCurrent;
        til.ZoomLevel = fra.ZoomLevel;
        til.WktPolygon = fra.WktPolygon;
// Centroid settes IKKE: den er en beregnet kolonne, [WktPolygon].[STCentroid]().
        // SQL Server avviser et forsok paa aa skrive den — testen fanget det.
        til.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Om to geometrier er samme flate.
    ///
    /// IKKE BYTE-SAMMENLIGNING PÅ WKB. Det var første forsøk, og testen avslørte det:
    /// samme rektangel bygget av NetTopologySuite og av
    /// <c>geometry::STGeomFromText</c> gir ulike bytes — ringretning og startpunkt kan
    /// avvike. Hver kjøring ville da rapportert «endret geometri» for alle 4 224
    /// områdene, og advarselen om foreldet <c>LocationAreas</c> hadde blitt støy ingen
    /// leser.
    ///
    /// KONVOLUTTEN FØRST, SÅ TOPOLOGIEN. <c>EqualsTopologically</c> er det riktige
    /// svaret men dyrt på store flater; en billig avvisning på
    /// <c>EnvelopeInternal</c> tar de aller fleste faktiske endringene først.
    /// </summary>
    private static bool GeometriErLik(Geometry? a, Geometry? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;

        if (!a.EnvelopeInternal.Equals(b.EnvelopeInternal)) return false;

        return a.EqualsTopologically(b);
    }
}

/// <param name="Source">Hvor dataene kom fra.</param>
/// <param name="Read">Områder lest fra kilden.</param>
/// <param name="Added">Områder som ikke fantes før.</param>
/// <param name="Changed">Områder der minst ett felt fikk ny verdi.</param>
/// <param name="GeometryChanged">
/// Områder der geometrien eller <c>IsCurrent</c> endret seg. Hvert av dem gjør
/// <c>LocationAreas</c> foreldet for lokaliteter som alt er importert.
/// </param>
public sealed record AreaRefreshResult(
    string Source,
    int Read,
    int Added,
    int Changed,
    int GeometryChanged);
