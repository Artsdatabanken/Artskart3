using Artskart3.Core.Application.Areas;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Areas;

/// <summary>
/// Holder verneområdene i <c>Area</c> oppdatert mot Miljødirektoratets tjeneste.
/// Se plan 4.12.10.
///
/// HELE SETTET HENTES HVER GANG, og det er et bevisst valg. Kilden har ingen
/// `lastEditDate`, ingen `ChangeTracking` og ingen redigeringsdato blant feltene — de to
/// datofeltene som finnes er `vernedato` og `foerstegangVernet`, og de endrer seg ikke
/// når et navn rettes eller en grense justeres. Endringer kan derfor bare oppdages ved å
/// sammenligne innhold. Målt kostnad: 37 sider, 124 MB, 83 sekunder.
///
/// FJERNEDE OMRÅDER SLETTES IKKE. De merkes <c>IsCurrent = false</c>. En observasjon kan
/// peke på et område som er opphevet, og Artskart 2 beholder historiske områder —
/// 696 192 historiske koblinger i gullsettet.
///
/// SIDE FOR SIDE. Tjenesten leverer 124 MB; hele settet skal ikke ligge i minnet.
/// Geometrien skrives per side, og først når alle sidene er lest avgjøres hvilke
/// områder som er forsvunnet.
/// </summary>
public sealed class ProtectedAreaRefreshService
{
    private readonly IProtectedAreaSource _kilde;
    private readonly ArtskartDbContext _db;
    private readonly ProtectedAreaOptions _oppsett;
    private readonly ILogger<ProtectedAreaRefreshService> _logger;

    public ProtectedAreaRefreshService(
        IProtectedAreaSource kilde,
        ArtskartDbContext db,
        ProtectedAreaOptions oppsett,
        ILogger<ProtectedAreaRefreshService> logger)
    {
        _kilde = kilde;
        _db = db;
        _oppsett = oppsett;
        _logger = logger;
    }

    public async Task<ProtectedAreaRefreshResult> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var tidspunkt = DateTime.UtcNow;

        // Nøkkelen er Fid. Bare verneområder leses — de andre områdetypene har en annen
        // kilde og skal ikke røres her.
        var eksisterende = await _db.Areas
            .Where(x => x.AreaTypeId == _oppsett.AreaTypeId)
            .ToDictionaryAsync(x => x.Fid, cancellationToken);

        var resultat = new ProtectedAreaRefreshResult();
        var sett = new HashSet<string>(StringComparer.Ordinal);

        await foreach (var side in _kilde.ReadAllAsync(cancellationToken))
        {
            foreach (var omraade in side)
            {
                sett.Add(omraade.Fid);

                if (eksisterende.TryGetValue(omraade.Fid, out var rad))
                {
                    if (Oppdater(rad, omraade, tidspunkt)) resultat.Endret++;
                }
                else
                {
                    _db.Areas.Add(Nytt(omraade, tidspunkt));
                    resultat.Nye++;
                }

                resultat.Lest++;
            }

            await _db.SaveChangesAsync(cancellationToken);
        }

        // SIKRING MOT Å TOMME TABELLEN. Svarte tjenesten med null områder, er det en
        // feil hos den og ikke et vedtak om å oppheve alt vern i Norge. Da skal
        // ingenting merkes historisk.
        if (resultat.Lest == 0)
        {
            _logger.LogWarning("Verneområder: kilden ga ingen områder. Ingenting er endret.");
            return resultat;
        }

        foreach (var (fid, rad) in eksisterende)
        {
            if (sett.Contains(fid) || !rad.IsCurrent) continue;

            rad.IsCurrent = false;
            rad.SyncDateTime = tidspunkt;
            resultat.Historiske++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Verneområder: {Lest} lest, {Nye} nye, {Endret} endret, {Historiske} merket historisk",
            resultat.Lest, resultat.Nye, resultat.Endret, resultat.Historiske);

        return resultat;
    }

    /// <summary>
    /// Skriver bare når noe faktisk er ulikt, slik at <c>SyncDateTime</c> forteller når
    /// området sist ENDRET seg og ikke når jobben sist kjørte.
    ///
    /// Geometrien sammenlignes med <c>EqualsExact</c>. Koordinatene er rundet til to
    /// desimaler på begge sider, så en eksakt sammenligning er riktig her — og den er
    /// langt billigere enn <c>EqualsTopologically</c> på polygoner med tusenvis av
    /// punkter.
    ///
    /// SRID SAMMENLIGNES OGSÅ, og det er ikke pirk: <c>EqualsExact</c> ser bare på
    /// koordinatene. En rad som ligger merket 32633 fra før ville derfor beholdt
    /// merkelappen for alltid, siden tallene er de samme. Og blandede SRID-er i samme
    /// tabell er nettopp det som gjør geometriene ubrukelige: SQL Server reprojiserer
    /// aldri for geometry-typen, så en romlig operasjon mellom 25833 og 32633 gir NULL
    /// — ikke en feilmelding. Se Scripts/RelabelGeometrySrid.sql.
    /// </summary>
    private static bool Oppdater(Area rad, ProtectedArea kilde, DateTime tidspunkt)
    {
        var endret = false;

        if (rad.Name != kilde.Name)
        {
            rad.Name = kilde.Name;
            endret = true;
        }

        if (rad.Bbox != kilde.Bbox)
        {
            rad.Bbox = kilde.Bbox;
            endret = true;
        }

        if (rad.WktPolygon is null
            || rad.WktPolygon.SRID != kilde.Geometry.SRID
            || !rad.WktPolygon.EqualsExact(kilde.Geometry))
        {
            rad.WktPolygon = kilde.Geometry;
            rad.Centroid = kilde.Geometry.Centroid;
            endret = true;
        }

        if (!rad.IsCurrent)
        {
            rad.IsCurrent = true;
            endret = true;
        }

        if (endret) rad.SyncDateTime = tidspunkt;

        return endret;
    }

    private Area Nytt(ProtectedArea kilde, DateTime tidspunkt) => new()
    {
        Fid = kilde.Fid,
        Name = kilde.Name,
        AreaTypeId = _oppsett.AreaTypeId,
        ZoomLevel = _oppsett.ZoomLevel,
        WktPolygon = kilde.Geometry,
        Centroid = kilde.Geometry.Centroid,
        Bbox = kilde.Bbox,
        IsCurrent = true,
        SyncDateTime = tidspunkt,
        TimeStamp = tidspunkt,

        // Artskart 2 setter DocumentId til "Areas/vern_{Fid}". Beholdt for å kunne
        // spore raden tilbake til kilden.
        DocumentId = "Areas/vern_" + kilde.Fid,

        // Verneområder har ingen forelder i områdehierarkiet. Kolonnen er ikke
        // nullable, så tom streng er verdien Artskart 2 også ender på.
        ParentFid = string.Empty
    };
}

/// <summary>Hva kjøringen gjorde. Returneres for logging og for testene.</summary>
public sealed class ProtectedAreaRefreshResult
{
    public int Lest { get; set; }
    public int Nye { get; set; }
    public int Endret { get; set; }
    public int Historiske { get; set; }
}
