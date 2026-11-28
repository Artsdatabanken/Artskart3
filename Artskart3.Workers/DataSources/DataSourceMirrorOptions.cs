namespace Artskart3.Workers.DataSources;

/// <summary>
/// Oppsett for speilingen av datakilderegisteret fra Artskart 2s RavenDB.
///
/// MIDLERTIDIG, SOM TAKSONOMISPEILINGEN. Registeret eies av Artskart 2 gjennom
/// overgangen og redigeres der. Når Artskart 3 tar over, fjernes RavenDB og dataene lever
/// i SQL Server — da forsvinner denne mappen, ikke bare innstillingene.
///
/// EGEN SEKSJON OG IKKE GJENBRUK AV <c>Taxonomy</c>. Det er samme server og samme
/// database i dag, men å henge datakildene på taksonomiens oppsett ville koblet to ting
/// som skal skrus av uavhengig av hverandre.
/// </summary>
public sealed class DataSourceMirrorOptions
{
    public const string SectionName = "DataSourceMirror";

    /// <summary>RavenDB-serveren. Artskart 2 kjører på port 8181, ikke 8080.</summary>
    public string BaseAddress { get; init; } = "http://localhost:8181/";

    /// <summary>
    /// Databasen. <c>DefaultDatabase=Artskart2Core</c> i Artskart 2s
    /// <c>ravenDbCore</c>-tilkoblingsstreng.
    /// </summary>
    public string Database { get; init; } = "Artskart2Core";

    /// <summary>Samlingen. Dokument-id-ene er <c>SourceDataBases/{id}</c>.</summary>
    public string Collection { get; init; } = "SourceDataBases";

    /// <summary>
    /// Høyeste node-id som slås opp.
    ///
    /// ARTSKART 2 GJØR DET SAMME: <c>GetDataSourcesById(Enumerable.Range(1, 999))</c> i
    /// både <c>LoadNodes</c> og <c>GetNewNodes</c>. Registeret har ingen indeks å liste
    /// fra som vi har bevis for virker, så id-ene slås opp direkte — se
    /// <see cref="RavenDataSourceSource"/> for hvorfor.
    /// </summary>
    public int MaxNodeId { get; init; } = 999;

    /// <summary>
    /// Hvor mange id-er som slås opp per forespørsel. Raven tar flere <c>id=</c> i samme
    /// kall, men en URL med 999 av dem er for lang.
    /// </summary>
    public int BatchSize { get; init; } = 50;

    public int TimeoutSeconds { get; init; } = 120;

    /// <summary>
    /// Kjør speilingen som første steg i den nattlige importen.
    ///
    /// AV SOM STANDARD, FOR RIGGENS SKYLD — samme begrunnelse som
    /// <c>Taxonomy:RefreshBeforeImport</c>. Gullbasene har sine egne 442
    /// <c>DataSource</c>-rader, satt opp node for node av
    /// <c>09-LeggTilNodeIGullsett.sql</c>. Speilte vi over dem midt i en paritetsmåling,
    /// ville grunnlaget flyttet seg under føttene.
    ///
    /// I DRIFT MÅ DEN PÅ. Uten rader i <c>DataSource</c> logger importen «Ingen noder å
    /// importere» og gjør ingenting.
    /// </summary>
    public bool RefreshBeforeImport { get; init; }
}
