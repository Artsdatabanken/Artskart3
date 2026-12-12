namespace Artskart3.Infrastructure.Maintenance;

/// <summary>
/// Setningene som fyller <c>ObservationCount</c>-kolonnene. Port av Artskart 2s
/// <c>dbo.updateObservationCounts</c> og de åtte prosedyrene den kaller.
///
/// KOLONNENE LESES ALT AV ARTSKART 3. <c>LookupRepository</c> henter dem, men
/// ingenting skriver dem — så tallene grensesnittet viser i dag er arvet fra dumpen og
/// står stille (åpent spørsmål 7.2 punkt 7).
///
/// TOMME RADER FÅR <c>NULL</c>, IKKE 0. En rad uten observasjoner skal ende uten verdi:
/// <c>NULL</c> betyr «ingen observasjoner», og det er <c>NULL</c> grensesnittet er
/// skrevet for.
///
/// ÉN SETNING PER TABELL, OG DET ER FOR BRUKERNE. Oppslagstabellene ble tidligere
/// nullstilt i én setning og fylt i den neste, og den dyre skanningen lå MELLOM dem.
/// Basen kjører med <c>READ_COMMITTED_SNAPSHOT</c>, så nullstillingen ble synlig så
/// snart den committet — og grensesnittet viste tomme fasettall gjennom hele
/// tellingen, som for <c>Area</c> er minutter over 64 millioner rader.
///
/// En <c>LEFT JOIN</c> gir samme sluttilstand: rader uten treff får <c>t.Antall</c> =
/// <c>NULL</c>, akkurat som nullstillingen ga dem. Men nå skjer alt i én implisitt
/// transaksjon, så leserne ser de gamle tallene til de nye er ferdige. Skanningen er
/// like dyr; den er bare ikke lenger synlig.
///
/// <c>Taxon</c> KOMMER DIT PÅ EN ANNEN VEI. Den har seks kolonner og en kumulativ løkke
/// som må lese sine egne delresultater for å summere oppover hierarkiet, så én setning
/// er umulig. Den regner i stedet hele veien i en mellomtabell og skriver til
/// <c>dbo.Taxon</c> i én avsluttende <c>UPDATE</c>. Samme egenskap, annen mekanikk.
///
/// DETTE ER ETTERARBEID, IKKE DEL AV IMPORTEN. Hver setning skanner hele
/// <c>Observation</c>, så de hører i en egen jobb etter importen (plan 4.5 punkt 12).
/// </summary>
public static class ObservationCountSql
{
    /// <summary>
    /// Den laveste taksonrangen den kumulative løkken begynner på.
    ///
    /// ARTSKART 2 BRUKER 24, OG DET ER EN FEIL. Rangene går til 26 (<c>form</c> er 25,
    /// <c>notSet</c> er 26), så taksoner på rang 25 og 26 får aldri satt sine kumulative
    /// tall — og bidrar dermed heller ikke til forfedrenes. Målt 14. oktober 2026:
    /// 807 observasjoner ligger på et rang-25-takson og er usynlige i de kumulative
    /// tallene oppover. Ingen ligger på rang 26.
    ///
    /// Porten beholder 24, fordi en retting endrer tall som er publisert. Å sette den
    /// til 26 er en linje — men det er en beslutning om data, ikke om kode.
    /// </summary>
    public const int CumulativeStartRank = 24;

    /// <summary>
    /// Målene i den rekkefølgen Artskart 2 oppdaterer dem. Rekkefølgen betyr ingenting
    /// for resultatet — ingen av dem leser en annens kolonne — men den gjør loggen
    /// sammenlignbar med Artskart 2s.
    /// </summary>
    public static IReadOnlyList<CountTarget> Targets { get; } =
    [
        new("Area", Area),
        new("BasisOfRecord", BasisOfRecord),
        new("Category", Category),
        new("Organization", Organization),
        new("Behavior", Behavior),
        new("Tag", Tag),
        new("TaxonGroup", TaxonGroup),
        new("Taxon", Taxon)
    ];

    /// <summary>
    /// Områder: én observasjon teller i hvert område lokaliteten ligger i.
    ///
    /// JOINEN GÅR DIREKTE PÅ <c>LocationId</c>, slik Artskart 2 gjør det — ikke via
    /// <c>Location</c>. Resultatet er det samme, og dette er én join mindre over 61 M
    /// rader.
    ///
    /// TELLER OGSÅ IKKE-GJELDENDE OMRÅDER. <c>ObservationEntityIndex</c> filtrerer på
    /// <c>IsCurrent = 1</c>, men denne gjør ikke det — et historisk fylke får altså et
    /// tall her, men er ikke søkbart. Dagens oppførsel.
    /// </summary>
    private static string Area => """
        UPDATE a SET a.ObservationCount = t.Antall
        FROM dbo.Area a
        LEFT JOIN (
            SELECT la.AreaId, COUNT_BIG(1) AS Antall
            FROM dbo.Observation o
            INNER JOIN dbo.LocationAreas la ON la.LocationId = o.LocationId
            GROUP BY la.AreaId
        ) t ON t.AreaId = a.Id;
        """;

    private static string BasisOfRecord => """
        UPDATE b SET b.ObservationCount = t.Antall
        FROM dbo.BasisOfRecord b
        LEFT JOIN (
            SELECT BasisOfRecordId, COUNT_BIG(1) AS Antall
            FROM dbo.Observation GROUP BY BasisOfRecordId
        ) t ON t.BasisOfRecordId = b.Id;
        """;

    private static string Category => """
        DECLARE @CategoryTypeId int = (SELECT Id FROM dbo.CategoryType WHERE Name = N'Fremmedart' AND IsDeleted = 0);

        UPDATE c SET c.ObservationCount = t.Antall
        FROM dbo.Category c
        LEFT JOIN (
            SELECT CategoryId, COUNT_BIG(1) AS Antall
            FROM dbo.Observation WHERE CategoryId IS NOT NULL GROUP BY CategoryId
        ) t ON t.CategoryId = c.Id
        WHERE @CategoryTypeId IS NULL OR c.CategoryTypeId <> @CategoryTypeId;
        """ + "\n" + AlienSpeciesCategory;

    internal const string AlienSpeciesCategory = """
        ;WITH CategoryCount AS
        (
            SELECT idx.AlienSpeciesCategoryId AS CategoryId,
                   COUNT_BIG(DISTINCT idx.ObservationId) AS ObservationCount
            FROM dbo.ObservationEntityIndex idx
            INNER JOIN dbo.Observation observation ON observation.Id = idx.ObservationId
            WHERE idx.AlienSpeciesCategoryId > 0
              AND idx.HiddenByAnnotation = 0
              AND observation.IsDeleted = 0
            GROUP BY idx.AlienSpeciesCategoryId
        )
        UPDATE category
        SET category.ObservationCount = COALESCE(counts.ObservationCount, 0),
            category.UpdatedAt = SYSUTCDATETIME()
        FROM dbo.Category category
        LEFT JOIN CategoryCount counts ON counts.CategoryId = category.Id
        WHERE category.CategoryTypeId = @CategoryTypeId
          AND category.IsDeleted = 0;
        """;

    /// <summary>
    /// Organisasjoner. HER MÅTTE PORTEN VELGE: Artskart 2 teller via
    /// <c>OrganizationRelation</c>, én rad per observasjon og organisasjon. Tabellen
    /// finnes ikke i Artskart 3 — den er erstattet av <c>Observation.InstitutionOrgId</c>,
    /// <c>Observation.DatasetOrgId</c> og <c>ObservationProject</c>.
    ///
    /// Summen er de tre kildene slått sammen, og <c>DISTINCT</c> sørger for at en
    /// organisasjon som er både utgiver og datasett for samme post teller én gang. Det
    /// er samme semantikk som relasjonstabellen hadde.
    /// </summary>
    private static string Organization => """
        UPDATE org SET org.ObservationCount = t.Antall
        FROM dbo.Organization org
        LEFT JOIN (
            SELECT OrgId, COUNT_BIG(1) AS Antall
            FROM (
                SELECT DISTINCT o.Id AS ObservationId, o.InstitutionOrgId AS OrgId
                FROM dbo.Observation o WHERE o.InstitutionOrgId IS NOT NULL
                UNION
                SELECT DISTINCT o.Id, o.DatasetOrgId
                FROM dbo.Observation o WHERE o.DatasetOrgId IS NOT NULL
                UNION
                SELECT DISTINCT p.ObservationId, p.ProjectOrgId
                FROM dbo.ObservationProject p
            ) kilder
            GROUP BY OrgId
        ) t ON t.OrgId = org.Id;
        """;

    private static string Behavior => """
        UPDATE b SET b.ObservationCount = t.Antall
        FROM dbo.Behavior b
        LEFT JOIN (
            SELECT ob.BehaviorId, COUNT_BIG(1) AS Antall
            FROM dbo.ObservationBehaviors ob GROUP BY ob.BehaviorId
        ) t ON t.BehaviorId = b.Id;
        """;

    private static string Tag => """
        UPDATE g SET g.ObservationCount = t.Antall
        FROM dbo.Tag g
        LEFT JOIN (
            SELECT ot.TagId, COUNT_BIG(1) AS Antall
            FROM dbo.ObservationTags ot GROUP BY ot.TagId
        ) t ON t.TagId = g.Id;
        """;

    private static string TaxonGroup => """
        UPDATE tg SET tg.ObservationCount = t.Antall
        FROM dbo.TaxonGroup tg
        LEFT JOIN (
            SELECT TaxonGroupId, COUNT_BIG(1) AS Antall
            FROM dbo.Observation WHERE TaxonGroupId IS NOT NULL GROUP BY TaxonGroupId
        ) t ON t.TaxonGroupId = tg.Id;
        """;

    /// <summary>
    /// Taksoner: seks kolonner. De tre første er rene tellinger, de tre siste er
    /// kumulative og summeres nedenfra og opp gjennom <c>ParentTaxonId</c>.
    ///
    /// UKE OG DØGN REGNES FRA <c>DateTimeCollected</c>, ikke fra importtidspunktet. Et
    /// datasett med gamle funn gir derfor 0 uansett hvor nylig det ble importert — det
    /// er «samlet inn siste uke», ikke «ny i basen».
    ///
    /// TIDEN ER UTC HER, <c>GETDATE()</c> I ARTSKART 2. På et sju dagers vindu er
    /// forskjellen en time eller to i kanten, og UTC er det Artskart 3 bruker ellers.
    ///
    /// LØKKEN GÅR OPPOVER FRA <see cref="CumulativeStartRank"/>: et takson får sitt eget
    /// tall pluss summen av barnas kumulative tall, så barna må være ferdige først.
    ///
    /// REGNES I <c>#tx</c> OG SKRIVES I ÉN SETNING TIL SLUTT. De andre sju tabellene
    /// klarer seg med en <c>LEFT JOIN</c>, men denne kan ikke: løkken må lese sine egne
    /// delresultater for å summere oppover, og gjorde den det mot <c>dbo.Taxon</c>,
    /// ville leserne sett 24 runder med halvferdige kumulative tall. Mellomtabellen
    /// flytter hele regnestykket ut av syne, og den avsluttende <c>UPDATE</c>-en er det
    /// ene øyeblikket noe endrer seg.
    ///
    /// SEMANTIKKEN ER UENDRET, og de to tilfellene er ulike med vilje: de tre rene
    /// tellingene ender <c>NULL</c> når taksonet ikke har funn, mens de kumulative
    /// ender <c>0</c> — <c>ISNULL(...,0)</c> i løkken. Et takson med rang utenfor
    /// 1–<see cref="CumulativeStartRank"/> røres aldri av løkken og beholder
    /// <c>NULL</c> i alle tre kumulative kolonner.
    /// </summary>
    private static string Taxon =>
        $"""
         IF OBJECT_ID('tempdb..#tx') IS NOT NULL DROP TABLE #tx;

         SELECT t.Id, t.ParentTaxonId, t.TaxonRankId,
                Obs    = CAST(NULL AS int), Uke    = CAST(NULL AS int), Dogn    = CAST(NULL AS int),
                KumObs = CAST(NULL AS int), KumUke = CAST(NULL AS int), KumDogn = CAST(NULL AS int)
         INTO #tx
         FROM dbo.Taxon t;

         CREATE UNIQUE CLUSTERED INDEX IX_tx ON #tx (Id);
         CREATE INDEX IX_tx_forelder ON #tx (ParentTaxonId);
         CREATE INDEX IX_tx_rang ON #tx (TaxonRankId);

         UPDATE x SET x.Obs = k.Antall
         FROM #tx x
         LEFT JOIN (
             SELECT TaxonId, COUNT_BIG(1) AS Antall
             FROM dbo.Observation WHERE TaxonId IS NOT NULL GROUP BY TaxonId
         ) k ON k.TaxonId = x.Id;

         UPDATE x SET x.Uke = k.Antall
         FROM #tx x
         LEFT JOIN (
             SELECT TaxonId, COUNT_BIG(1) AS Antall
             FROM dbo.Observation
             WHERE TaxonId IS NOT NULL
               AND DateTimeCollected >= DATEADD(DAY, -7, SYSUTCDATETIME())
             GROUP BY TaxonId
         ) k ON k.TaxonId = x.Id;

         UPDATE x SET x.Dogn = k.Antall
         FROM #tx x
         LEFT JOIN (
             SELECT TaxonId, COUNT_BIG(1) AS Antall
             FROM dbo.Observation
             WHERE TaxonId IS NOT NULL
               AND DateTimeCollected >= DATEADD(DAY, -1, SYSUTCDATETIME())
             GROUP BY TaxonId
         ) k ON k.TaxonId = x.Id;

         DECLARE @rang INT = {CumulativeStartRank};

         WHILE @rang >= 1
         BEGIN
             UPDATE x SET
                 x.KumObs = ISNULL(x.Obs, 0)
                     + ISNULL((SELECT SUM(b.KumObs) FROM #tx b
                               WHERE b.ParentTaxonId = x.Id AND b.KumObs IS NOT NULL), 0),
                 x.KumUke = ISNULL(x.Uke, 0)
                     + ISNULL((SELECT SUM(b.KumUke) FROM #tx b
                               WHERE b.ParentTaxonId = x.Id AND b.KumUke IS NOT NULL), 0),
                 x.KumDogn = ISNULL(x.Dogn, 0)
                     + ISNULL((SELECT SUM(b.KumDogn) FROM #tx b
                               WHERE b.ParentTaxonId = x.Id AND b.KumDogn IS NOT NULL), 0)
             FROM #tx x
             WHERE x.TaxonRankId = @rang;

             SET @rang = @rang - 1;
         END;

         UPDATE t SET
             t.ObservationCount                 = x.Obs,
             t.WeeklyObservationCount           = x.Uke,
             t.DailyObservationCount            = x.Dogn,
             t.CumulativeObservationCount       = x.KumObs,
             t.WeeklyCumulativeObservationCount = x.KumUke,
             t.DailyCumulativeObservationCount  = x.KumDogn
         FROM dbo.Taxon t
         INNER JOIN #tx x ON x.Id = t.Id;

         DROP TABLE #tx;
         """;
}

/// <summary>
/// Én tabell som skal få oppdaterte tellinger.
/// </summary>
/// <param name="Table">Tabellnavnet, som også er navnet i loggen.</param>
/// <param name="Sql">Setningene som fyller den.</param>
public sealed record CountTarget(string Table, string Sql);
