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
    /// MÅ DEKKE NODE 1010, og det er grunnen til at den ikke er 999. Artskart 2 kaller
    /// <c>GetDataSourcesById(Enumerable.Range(1, 999))</c> i <c>CoreArtskartService</c>,
    /// og speilingen kopierte det tallet — men de kallene lister GbifIpt-kilder for
    /// harvest, ikke nodene importen skal kjøre. Node 1010 er spesialbehandlet overalt
    /// ellers i Artskart 2 (<c>locationID</c>-nøkkelen, sensitivitetsreglene,
    /// <c>HarvestContext</c>) og faller utenfor 1–999.
    ///
    /// MÅLT: node 1010 har 37 389 034 observasjoner, altså 96 % av hele datasettet. Med
    /// 999 havnet den aldri i <c>DataSource</c>, og en full kjøring uten
    /// <c>Import:Nodes</c> ville hoppet over nesten alle dataene og meldt seg ferdig.
    /// Registeret ga 503 rader mot de 504 dokumentasjonen oppgir — differansen var denne.
    ///
    /// 1 100 GIR MARGIN. Kontrollert mot Raven: 1010 finnes, og ingenting mellom 1000 og
    /// 2000 ellers. Hvert hundre id-er koster to oppslag med <c>BatchSize</c> 50, så
    /// margin er billig. Den varige løsningen er å liste samlingen framfor å gjette et
    /// tak — <c>streams/docs?startsWith=</c> er nå bevist å virke gjennom
    /// taksonomispeilingen.
    /// </summary>
    public int MaxNodeId { get; init; } = 1100;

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
