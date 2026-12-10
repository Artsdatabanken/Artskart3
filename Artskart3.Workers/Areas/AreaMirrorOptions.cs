namespace Artskart3.Workers.Areas;

/// <summary>
/// Oppsett for speilingen av områderegisteret.
///
/// KILDEN ER EN EKSISTERENDE ARTSKART 3-INDEKS, IKKE RAVENDB OG IKKE ARTSKART 2.
///
/// Ikke Raven: <c>AreasImporter</c> i Artskart 2 leser derfra (<c>QueryAreas()</c> er
/// <c>session.Query&lt;Area&gt;()</c>), men den kopien avviker fra det som faktisk står i
/// indeksen i dag. Å speile derfra ville endret områdetilknytningen vi alt har målt
/// gullsettet mot — Svalbard-omleggingen alene sto for 99 460 av 99 473
/// <c>LocationAreas</c>-avvik. Raven-kopien må ryddes først, og det hører til steget der
/// RavenDB fjernes.
///
/// Og ikke Artskart 2s SQL-indeks heller, selv om det var min første antagelse:
/// <c>ZoomLevel</c> FINNES IKKE I <c>Area</c> DER. Kolonnen er lagt til av Artskart 3
/// (<c>20260521090624_UpDateAreaEntity</c>) og fylt av en datamigrasjon
/// (<c>20260616074830_UpdateAreaZoomLevels</c>) som squashen fjernet — så speilingen er
/// nå det som bærer den verdien videre. Peker du <c>ConnectionStrings:AreaSourceIndex</c>
/// på en A2-base, feiler lesingen på manglende kolonne.
///
/// Målt: A2s base har 4 345 områder mot vår 4 224, og de to har dessuten ulik kollasjon
/// (<c>SQL_Latin1_General_CP1_CI_AS</c> mot <c>Danish_Norwegian_CI_AS</c>).
///
/// MIDLERTIDIG. Den varige kilden er en henting fra Kartverket og Miljødirektoratet, på
/// linje med <c>ProtectedAreaRefreshJob</c>. Det hører til harvest.
/// </summary>
public sealed class AreaMirrorOptions
{
    public const string SectionName = "AreaMirror";

    /// <summary>
    /// Hvor mange områder som leses og skrives per runde.
    ///
    /// LITE MED VILJE. 4 224 områder bærer 82 MB geometri, og hele settet i
    /// endringssporingen samtidig er både tregt og minnekrevende.
    /// </summary>
    public int BatchSize { get; init; } = 200;

    /// <summary>
    /// Kjør speilingen som et steg i den nattlige importen.
    ///
    /// AV SOM STANDARD, samme begrunnelse som for datakildene og taksonomien:
    /// paritetsriggen har sine egne områder i gullbasene, og en speiling midt i en måling
    /// ville flyttet grunnlaget.
    /// </summary>
    public bool RefreshBeforeImport { get; init; }
}
