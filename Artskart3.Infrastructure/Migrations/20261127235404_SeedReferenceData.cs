using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Referansedataene en tom database ikke kan klare seg uten.
///
/// HVORFOR DEN FINNES. <c>InitialBaseline</c> er generert fra EF-modellen og inneholder
/// derfor bare SKJEMA. Alt som lå som data i den gamle kjeden på 81 migrasjoner ville
/// ellers forsvunnet i stillhet, og det er mer enn man tror:
///
/// <list type="bullet">
/// <item><c>AreaType</c> — seks rader. Ingen migrasjon seedet dem; de var arvet fra
/// Artskart 2s base. MEN <c>20261015111151_RequireOceanAreaForCoordinates</c> satte
/// <c>IsRequired = 1</c> på havområde (Id 4), og den verdien står fortsatt som 0 i
/// Artskart3IndexProdLikeTestMigrations. Kopierte vi tabellen derfra, ville kravet
/// vært tapt.</item>
/// <item><c>BasisOfRecord</c> — fjorten rader, og bare DNA-typene (16–18) hadde en
/// migrasjon. De elleve andre var arvet. Uten dem matcher
/// <c>ImportBasisOfRecordStep</c> nesten ingenting, og uten <c>-1 unrecognised</c>
/// finnes ikke raden ukjente verdier skrives til i det hele tatt.</item>
/// <item><c>ProsessEngineHistory</c>, <c>Tag</c>, <c>MediaFileType</c> — se
/// begrunnelsene under hver blokk. Alle tre er harde stopp for importen.</item>
/// <item><c>CategoryType</c> og <c>Category</c> — to og femten rader, arvet uten
/// migrasjon. Disse feller INGENTING: <c>CategoryId</c> blir bare null på hver post,
/// og loggen sier «Lastet 0 kategorier» i én linje per kjøring. Det er den farligste
/// varianten, for importen melder suksess.</item>
/// <item><c>MapLayer</c> — tre migrasjoner, replayet i opprinnelig rekkefølge.</item>
/// </list>
///
/// VERDIENE ER LEST UT AV Artskart3IndexProdLikeTestMigrations, ikke funnet opp — med
/// unntak av <c>CategoryType</c> og <c>Category</c>, som er hentet fra Artskart 2.
/// Skrivemåtene er gjengitt ORDRETT, inkludert «Restricted areaa» og «Ocean areaa» med
/// dobbel a, og den etterfølgende kommaen i <c>unknown,</c>. Det er skrivefeil i kilden,
/// men de står i produksjon — å rette dem her ville vært en udokumentert dataendring.
///
/// IDEMPOTENT. Hver innsetting er vaktet på nøkkel, så migrasjonen kan kjøres mot en base
/// som alt har radene.
/// </summary>
public partial class SeedReferenceData : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // --- AreaType -------------------------------------------------------
        //
        // SYSUTCDATETIME() INLINE OG IKKE EN VARIABEL. Hver Sql-blokk er en egen
        // kommando under `database update`, men `migrations script` — som efbundle og
        // utrullingen bruker — slaar dem sammen til EN batch. Fem DECLARE @naa ble da
        // «The variable name has already been declared», og bundtet var ubrukelig.
        //
        // IsRequired styrer hvilke områdetyper en post MÅ treffe for å bli godtatt.
        // Id 4 står med 1 her, slik RequireOceanAreaForCoordinates satte den.
        migrationBuilder.Sql("""
            INSERT INTO dbo.AreaType (Id, Name, IsRequired, CategoryName, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, v.IsRequired, v.CategoryName, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'Municipality',                     CAST(1 AS bit), N'Political boundary'),
                (2, N'County',                           CAST(1 AS bit), N'Political boundary'),
                (3, N'Restricted Area',                  CAST(0 AS bit), N'Restricted areaa'),
                (4, N'Ocean Area',                       CAST(1 AS bit), N'Ocean areaa'),
                (5, N'Norway''s marine areas',           CAST(0 AS bit), N'Political boundary'),
                (6, N'Svalbard, Bjornoya and Jan Mayen', CAST(1 AS bit), N'Political boundary')
            ) AS v(Id, Name, IsRequired, CategoryName)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.AreaType a WHERE a.Id = v.Id);
            """);

        // --- BasisOfRecord --------------------------------------------------
        //
        // VARIANTENE ER HOVEDSAKEN. Kildene skriver funntypen på alle slags vis, og
        // listen er det som gjør at «preserved_specimen», «specimen» og
        // «specimen/still image» alle treffer samme rad. Kommaseparert — se
        // IReferenceValueRegistry for hvorfor Behavior bruker pipe i stedet.
        migrationBuilder.Sql("""
            INSERT INTO dbo.BasisOfRecord (Id, Name, Description, Variants, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, v.Description, v.Variants, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (-1, N'unrecognised', N'', N'unknown,'),
                (1, N'objekt', N'Preserved Specimen', N'preservedspecimen,seed,specimen,collected specimen,specimen, dead,preserved specimen,preserved_specimen,specimen/still image'),
                (2, N'observasjon', N'Observasjon', N'observasjon,observation,observations,observation, dead,obs. from car,obs. from boat,occurrence,sportegn,spor'),
                (5, N'assessment', N'Sakkyndig vurdering', N'assessment,local opinion,expert opinion,distribution'),
                (6, N'litteratur', N'Litteratur', N'publication,literature'),
                (10, N'fossil_specimen', N'Fossil Specimen', N'fossil,fossil_specimen,fossilspecimen'),
                (11, N'machine_observation', N'Machine Observation', N'machineobservation,machine_observation'),
                (12, N'living_specimen', N'Living Specimen', N'living organism,livingspecimen,living_specimen,living specimen'),
                (13, N'materialsample', N'Material Sample', N'materialsample,material_sample,material_citation'),
                (14, N'humanobservation', N'Human Observasjon', N'humanobservation,human_observation,still image'),
                (15, N'carcassobservation', N'Carcass Observation', N'carcass_observation,carcassobservation'),
                (16, N'dna', N'DNA', N'dna,DNA'),
                (17, N'edna', N'eDNA', N'edna,eDNA,environmental dna,environmental DNA'),
                (18, N'edna_barcoding', N'eDNA Barcoding', N'edna_barcoding,eDNA Barcoding,eDAN Barcoding')
            ) AS v(Id, Name, Description, Variants)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.BasisOfRecord b WHERE b.Id = v.Id);
            """);

        // --- Behavior -------------------------------------------------------
        //
        // Artskart 2s seks atferder, lest ut av Artskart 2-basen 6. desember 2026.
        // Uten dem blir all atferd «unrecognised», og artsregler som krever atferd slår
        // ikke inn. Variantene skilles med pipe, se IReferenceValueRegistry.
        migrationBuilder.Sql("""
            INSERT INTO dbo.Behavior (Id, Name, Variants, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, v.Variants, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'moving', N'onpassage-certainlynotalocalbreedingnorwinteringbird(includesbirdsattractedtolighthouses)|moving'),
                (2, N'feeding', N'feeding'),
                (3, N'dead', N'trafikkdrept|funnet død|skutt/avlivet'),
                (4, N'stationary', N'hvilende|soling|hibernating'),
                (6, N'reproductive', N'reproduction|nest|nestingorbreeding'),
                (7, N'possiblereproductive', N'possiblereproductive|birdnotfullgrown')
            ) AS v(Id, Name, Variants)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Behavior b WHERE b.Id = v.Id);
            """);

        // --- ProsessEngineHistory -------------------------------------------
        //
        // ImportService.HentProsessmotorId leser MAX(Id) og KASTER på en tom tabell.
        // Første node feiler.
        //
        // ARTSKART 2s FEM RADER, ikke en ny A3-rad: MAX(Id) blir 4, som er verdien
        // begge gullbasene har på hver eneste observasjon — 62 823 653 i Artskart 2 og
        // 64 575 583 i Artskart 3. En egen rad med Id 5 ville gjort kolonnen til et
        // paritetsavvik, og kastet revisjonssporet over hva som endret seg i tolkningen.
        migrationBuilder.Sql("""
            INSERT INTO dbo.ProsessEngineHistory (Id, Name, Description, PublishDate, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, v.Description, v.PublishDate, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (0, N'Artskart 2 Initial Engine',
                    N'Initial Engine',
                    CONVERT(datetime, '2017-06-14', 120)),
                (1, N'Taxonmatch - do not match genus when more specific',
                    N'Change in taxonmatch engine - Now: Does not match to higher Taxon - when a more specific taxon is specified. Before - in some cases matched genus - when specific epitets were present.',
                    CONVERT(datetime, '2018-05-04', 120)),
                (2, N'Change in logic for local Id generation - awoid duplicate records',
                    N'Change in generate record id engine - Now: A bug made ProxyID equal to institutioncode/collcode/collectioncode in some cases and occurenceid in other cases',
                    CONVERT(datetime, '2018-05-18', 120)),
                (3, N'First implementation of hervesting events and measurements and facts',
                    N'Change in intepretation of information from measurements and facts extension and event core - measurements and facts for now mapped to dynamicproperties',
                    CONVERT(datetime, '2018-08-28', 120)),
                (4, N'Added intepretation of datum on lat lon coordinates',
                    N'Added intepretation of datum on lat lon coordinates',
                    CONVERT(datetime, '2020-03-26', 120))
            ) AS v(Id, Name, Description, PublishDate)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ProsessEngineHistory p WHERE p.Id = v.Id);
            """);

        // --- Tag ------------------------------------------------------------
        //
        // Importen setter QualityIssue, HasImage, Absent og Sensitive på poster, og
        // ObservationTags.TagId har fremmednøkkel hit. Første bunt med en tagget post
        // velter HELE runden, ikke bare den posten.
        //
        // Id og navn er enumen Artskart3.Core.Domain.Enums.Tag, én til én.
        migrationBuilder.Sql("""
            INSERT INTO dbo.Tag (Id, Name, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'Unspontaneus'),
                (2, N'UnsureIdentification'),
                (3, N'Validated'),
                (4, N'HasImage'),
                (5, N'Absent'),
                (6, N'NotRecovered'),
                (7, N'Blocked'),
                (8, N'QualityIssue'),
                (9, N'AnnotatedChanges'),
                (10, N'Sensitive')
            ) AS v(Id, Name)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Tag t WHERE t.Id = v.Id);
            """);

        // --- MediaFileType --------------------------------------------------
        //
        // MediaFile.MediaFileTypeId er NOT NULL med fremmednøkkel. Enhver node med
        // bilder eller lyd feiler uten disse to.
        migrationBuilder.Sql("""
            INSERT INTO dbo.MediaFileType (Id, MediaTypeName, MimeType, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.MediaTypeName, v.MimeType, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'Jpeg', N'image/jpeg'),
                (2, N'Audio', N'audio/mp3')
            ) AS v(Id, MediaTypeName, MimeType)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.MediaFileType m WHERE m.Id = v.Id);
            """);

        // --- ObservationQualityType -----------------------------------------
        //
        // TRE RADER, OG DE FELLER HELE NODER. Observation.ObservationQualityTypeId er
        // NULLBAR med fremmednøkkel, så de fleste nodene skriver null og går gjennom —
        // derfor ble den ikke oppdaget før node 8 og 22 i nulldagskjøringen feilet med
        // «The MERGE statement conflicted with the FOREIGN KEY constraint
        // FK_dbo.Observation_dbo.ObservationQualityType_ObservationQualityTypeId».
        //
        // Det er samme klasse feil som de andre i denne migrasjonen: en arvet
        // referansetabell uten egen migrasjon. Verdiene er hentet ordrett fra
        // Artskart3IndexProdLikeTestMigrations.
        //
        // Id er ValueGeneratedNever, så ingen IDENTITY_INSERT trengs.
        migrationBuilder.Sql("""
            INSERT INTO dbo.ObservationQualityType (Id, Value, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Value, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'Good Quality'),
                (2, N'Quality Issue'),
                (3, N'Quality Issue - Hidden')
            ) AS v(Id, Value)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ObservationQualityType t WHERE t.Id = v.Id);
            """);

        // --- CategoryType og Category ---------------------------------------
        //
        // SYTTEN RADER SOM INGEN LA MERKE TIL MANGLET, fordi de ikke feller noe.
        // Observation.CategoryId er NULLBAR UTEN fremmednøkkelkrav i praksis, så en tom
        // Category-tabell gir ikke en eneste avvisning — den gir null kategori på hver
        // post. ImportStatusForRegionStep gjør
        //
        //     observation.CategoryId = FinnKategori(...)?.Id;
        //
        // og med tomt oppslag returnerer hver gren i FinnKategori null. Alle de 20
        // millioner postene fra nulldagskjøringen fikk derfor CategoryId = NULL.
        // Loggen sa det hele tiden, i én linje per kjøring: «Lastet 0 kategorier».
        //
        // DETTE ER DEN TREDJE AV SAMME SORT. AreaType, BasisOfRecord og disse to var
        // alle arvet fra Artskart 2s base uten en migrasjon som oppretter dem, akkurat
        // som spatialindeksen i InitialBaseline. Forskjellen er at de to andre stopper
        // importen, mens denne bare gjør svaret tomt.
        //
        // Radene er hentet fra Artskart 2 1. desember 2026 med en SELECT mot
        // PARITET_A2-basen, ikke fra Artskart3IndexProdLikeTestMigrations som resten av
        // denne migrasjonen. Skrivemåtene er ordrett, inkludert «regionalt utdødd» med
        // liten r der de fjorten andre har stor forbokstav.
        //
        // CategoryType FØRST: Category.CategoryTypeId har fremmednøkkel til den.
        // ObservationCount står urørt — ObservationCountService fyller den.
        //
        // Id er ValueGeneratedNever i begge, så ingen IDENTITY_INSERT trengs.
        migrationBuilder.Sql("""
            INSERT INTO dbo.CategoryType (Id, Name, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1, N'Rødliste'),
                (2, N'Fremmedart')
            ) AS v(Id, Name)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.CategoryType t WHERE t.Id = v.Id);
            """);

        migrationBuilder.Sql("""
            INSERT INTO dbo.Category (Id, Code, Name, CategoryTypeId, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Code, v.Name, v.CategoryTypeId, SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (1,  N'NE', N'Ikke vurdert',          1),
                (2,  N'NA', N'Ikke egnet',            1),
                (3,  N'NR', N'Ikke risikovurdert',    2),
                (4,  N'NK', N'Ingen kjent risiko',    2),
                (5,  N'LO', N'Lav risiko',            2),
                (6,  N'PH', N'Potensielt høy risiko', 2),
                (7,  N'HI', N'Høy risiko',            2),
                (8,  N'SE', N'Svært høy risiko',      2),
                (9,  N'LC', N'Livskraftig',           1),
                (10, N'DD', N'Datamangel',            1),
                (11, N'NT', N'Nær truet',             1),
                (12, N'VU', N'Sårbar',                1),
                (13, N'EN', N'Sterkt truet',          1),
                (14, N'CR', N'Kritisk truet',         1),
                (15, N'RE', N'regionalt utdødd',      1)
            ) AS v(Id, Code, Name, CategoryTypeId)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Category t WHERE t.Id = v.Id);
            """);

        // --- MapLayer -------------------------------------------------------
        //
        // SLUTTILSTANDEN, IKKE ET REPLAY. Først forsøkte jeg å spille av de gamle
        // migrasjonene i rekkefølge, men det var feil: det finnes NI MapLayer-migrasjoner,
        // ikke tre. `MapLayerMigrationTests` avslørte det — den navngir
        // `SeedMatrikkelMapLayers`, `AddMapLayerSortOrder`,
        // `RemoveLegacyGrenserMapLayer` og `UpdateAndCombineMapLayers` i tillegg.
        //
        // Et replay av tre av ni ga fem lag med utdaterte verdier: «Grenser» som var
        // fjernet igjen, `naturvern_klasser_omrade` med enkel a der den skal ha dobbel,
        // en Vern-URL som er byttet fra wms.miljodirektoratet.no til kart3, og ingen
        // SortOrder i det hele tatt.
        //
        // Radene her er derfor lest ut av Artskart3IndexProdLikeTestMigrations, som har
        // alle ni anvendt. Id-ene bevares med IDENTITY_INSERT: Id 1 er borte med vilje —
        // det var det gamle «Grenser»-laget.
        migrationBuilder.Sql("""
            SET IDENTITY_INSERT dbo.MapLayer ON;

            INSERT INTO dbo.MapLayer
                (Id, Name, Type, Url, Layers, Format, Version, Attribution,
                 SortOrder, MaxScaleDenominator, MinScaleDenominator, Opacity,
                 CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.Name, N'WMS', v.Url, v.Layers, N'image/png', N'1.3.0', v.Attribution,
                   v.SortOrder, v.MaxScale, NULL, v.Opacity,
                   SYSUTCDATETIME(), SYSUTCDATETIME(), 0
            FROM (VALUES
                (2, N'admGrenser', N'https://wms.geonorge.no/skwms1/wms.topo',
                    N'kd_administrative_grenser,adm_grenser', N'Kartverket', 20, NULL, 1.0),
                (3, N'Vern', N'https://kart3.miljodirektoratet.no/arcgis/services/vern/MapServer/WMSServer?',
                    N'naturvern_klasser_omraade,foreslaatt_naturvern_omraade', N'Miljodirektoratet', 30, NULL, 1.0),
                (4, N'Bioseksjoner', N'https://kart.artsdatabanken.no/wms/lkm.aspx?',
                    N'seksjoner2017', N'Artsdatabanken', 40, NULL, 0.5),
                (5, N'Biosoner', N'https://kart.artsdatabanken.no/wms/lkm.aspx?',
                    N'soner2017', N'Artsdatabanken', 50, NULL, 0.5),
                (6, N'Eiendomskart', N'https://wms.geonorge.no/skwms1/wms.matrikkel',
                    N'eiendomsgrense,eiendoms_id', N'Kartverket', 10, 100000, 1.0),
                (7, N'MaritimeGrenser', N'https://wms.geonorge.no/skwms1/wms.nmg?',
                    N'Maritime_grenser,Maritime_grenser_navn', N'Kartverket', 60, NULL, 1.0)
            ) AS v(Id, Name, Url, Layers, Attribution, SortOrder, MaxScale, Opacity)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.MapLayer m WHERE m.Id = v.Id);

            SET IDENTITY_INSERT dbo.MapLayer OFF;
            """);
    }

    /// <summary>
    /// SLETTER INGENTING. <c>Observation</c>, <c>ObservationTags</c>, <c>MediaFile</c> og
    /// <c>Area</c> peker på disse radene med fremmednøkler, så en <c>DELETE</c> ville
    /// feilet på en base med data — og lyktes, ødeleggende, på en base uten.
    /// Oppslagsverdier er ikke noe man ruller tilbake.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
