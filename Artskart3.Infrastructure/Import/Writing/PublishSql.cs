namespace Artskart3.Infrastructure.Import.Writing;

/// <summary>
/// Setningene som flytter en staging-runde inn i de ekte tabellene. Alle er
/// sett-baserte: én setning per tabell, ikke én per post.
///
/// KOLONNELISTENE GENERERES FRA <see cref="ImportStagingSchema"/>, mens formen på hver
/// setning står skrevet ut. Da kan ikke listene drive fra kolonnekartet, og
/// <c>MERGE</c>-ene er fortsatt mulige å lese.
///
/// REKKEFØLGEN ER LASTBÆRENDE: lokaliteter før observasjoner, fordi observasjonen
/// peker på lokaliteten; observasjoner før barna, fordi barna slås opp på
/// <c>Observation.Id</c>.
///
/// BARNERADENE SLÅS OPP PÅ <c>ProxyId</c>. Det er mulig fordi nøkkelen er unik — målt
/// over alle 61 052 216 observasjoner — og det sparer en <c>MERGE ... OUTPUT</c> med
/// etterfølgende kobling på nye Id-er.
///
/// TRE TABELLER BEHANDLES ANNERLEDES ENN PLANENS «DELETE + INSERT»:
///
/// <list type="bullet">
/// <item><c>Location</c> og <c>Observation</c> er <c>MERGE</c>, fordi radene har
/// identiteter andre rader peker på.</item>
/// <item><c>MediaFile</c> DIFFES, fordi raden bærer tilstand importen ikke eier:
/// <c>Image</c> (den nedlastede filen), <c>Downloaded</c>, <c>InDownloadqueue</c> og
/// <c>DownloadRetryCount</c>. Slettet og satt inn på nytt ville hver reimport kastet
/// alle nedlastede bilder og lagt dem i kø igjen. Artskart 2 differ dem på
/// <c>Origin</c>, og det gjør denne også.</item>
/// </list>
/// </summary>
public static class PublishSql
{
    /// <summary>Tidspunktet runden regnes som skrevet på.</summary>
    public const string NowParameter = "@now";

    /// <summary>SRID-en geometriene bygges med.</summary>
    public const string SridParameter = "@srid";

    /// <summary>
    /// Om sensitivitetskontrollene skal handheves. 0 bare for tester som skriver rader
    /// uten a kjore stegkjeden — se <c>ObservationWriterOptions.EnforceSensitivityContract</c>.
    /// </summary>
    public const string MaskingRequiredParameter = "@maskeringKreves";

    /// <summary>
    /// Kolonner i kartet som ikke er kolonner i måltabellen — publiseringen gjør dem om
    /// til noe annet.
    /// </summary>
    private const string ProxyId = "ProxyId";

    private const string LinkedProxyId = "LinkedProxyId";

    private const string LookupId = "LookupId";

    /// <summary>Folger med staging for kontrollene, men er ingen kolonne i dbo.Observation.</summary>
    private const string SensitivityAction = "SensitivityAction";

    private const string GeometryWkb = "GeometryWkb";

    /// <summary>
    /// Setningene i den rekkefølgen de skal kjøres, med et navn til logg og feilmelding.
    /// </summary>
    public static IReadOnlyList<PublishStep> Steps { get; } = Bygg();

    /// <summary>Hele publiseringen som én skriptstreng. Til logging og tester.</summary>
    public static string FullScript => string.Join("\n\n", Steps.Select(x => x.Sql));

    private static List<PublishStep> Bygg() =>
    [
        new("Kontroll", Kontroll),
        new("Slettet", Slettet),
        new("Location", Location),
        new("LocationAreas", LocationAreas),
        new("Observation", Observation),
        new("ObservationDetails", ObservationDetails),
        new("ObservationTags", Koblingstabell("ObservationTags", "TagId")),
        new("ObservationTaxons", Koblingstabell("ObservationTaxons", "TaxonId")),
        new("ObservationBehaviors", Koblingstabell("ObservationBehaviors", "BehaviorId")),
        new("ObservationProject", Koblingstabell("ObservationProject", "ProjectOrgId")),
        new("MediaFile", MediaFile),
        new("ObservationError", ObservationError),
        new("ObservationLink", ObservationLink),
        new("SensitiveObservationData", SensitiveObservationData)
    ];

    /// <summary>
    /// To ting som aldri skal kunne skje, og som ellers ville ført til stille tap:
    /// en observasjon uten identitet blir ikke koblet til noe, og to med samme identitet
    /// får <c>MERGE</c> til å feile med en melding ingen forstår (feil 8672).
    /// </summary>
    private static string Kontroll => """
        IF EXISTS (SELECT 1 FROM #stg_Observation WHERE ProxyId IS NULL OR ProxyId = '')
        BEGIN
            THROW 50001, 'Staging inneholder observasjoner uten ProxyId.', 1;
        END;

        IF EXISTS (SELECT ProxyId FROM #stg_Observation GROUP BY ProxyId HAVING COUNT(*) > 1)
        BEGIN
            -- MELDINGEN MÅ NAVNGI VERDIEN. Den gamle sa at det fantes en dublett,
            -- men ikke hvilken. Node 106, 10. november 2026: fem forklaringer ble
            -- undersøkt og utelukket - versaler, blanktegn i OccurenceId, blanktegn
            -- i CatalogNumber, manglende steg i kjeden, feil stegrekkefølge - uten
            -- at noen av dem passet. Diagnosen sto fast fordi dataene ikke var med.
            --
            -- VARIANTER ER DET AVGJØRENDE TALLET. ProxyId-kolonnen er CI_AS, så
            -- GROUP BY her er versal- og blanktegnsnøytral, mens HashSet-et i
            -- ImportCheckUniqueIdStep er ordinalt. Er varianter = 1, er strengene
            -- byte-identiske, og da SKULLE steget fanget dem - feilen ligger da
            -- oppstrøms, ikke i sammenligningen. Er varianter > 1, er det en
            -- kollasjonsforskjell, og tegn/bytes viser hvilken.
            DECLARE @dubletter nvarchar(max) = N'';

            SELECT @dubletter = @dubletter
                 + N' | [' + d.ProxyId + N'] x' + CAST(d.Antall AS nvarchar(10))
                 + N' varianter=' + CAST(d.Varianter AS nvarchar(10))
                 + N' tegn=' + CAST(d.MinTegn AS nvarchar(10)) + N'-' + CAST(d.MaksTegn AS nvarchar(10))
                 + N' bytes=' + CAST(d.MinBytes AS nvarchar(10)) + N'-' + CAST(d.MaksBytes AS nvarchar(10))
            FROM (SELECT TOP (5) ProxyId,
                         COUNT(*) AS Antall,
                         COUNT(DISTINCT CONVERT(varbinary(510), ProxyId)) AS Varianter,
                         MIN(LEN(ProxyId)) AS MinTegn, MAX(LEN(ProxyId)) AS MaksTegn,
                         MIN(DATALENGTH(ProxyId)) AS MinBytes, MAX(DATALENGTH(ProxyId)) AS MaksBytes
                  FROM #stg_Observation
                  GROUP BY ProxyId HAVING COUNT(*) > 1
                  ORDER BY COUNT(*) DESC) d;

            -- VARIANTENE I BYTES, MED KILDEFELTENE. Gruppesammendraget alene holdt
            -- ikke: for node 106 sa det varianter=2 og tegn=34-35, men et sok i
            -- cachen fant ingen to poster med kollasjonslike OccurrenceID. Da er
            -- bytene det eneste som avgjor hva som faktisk skiller de to.
            DECLARE @varianter nvarchar(max) = N'';

            -- GRUPPER PAA BYTES, IKKE PAA STRENGEN. Forste utgave brukte SELECT
            -- DISTINCT paa ProxyId/CatalogNumber/OccurrenceId - og DISTINCT bruker
            -- kollasjonen, saa de to radene ble slaatt sammen til en. Da viste
            -- meldingen bare en variant: nettopp sammenslaaingen vi leter etter.
            -- CONVERT til varbinary gjor sammenligningen byte-eksakt.
            SELECT @varianter = STRING_AGG(CAST(s.Linje AS nvarchar(max)), N'')
            FROM (SELECT TOP (6)
                         N' // proxy=' + CONVERT(varchar(max), g.ProxyBytes, 2)
                       + N' occ=' + CONVERT(varchar(max), g.OccBytes, 2)
                       + N' cat=[' + ISNULL(MAX(g.CatalogNumber), N'(null)') + N']'
                       + N' x' + CAST(COUNT(*) AS nvarchar(10)) AS Linje
                  FROM (SELECT CONVERT(varbinary(510), ProxyId) AS ProxyBytes,
                               CONVERT(varbinary(510), OccurrenceId) AS OccBytes,
                               CatalogNumber
                        FROM #stg_Observation
                        WHERE ProxyId IN (SELECT ProxyId FROM #stg_Observation
                                          GROUP BY ProxyId HAVING COUNT(*) > 1)) g
                  GROUP BY g.ProxyBytes, g.OccBytes) s;

            DECLARE @feil50002 nvarchar(2048) =
                N'Staging inneholder samme ProxyId mer enn en gang:'
                + LEFT(ISNULL(@dubletter, N' (sammendrag mangler)'), 700)
                + LEFT(ISNULL(@varianter, N' (varianter mangler)'), 1200);

            THROW 50002, @feil50002, 1;
        END;

        IF EXISTS (SELECT LookupId FROM #stg_Location GROUP BY LookupId HAVING COUNT(*) > 1)
        BEGIN
            THROW 50003, 'Staging inneholder samme LookupId mer enn en gang.', 1;
        END;

        -- SENSITIVITETSKONTRAKTEN, mekanisme 3 av tre (plan 4.10.5): «Ingen rad skal
        -- kunne na dbo.Observation uten at et SensitivityVerdict er beregnet for den, og
        -- ingen rad med Tag 10 skal kunne na dbo.Observation uten at koordinat,
        -- presisjon, dato og lokalitet er redigert. Brytes kontrakten, rulles
        -- publiseringen tilbake.»
        --
        -- De to andre mekanismene er typen (SensitivityVerdict er et pakrevd felt med
        -- Uavklart som standardverdi) og steget som utforer redigeringen. Denne er den
        -- siste linjen: databasen nekter a ta imot.
        --
        -- SPERREN ER BETINGET av @maskeringKreves, som folger
        -- ObservationWriterOptions.EnforceSensitivityContract. Den er pa som standard.
        -- Flagget finnes for tester som skriver rader uten a kjore stegkjeden: da star
        -- hver rad som Uavklart, og kontrollen ville stoppet alt.
        IF @maskeringKreves = 1
        BEGIN
            IF EXISTS (SELECT 1 FROM #stg_Observation WHERE SensitivityAction = 0)
            BEGIN
                THROW 50004, 'Staging inneholder observasjoner uten sensitivitetsvurdering. Sensitivitetssteget har ikke kjort.', 1;
            END;

            -- EN REDIGERT RAD MA HA EN RAD I SensitiveObservationData — det er der
            -- originalen ligger. Mangler den, er maskeringen irreversibel.
            --
            -- BADE 2 OG 3. Skjul (3) utfores som maskering med 50 km-rute, slik Artskart
            -- 2 gjor det, sa den har samme krav som Masker (2). Et tidligere utkast
            -- avviste skjulte poster i steget, og da sto det en egen kontroll her som
            -- nektet a publisere dem i det hele tatt (THROW 50007). Den var feil da
            -- steget begynte a maskere dem: den avviste nettopp de radene som skulle
            -- skrives. Kostet en halv gullsettkjoring.
            IF EXISTS (
                SELECT 1 FROM #stg_Observation o
                WHERE o.SensitivityAction IN (2, 3)
                  AND NOT EXISTS (SELECT 1 FROM #stg_SensitiveObservationData s
                                  WHERE s.ProxyId = o.ProxyId))
            BEGIN
                THROW 50005, 'Staging inneholder maskerte observasjoner uten originaldata i SensitiveObservationData.', 1;
            END;

            -- Og den MA vaere merket. Uten Tag 10 ser raden umaskert ut for alt som
            -- leser indeksen.
            IF EXISTS (
                SELECT 1 FROM #stg_Observation o
                WHERE o.SensitivityAction IN (2, 3)
                  AND NOT EXISTS (SELECT 1 FROM #stg_ObservationTags t
                                  WHERE t.ProxyId = o.ProxyId AND t.TagId = 10))
            BEGIN
                THROW 50006, 'Staging inneholder maskerte observasjoner uten Tag 10.', 1;
            END;

            -- EN REDIGERT RAD SKAL IKKE HA SAMME KOORDINAT SOM ORIGINALEN. Det er den
            -- eneste kontrollen som faktisk ser etter lekkasjen, og ikke bare etter at
            -- bokforingen stemmer: er ost/nord uendret, har grovningen ikke skjedd.
            --
            -- Unntaket er posten uten koordinat. Den nullstilles til (0, 0) i begge
            -- kolonnene, og da ER de like — uten at noe lekker.
            IF EXISTS (
                SELECT 1 FROM #stg_Observation o
                JOIN #stg_SensitiveObservationData s ON s.ProxyId = o.ProxyId
                WHERE o.SensitivityAction IN (2, 3)
                  AND o.East = s.East AND o.North = s.North
                  AND NOT (o.East = 0 AND o.North = 0))
            BEGIN
                THROW 50007, 'Staging inneholder maskerte observasjoner med originalkoordinaten i behold.', 1;
            END;
        END;
        """;

    /// <summary>
    /// Finner identiteter databasen ikke kan skille fra hverandre, og peker ut hvilken
    /// byteform som beholdes. Returnerer ingen rader når alt er i orden.
    ///
    /// KJØRES FØR TRANSAKSJONEN, ikke som et publiseringssteg. Da er det ingenting å
    /// rulle tilbake, og kalleren kan ta posten ut av bunten og publisere runden på
    /// nytt uten at noe er skrevet.
    ///
    /// HVORFOR `GROUP BY ProxyId` IKKE ER BYTE-EKSAKT: kolonnens kollasjon avgjør, og i
    /// <c>SQL_Latin1_General_CP1_CI_AS</c> er «æ» en ekspansjon av «ae». Katalognumrene
    /// `AM-334ae-2012` og `AM-334æ-2012` havner derfor i samme gruppe enda de er to
    /// forskjellige observasjoner. I <c>Danish_Norwegian_CI_AS</c>, som produksjon
    /// bruker, oppstår kollisjonen ikke. Se ForskjellerAK2OgAK3.md kapittel 7d og 7h.
    ///
    /// `Byteformer > 1` SKILLER DE TO TILFELLENE. Er det bare én byteform i gruppen, er
    /// det en ekte dublett — og den skulle <c>ImportCheckUniqueIdStep</c> fanget. Da
    /// returneres ingenting her, og vakten i <see cref="Kontroll"/> ruller tilbake, som
    /// den skal: det er en feil oppstrøms, ikke et kollasjonsutslag.
    ///
    /// VINNEREN ER FØRST I BYTEREKKEFØLGE, og valget er vilkårlig med vilje. Postene er
    /// ikke dubletter, så ingen av dem er «feil». Kravet er bare at utfallet er det
    /// samme hver gang, slik at en ommåling gir samme svar.
    /// </summary>
    public static string DuplicateIdentityQuery => """
        WITH rader AS (
            SELECT ProxyId, CONVERT(varbinary(510), ProxyId) AS Bytes
            FROM #stg_Observation),
        varianter AS (
            SELECT ProxyId,
                   Bytes,
                   COUNT(*) AS Rader,
                   COUNT(*) OVER (PARTITION BY ProxyId) AS Byteformer,
                   ROW_NUMBER() OVER (PARTITION BY ProxyId ORDER BY Bytes) AS Rad
            FROM rader
            GROUP BY ProxyId, Bytes)
        SELECT v.ProxyId,
               CONVERT(varchar(max), v.Bytes, 2) AS Hex,
               v.Rader,
               CASE WHEN v.Rad = 1 THEN 1 ELSE 0 END AS ErVinner
        FROM varianter v
        WHERE v.Byteformer > 1
        ORDER BY v.ProxyId, v.Rad;
        """;

    /// <summary>
    /// Lokalitetene. <c>MERGE</c> på <c>LookupId</c>, som har <c>IX_LookupId</c>.
    ///
    /// GEOMETRIEN BYGGES HER, av WKB-en staging bærer, med SRID som parameter.
    ///
    /// MAKEVALID REPRODUSERER ARTSKART 2. Et omriss fra kilden kan være topologisk
    /// ugyldig — selvkryssende ringer, gjentatte punkter — og Artskart 2 reparerer det
    /// før lagring. Paritetsriggen målte at `MakeValid()` på Artskart 3s ureparerte
    /// geometri er **byte-identisk** med det Artskart 2 har lagret, i alle 39 tilfellene
    /// på gullsett medium.
    ///
    /// Den kalles ubetinget, og det er trygt: på de 1 918 geometriene som alt var
    /// gyldige er `MakeValid()` byte-identisk no-op — målt, ikke antatt. Et betinget
    /// kall ville krevd `STIsValid()` først, og det er to kall i stedet for ett.
    ///
    /// UTEN DEN BLIR KOLONNEN `GeometryTypeId` ULESBAR. Den er beregnet og kaller
    /// `STGeometryType()`, som kaster på en ugyldig instans — og feilen feller hele
    /// spørringen, ikke bare raden. Én ugyldig geometri gjør dermed `GeometryTypeId`
    /// uleselig for hele tabellen.
    ///
    /// <c>TimeStamp</c> er lokalitetens eget tidsstempel og settes hver gang raden
    /// røres, som i Artskart 2.
    /// </summary>
    private static string Location =>
        $"""
         MERGE dbo.Location WITH (HOLDLOCK) AS t
         USING (
             SELECT {Kolonner(ImportStagingSchema.Location, GeometryWkb)},
                    Geometry = CASE WHEN GeometryWkb IS NULL THEN NULL
                                    ELSE geometry::STGeomFromWKB(GeometryWkb, {SridParameter}).MakeValid() END
             FROM #stg_Location
         ) AS s ON t.LookupId = s.LookupId
         WHEN MATCHED THEN UPDATE SET
             {Tilordninger(ImportStagingSchema.Location, LookupId, GeometryWkb)},
             t.Geometry = s.Geometry,
             t.TimeStamp = {NowParameter},
             t.UpdatedAt = {NowParameter},
             t.IsDeleted = 0,
             t.DeletedAt = NULL
         WHEN NOT MATCHED THEN INSERT (
             {Kolonner(ImportStagingSchema.Location, GeometryWkb)}, Geometry, TimeStamp, CreatedAt, UpdatedAt, IsDeleted
         ) VALUES (
             {Prefikset(ImportStagingSchema.Location, "s", GeometryWkb)}, s.Geometry,
             {NowParameter}, {NowParameter}, {NowParameter}, 0
         );
         """;

    /// <summary>
    /// Områdene lokaliteten ligger i, for lokalitetene i runden.
    ///
    /// DIFFES, OG ENDRINGENE NOTERES I <c>#EndredeLokaliteter</c>. En lokalitet deles av
    /// alle observasjonene med samme nøkkel, også dem fra tidligere bunter og andre
    /// runder. Får lokaliteten andre områder, må indeksen bygges om for alle de
    /// observasjonene, ikke bare for rundens — det gjør
    /// <see cref="DerivedTableSql"/> ut fra denne tabellen.
    /// </summary>
    private static string LocationAreas => """
        DROP TABLE IF EXISTS #EndredeLokaliteter;
        CREATE TABLE #EndredeLokaliteter (LocationId INT NOT NULL);

        DELETE la
        OUTPUT deleted.LocationId INTO #EndredeLokaliteter (LocationId)
        FROM dbo.LocationAreas la
        INNER JOIN dbo.Location l ON l.Id = la.LocationId
        INNER JOIN #stg_Location s ON s.LookupId = l.LookupId
        WHERE NOT EXISTS (SELECT 1 FROM #stg_LocationAreas n
                          WHERE n.LookupId = s.LookupId AND n.AreaId = la.AreaId);

        INSERT INTO dbo.LocationAreas (LocationId, AreaId)
        OUTPUT inserted.LocationId INTO #EndredeLokaliteter (LocationId)
        SELECT DISTINCT l.Id, s.AreaId
        FROM #stg_LocationAreas s
        INNER JOIN dbo.Location l ON l.LookupId = s.LookupId
        WHERE NOT EXISTS (SELECT 1 FROM dbo.LocationAreas la
                          WHERE la.LocationId = l.Id AND la.AreaId = s.AreaId);
        """;

    /// <summary>
    /// Observasjonene. <c>MERGE</c> på <c>ProxyId</c>.
    ///
    /// LOKALITETEN LØSES OPP HER: traff bufferet, bærer staging <c>LocationId</c>
    /// direkte; ellers slås den opp på <c>LookupId</c> i raden <c>Location</c>-steget
    /// nettopp skrev.
    ///
    /// EN POST SOM KOMMER TILBAKE BLIR LEVENDE IGJEN. <c>IsDeleted</c> og
    /// <c>DeletedAt</c> nullstilles på treff: står posten i cachen nå, er den ikke
    /// slettet.
    /// </summary>
    private static string Observation =>
        $"""
         MERGE dbo.Observation WITH (HOLDLOCK) AS t
         USING (
             SELECT {Prefikset(ImportStagingSchema.Observation, "stg", LookupId, "LocationId", SensitivityAction)},
                    LocationId = COALESCE(stg.LocationId, l.Id)
             FROM #stg_Observation stg
             LEFT JOIN dbo.Location l ON l.LookupId = stg.LookupId
         ) AS s ON t.ProxyId = s.ProxyId
         WHEN MATCHED THEN UPDATE SET
             {Tilordninger(ImportStagingSchema.Observation, ProxyId, LookupId, SensitivityAction)},
             t.UpdatedAt = {NowParameter},
             t.IsDeleted = 0,
             t.DeletedAt = NULL
         WHEN NOT MATCHED THEN INSERT (
             {Kolonner(ImportStagingSchema.Observation, LookupId, SensitivityAction)}, CreatedAt, UpdatedAt, IsDeleted
         ) VALUES (
             {Prefikset(ImportStagingSchema.Observation, "s", LookupId, SensitivityAction)},
             {NowParameter}, {NowParameter}, 0
         );
         """;

    /// <summary>
    /// Detaljradene. Samme Id som observasjonen — tabellene er delt, ikke relatert — så
    /// <c>MERGE</c> går på <c>Id</c>.
    /// </summary>
    private static string ObservationDetails =>
        $"""
         MERGE dbo.ObservationDetails WITH (HOLDLOCK) AS t
         USING (
             SELECT o.Id, {Prefikset(ImportStagingSchema.ObservationDetails, "stg", ProxyId)}
             FROM #stg_ObservationDetails stg
             INNER JOIN dbo.Observation o ON o.ProxyId = stg.ProxyId
         ) AS s ON t.Id = s.Id
         WHEN MATCHED THEN UPDATE SET
             {Tilordninger(ImportStagingSchema.ObservationDetails, ProxyId)},
             t.UpdatedAt = {NowParameter},
             t.IsDeleted = 0,
             t.DeletedAt = NULL
         WHEN NOT MATCHED THEN INSERT (
             Id, {Kolonner(ImportStagingSchema.ObservationDetails, ProxyId)}, CreatedAt, UpdatedAt, IsDeleted
         ) VALUES (
             s.Id, {Prefikset(ImportStagingSchema.ObservationDetails, "s", ProxyId)},
             {NowParameter}, {NowParameter}, 0
         );
         """;

    /// <summary>
    /// En ren koblingstabell: <c>(ObservationId, verdi)</c> uten egen tilstand. Da er
    /// sletting og ny innsetting billigere enn en diff, og utfallet er det samme.
    ///
    /// SLETTINGEN ER PÅ ALLE OBSERVASJONENE I RUNDEN, ikke bare på de som har rader i
    /// staging — en post som har mistet den siste taggen sin skal også miste raden.
    /// </summary>
    /// <summary>
    /// Fjerner radene for identitetene i <c>#stg_Slettet</c> — postene som er
    /// slettemerket i cachen.
    ///
    /// REKKEFØLGEN ER FREMMEDNØKLENE, ikke en preferanse. Fem av barnetabellene har
    /// <c>ON DELETE CASCADE</c> og forsvinner av seg selv: <c>ObservationBehaviors</c>,
    /// <c>ObservationError</c>, <c>ObservationProject</c>, <c>ObservationTags</c> og
    /// <c>ObservationTaxons</c>. De fem her har det ikke, og må bort først.
    ///
    /// <c>ObservationLink</c> MÅ RYDDES I BEGGE RETNINGER. Tabellen har to
    /// fremmednøkler mot <c>Observation</c> — <c>ObservationId</c> og
    /// <c>LinkedObservationId</c> — så lenker en annen post til den vi sletter, blokkerer
    /// nøkkelen slettingen. Det er den ene som er lett å gå glipp av.
    ///
    /// <c>ObservationEntityIndex</c> og <c>ObservationTaxonHierarchy</c> har ingen
    /// fremmednøkkel i det hele tatt, bare en <c>ObservationId</c>-kolonne. Da sier
    /// databasen ingenting om de blir stående, og en foreldet indeksrad gir et treff i
    /// søket på en observasjon som ikke finnes.
    ///
    /// STEGET KOMMER FØR INNSETTINGENE. Cachen kan ha både en slettemerket og en levende
    /// rad med samme identitet — da er den levende dagens tilstand, og en innsetting
    /// etterpå skal vinne. Motsatt rekkefølge ville slettet en post som nettopp ble
    /// skrevet.
    ///
    /// IDENTITETER SOM IKKE FINNES, TAS UT FØRST. Cachen kan ha hundretusener av
    /// slettemerkede rader som aldri har vært i index, og hver setning under ville da
    /// gått mot alle tabellene for ingenting: node 26 brukte 1 081 s på å slette 0 av
    /// 268 000, 7.12.2026.
    /// </summary>
    private static string Slettet =>
        """
        DELETE s
        FROM #stg_Slettet s
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Observation o WHERE o.ProxyId = s.ProxyId);

        IF EXISTS (SELECT 1 FROM #stg_Slettet)
        BEGIN

        DELETE l
        FROM dbo.ObservationLink l
        INNER JOIN dbo.Observation o
            ON o.Id = l.ObservationId OR o.Id = l.LinkedObservationId
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE d
        FROM dbo.SensitiveObservationData d
        INNER JOIN dbo.Observation o ON o.Id = d.ObservationId
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE m
        FROM dbo.MediaFile m
        INNER JOIN dbo.Observation o ON o.Id = m.Observation_Id
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE i
        FROM dbo.ObservationEntityIndex i
        INNER JOIN dbo.Observation o ON o.Id = i.ObservationId
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE h
        FROM dbo.ObservationTaxonHierarchy h
        INNER JOIN dbo.Observation o ON o.Id = h.ObservationId
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE d
        FROM dbo.ObservationDetails d
        INNER JOIN dbo.Observation o ON o.Id = d.Id
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        DELETE o
        FROM dbo.Observation o
        INNER JOIN #stg_Slettet s ON s.ProxyId = o.ProxyId;

        END;
        """;

    /// <summary>
    /// SLETTINGEN HAR LÅST REKKEFØLGE: staging → <c>IX_Observation_ProxyId</c> → nøkkelen.
    /// Uten hint valgte optimereren 7.12.2026 å skanne hele <c>ObservationBehaviors</c>
    /// (17 M rader) og lese staging-heapen én gang per rad, og omtolkningen fikk
    /// tidsavbrudd på en bunt med 961 poster.
    /// </summary>
    private static string Koblingstabell(string tabell, string verdikolonne) =>
        $"""
         DELETE c
         FROM #stg_Observation s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId
         INNER JOIN dbo.{tabell} c ON c.ObservationId = o.Id
         OPTION (FORCE ORDER, LOOP JOIN);

         INSERT INTO dbo.{tabell} (ObservationId, {verdikolonne})
         SELECT DISTINCT o.Id, s.{verdikolonne}
         FROM #stg_{tabell} s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId;
         """;

    /// <summary>
    /// Mediefilene, diffet på <c>Origin</c> i tre setninger.
    ///
    /// RADEN BÆRER TILSTAND IMPORTEN IKKE EIER: <c>Image</c> er den nedlastede filen, og
    /// <c>Downloaded</c>, <c>InDownloadqueue</c> og <c>DownloadRetryCount</c> er
    /// nedlastingskøens. Derfor oppdateres bare de tre feltene kilden faktisk eier, og
    /// bare rader som er borte fra kilden slettes. Artskart 2 gjør det samme i
    /// <c>Observation.UpdateFrom</c>.
    ///
    /// SAMMENLIGNINGEN AV <c>Origin</c> er uten hensyn til bokstavstørrelse og
    /// etterfølgende mellomrom, fordi SQL Servers standardkollasjon er det. Artskart 2
    /// kaller <c>ToLowerInvariant().Trim()</c> på begge sider for å få det samme.
    /// </summary>
    private static string MediaFile =>
        $"""
         UPDATE m SET
             m.License = s.License,
             m.RightsHolder = s.RightsHolder,
             m.Description = s.Description,
             m.MediaFileTypeId = s.MediaFileTypeId,
             m.UpdatedAt = {NowParameter},
             m.IsDeleted = 0,
             m.DeletedAt = NULL
         FROM dbo.MediaFile m
         INNER JOIN dbo.Observation o ON o.Id = m.Observation_Id
         INNER JOIN #stg_MediaFile s ON s.ProxyId = o.ProxyId AND s.Origin = m.Origin;

         DELETE m
         FROM dbo.MediaFile m
         INNER JOIN dbo.Observation o ON o.Id = m.Observation_Id
         INNER JOIN #stg_Observation b ON b.ProxyId = o.ProxyId
         WHERE NOT EXISTS (
             SELECT 1 FROM #stg_MediaFile s
             WHERE s.ProxyId = o.ProxyId AND s.Origin = m.Origin
         );

         INSERT INTO dbo.MediaFile (
             Observation_Id, Origin, MediaFileTypeId, License, RightsHolder, Description,
             Size, Downloaded, InDownloadqueue, DownloadRetryCount,
             CreatedAt, UpdatedAt, IsDeleted
         )
         SELECT o.Id, s.Origin, s.MediaFileTypeId, s.License, s.RightsHolder, s.Description,
                0, 0, 0, 0,
                {NowParameter}, {NowParameter}, 0
         FROM #stg_MediaFile s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId
         WHERE NOT EXISTS (
             SELECT 1 FROM dbo.MediaFile m
             WHERE m.Observation_Id = o.Id AND m.Origin = s.Origin
         );
         """;

    /// <summary>
    /// Feilradene. De beskriver denne kjøringen av denne posten, så de settes opp på
    /// nytt hver gang.
    /// </summary>
    private static string ObservationError =>
        $"""
         DELETE e
         FROM dbo.ObservationError e
         INNER JOIN dbo.Observation o ON o.Id = e.ObservationId
         INNER JOIN #stg_Observation s ON s.ProxyId = o.ProxyId;

         INSERT INTO dbo.ObservationError (
             ObservationId, ValidationCode, ErrorContext, AnnotationId,
             DateTimeModified, CreatedAt, UpdatedAt, IsDeleted
         )
         SELECT o.Id, s.ValidationCode, s.ErrorContext, s.AnnotationId,
                {NowParameter}, {NowParameter}, {NowParameter}, 0
         FROM #stg_ObservationError s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId;
         """;

    /// <summary>
    /// Koblinger til andre observasjoner.
    ///
    /// <c>LinkedObservationId</c> BLIR <c>NULL</c> NÅR DEN ANDRE POSTEN IKKE FINNES, og
    /// det er ikke en feil: den kan ligge i en senere bunt, eller i en node som ikke er
    /// importert. Referansen står da igjen i <c>Remarks</c>, som er den eneste veien
    /// tilbake til hva kilden mente.
    /// </summary>
    private static string ObservationLink =>
        $"""
         DELETE lnk
         FROM dbo.ObservationLink lnk
         INNER JOIN dbo.Observation o ON o.Id = lnk.ObservationId
         INNER JOIN #stg_Observation s ON s.ProxyId = o.ProxyId;

         INSERT INTO dbo.ObservationLink (
             ObservationId, LinkedObservationId, Remarks, CreatedAt, UpdatedAt, IsDeleted
         )
         SELECT o.Id, lo.Id, s.Remarks, {NowParameter}, {NowParameter}, 0
         FROM #stg_ObservationLink s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId
         LEFT JOIN dbo.Observation lo ON lo.ProxyId = s.LinkedProxyId;
         """;

    /// <summary>
    /// De umaskerte verdiene for sensitive observasjoner. Én rad per observasjon, og
    /// den utledes av posten hver gang — så sletting og ny innsetting er riktig.
    ///
    /// TABELLEN HAR INGEN REVISJONSKOLONNER, i motsetning til de andre.
    /// </summary>
    private static string SensitiveObservationData =>
        $"""
         DELETE sd
         FROM dbo.SensitiveObservationData sd
         INNER JOIN dbo.Observation o ON o.Id = sd.ObservationId
         INNER JOIN #stg_Observation s ON s.ProxyId = o.ProxyId;

         INSERT INTO dbo.SensitiveObservationData (
             ObservationId, {Kolonner(ImportStagingSchema.SensitiveObservationData, ProxyId, GeometryWkb)}, Geometry
         )
         SELECT o.Id, {Prefikset(ImportStagingSchema.SensitiveObservationData, "s", ProxyId, GeometryWkb)},
                CASE WHEN s.GeometryWkb IS NULL THEN NULL
                     ELSE geometry::STGeomFromWKB(s.GeometryWkb, {SridParameter}) END
         FROM #stg_SensitiveObservationData s
         INNER JOIN dbo.Observation o ON o.ProxyId = s.ProxyId;
         """;

    /// <summary>
    /// Lokalitets-Id-ene for runden, slik de kan føres inn i
    /// <c>LocationIdCache</c> og spare neste bunt for å skrive dem igjen.
    /// </summary>
    public const string SelectLocationIds = """
        SELECT l.LookupId, l.Id
        FROM dbo.Location l
        INNER JOIN #stg_Location s ON s.LookupId = l.LookupId;
        """;

    // --- Kolonnelister fra kartet ------------------------------------------

    private static string Kolonner(IStagingTable tabell, params string[] utenom) =>
        string.Join(", ", Navn(tabell, utenom).Select(x => $"[{x}]"));

    private static string Prefikset(IStagingTable tabell, string prefiks, params string[] utenom) =>
        string.Join(", ", Navn(tabell, utenom).Select(x => $"{prefiks}.[{x}]"));

    private static string Tilordninger(IStagingTable tabell, params string[] utenom) =>
        string.Join(",\n    ", Navn(tabell, utenom).Select(x => $"t.[{x}] = s.[{x}]"));

    private static IEnumerable<string> Navn(IStagingTable tabell, string[] utenom) =>
        tabell.Columns.Select(x => x.Name).Where(x => !utenom.Contains(x, StringComparer.Ordinal));
}

/// <summary>
/// Én setning i publiseringen, med et navn som havner i loggen og i feilmeldingen om
/// den feiler.
/// </summary>
public sealed record PublishStep(string Name, string Sql);
