-- ============================================================================
-- BaselineSeed — referansedataene InitialBaseline legger inn.
--
-- HVORFOR DE LIGGER HER OG IKKE I C#. Verdiene er LEST UT av en database som
-- har kjørt hele den gamle migrasjonskjeden (Artskart3IndexProdLikeTestMigrations,
-- migrasjonsnivå 20261126114358), ikke transkribert fra migrasjonsfilene. Da kan
-- de regenereres på samme vis hvis de endrer seg, og en skrivefeil i en
-- kolonneverdi er ikke mulig.
--
-- FIRE TABELLER MÅ VÆRE FYLT FØR IMPORTEN KAN KJØRE:
--
--   BasisOfRecord        funntypen. Variantlisten er det som gjør at kildenes
--                        skrivemåter gjenkjennes i det hele tatt.
--   Tag                  importen setter QualityIssue, HasImage, Absent og
--                        Sensitive, og ObservationTags.TagId har fremmednøkkel
--                        hit. Mangler en rad, velter HELE runden.
--   MediaFileType        MediaFile.MediaFileTypeId er NOT NULL med fremmednøkkel.
--   ProsessEngineHistory ImportService.HentProsessmotorId leser MAX(Id) og KASTER
--                        på en tom tabell.
--
-- MapLayer er ikke importkritisk, men hører til et komplett skjema — uten den
-- har frontenden ingen kartlag.
--
-- IDEMPOTENT. Hver innsetting er vaktet på Id, slik at skriptet kan kjøres på
-- nytt og mot en base som alt har radene.
-- ============================================================================

SET NOCOUNT ON;

DECLARE @naa datetime2 = SYSUTCDATETIME();

-- --- BasisOfRecord ---------------------------------------------------------
INSERT INTO dbo.BasisOfRecord (Id, Name, Description, Variants, CreatedAt, UpdatedAt, IsDeleted)
SELECT v.Id, v.Name, v.Description, v.Variants, @naa, @naa, 0
FROM (VALUES
    (-1, N'unrecognised', NULL, N'unknown,'),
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

-- --- Tag -------------------------------------------------------------------
-- Id og navn ER enumen Artskart3.Core.Domain.Enums.Tag. Avviker de, skriver
-- importen en TagId som betyr noe annet enn koden tror.
INSERT INTO dbo.Tag (Id, Name, CreatedAt, UpdatedAt, IsDeleted)
SELECT v.Id, v.Name, @naa, @naa, 0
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

-- --- MediaFileType ---------------------------------------------------------
INSERT INTO dbo.MediaFileType (Id, MediaTypeName, MimeType, CreatedAt, UpdatedAt, IsDeleted)
SELECT v.Id, v.MediaTypeName, v.MimeType, @naa, @naa, 0
FROM (VALUES
    (1, N'Jpeg', N'image/jpeg'),
    (2, N'Audio', N'audio/mp3')
) AS v(Id, MediaTypeName, MimeType)
WHERE NOT EXISTS (SELECT 1 FROM dbo.MediaFileType m WHERE m.Id = v.Id);

-- --- ProsessEngineHistory --------------------------------------------------
-- ARTSKART 2s FEM RADER, ikke en ny A3-rad: MAX(Id) blir 4, som er verdien
-- hver eneste observasjon i BEGGE gullbasene bærer. En egen rad med Id 5 ville
-- gjort kolonnen til et paritetsavvik, og kastet bort revisjonssporet over hva
-- som endret seg i tolkningen fem ganger på ni år.
INSERT INTO dbo.ProsessEngineHistory (Id, Name, Description, PublishDate, CreatedAt, UpdatedAt, IsDeleted)
SELECT v.Id, v.Name, v.Description, v.PublishDate, @naa, @naa, 0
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

-- --- MapLayer --------------------------------------------------------------
--
-- IDENTITY_INSERT: MapLayer.Id er identity, og id-ene er ikke tilfeldige -
-- frontenden refererer kartlagene med dem. De fire andre tabellene har ikke
-- identity og trenger den ikke.
SET IDENTITY_INSERT dbo.MapLayer ON;

INSERT INTO dbo.MapLayer
    (Id, Name, Type, Url, Layers, Format, Version, Attribution, SortOrder,
     MaxScaleDenominator, MinScaleDenominator, Opacity, RetryAfterSeconds, UseSingleImage,
     CreatedAt, UpdatedAt, IsDeleted)
SELECT v.Id, v.Name, v.Type, v.Url, v.Layers, v.Format, v.Version, v.Attribution, v.SortOrder,
       v.MaxScaleDenominator, v.MinScaleDenominator, v.Opacity, v.RetryAfterSeconds, v.UseSingleImage,
       @naa, @naa, 0
FROM (VALUES
    (2, N'admGrenser', N'WMS', N'https://wms.geonorge.no/skwms1/wms.topo', N'kd_administrative_grenser,adm_grenser', N'image/png', N'1.3.0', N'Kartverket', 20, NULL, NULL, 1, 0, 0),
    (3, N'Vern', N'WMS', N'https://kart3.miljodirektoratet.no/arcgis/services/vern/MapServer/WMSServer?', N'naturvern_klasser_omraade,foreslaatt_naturvern_omraade', N'image/png', N'1.3.0', N'Miljodirektoratet', 30, NULL, NULL, 1, 0, 0),
    (4, N'Bioseksjoner', N'WMS', N'https://kart.artsdatabanken.no/wms/lkm.aspx?', N'seksjoner2017', N'image/png', N'1.3.0', N'Artsdatabanken', 40, NULL, NULL, 0.5, 0, 0),
    (5, N'Biosoner', N'WMS', N'https://kart.artsdatabanken.no/wms/lkm.aspx?', N'soner2017', N'image/png', N'1.3.0', N'Artsdatabanken', 50, NULL, NULL, 0.5, 0, 0),
    (6, N'Eiendomskart', N'WMS', N'https://wms.geonorge.no/skwms1/wms.matrikkel', N'eiendomsgrense,eiendoms_id', N'image/png', N'1.3.0', N'Kartverket', 10, 100000, NULL, 1, 30, 1),
    (7, N'MaritimeGrenser', N'WMS', N'https://wms.geonorge.no/skwms1/wms.nmg?', N'Maritime_grenser,Maritime_grenser_navn', N'image/png', N'1.3.0', N'Kartverket', 60, NULL, NULL, 1, 0, 1)
) AS v(Id, Name, Type, Url, Layers, Format, Version, Attribution, SortOrder,
       MaxScaleDenominator, MinScaleDenominator, Opacity, RetryAfterSeconds, UseSingleImage)
WHERE NOT EXISTS (SELECT 1 FROM dbo.MapLayer m WHERE m.Id = v.Id);

SET IDENTITY_INSERT dbo.MapLayer OFF;
