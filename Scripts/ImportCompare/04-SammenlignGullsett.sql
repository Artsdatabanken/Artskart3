/*
    04-SammenlignGullsett.sql — paritetsmålingen mot Artskart 2 (plan 4.8.3)

    Sammenligner Artskart 3s gullbase med Artskart 2s fasit og skriver resultatet til
    ImportCompare.dbo.Avvik. Skriptet er idempotent: det oppretter registeret om det
    mangler, og hver kjøring blir en ny rad i dbo.Kjoring.

    KALLES MED SQLCMD-VARIABLER. Basenavnene kan ikke være T-SQL-parametre — en
    databasereferanse må stå som literal — så substitusjonen skjer i sqlcmd, før
    parsing. Alternativet var dynamisk SQL over hele skriptet, og det ville gjort
    hver spørring uleselig:

      sqlcmd -S localhost -E -d ImportCompare -b
        -v Sett="medium-maskering" -v Noder="135;194;43;39;59;23;101"
        -v A2Base="Artskart2Index_GullsettMedium" -v A3Base="Artskart3Index_GullsettMedium"
        -i Scripts/ImportCompare/04-SammenlignGullsett.sql

    FORUTSETNINGER
      - Artskart 2s fasit for settet er bygget.
      - Artskart 3s side er kjørt av ImportGullsettTests mot gullbasen.
      - Begge baser ligger på samme instans.

    NØKLENE ER FORRETNINGSNØKLER, IKKE SURROGATER
      Observation matches på ProxyId, Location på LookupId, og områdekoblinger på
      LookupId + Area.Fid. Id-kolonnene er identiteter og kan ikke matche på tvers.

    HVA SOM MED VILJE IKKE SAMMENLIGNES
      - Observation.Id, LocationId, DateTimeRecordImported: surrogater og kjøretidspunkt.
      - Area.Id: de to basene har ulike områdesnapshot.
      - Geometriens SRID: Artskart 2 skriver 32633, Artskart 3 skriver 25833, og det er
        den vedtatte ommerkingen (plan 4.12.3). Geometrien sammenlignes som WKB.
*/

SET NOCOUNT ON;

-- Nodene i settet, fra -v Noder. SEMIKOLON, IKKE KOMMA: sqlcmd leser komma i -v som
-- skilletegn mellom variabler, og "43,135,194" blir avvist som ugyldig argument.
--
-- Nodene 39 og 59 har sensitive funn, 750 til sammen. Begge losningene maskerer dem na,
-- sa de malene skal gi 0 -- se blokka "Maskering" nedenfor.
--
-- NODE 23 ER DEDUPLISERINGSTESTEN: 133 poster per lokalitetsrad, mot 62 for node 101 og
-- 4 for node 59. Star Location-feltavviket pa 0 med node 23 inne, holder regelen.
-- LITE-SETTET ER 135;194;43;39 -- fire noder, og node 39 har 2 342 skrubbede
-- sensitive funn. Artskart 2s lite-fasit er bygget med alle fire (85 413
-- observasjoner), sa kjores lite med en annen nodeliste, teller de manglende nodene
-- som ensidige poster.
DECLARE @noder TABLE (NodeId int PRIMARY KEY);
INSERT @noder SELECT CAST(value AS int) FROM STRING_SPLIT('$(Noder)', ';');

DECLARE @nodetekst nvarchar(200) = (SELECT STRING_AGG(CAST(NodeId AS varchar(10)), ',') FROM @noder);

----------------------------------------------------------------------------------------
-- Registeret
----------------------------------------------------------------------------------------

IF OBJECT_ID('dbo.Kjoring') IS NULL
BEGIN
    CREATE TABLE dbo.Kjoring
    (
        Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Kjoring PRIMARY KEY,
        Gullsett   nvarchar(50)   NOT NULL,
        Noder      nvarchar(200)  NOT NULL,
        A2Base     nvarchar(128)  NOT NULL,
        A3Base     nvarchar(128)  NOT NULL,
        Tidspunkt  datetime2(0)   NOT NULL CONSTRAINT DF_Kjoring_Tidspunkt DEFAULT SYSUTCDATETIME(),
        Merknad    nvarchar(1000) NULL
    );
END;

IF OBJECT_ID('dbo.Avvik') IS NULL
BEGIN
    CREATE TABLE dbo.Avvik
    (
        KjoringId  int            NOT NULL,
        Omrade     nvarchar(60)   NOT NULL,
        Maal       nvarchar(120)  NOT NULL,
        Antall     bigint         NOT NULL,
        Av         bigint         NULL,
        Forklart   bit            NOT NULL,
        Forklaring nvarchar(400)  NULL,
        CONSTRAINT PK_Avvik PRIMARY KEY (KjoringId, Omrade, Maal),
        CONSTRAINT FK_Avvik_Kjoring FOREIGN KEY (KjoringId) REFERENCES dbo.Kjoring (Id)
    );
END;

INSERT dbo.Kjoring (Gullsett, Noder, A2Base, A3Base, Merknad)
VALUES ('$(Sett)', @nodetekst, '$(A2Base)', '$(A3Base)',
        'Annotasjonene (fase 10) finnes ikke i Artskart 3. Maskeringen (fase 8) finnes i begge.');

DECLARE @kjoring int = SCOPE_IDENTITY();

----------------------------------------------------------------------------------------
-- 1. Observasjoner: antall og nøkkelsett
----------------------------------------------------------------------------------------

CREATE TABLE #a2obs (ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, NodeId int NOT NULL);
CREATE TABLE #a3obs (ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, NodeId int NOT NULL);

INSERT #a2obs SELECT ProxyId COLLATE DATABASE_DEFAULT, NodeId
FROM $(A2Base).dbo.Observation WHERE NodeId IN (SELECT NodeId FROM @noder);

INSERT #a3obs SELECT ProxyId COLLATE DATABASE_DEFAULT, NodeId
FROM $(A3Base).dbo.Observation WHERE NodeId IN (SELECT NodeId FROM @noder);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation', 'Bare i Artskart 2',
       (SELECT COUNT_BIG(*) FROM (SELECT ProxyId FROM #a2obs EXCEPT SELECT ProxyId FROM #a3obs) x),
       (SELECT COUNT_BIG(*) FROM #a2obs), 0, NULL
UNION ALL
SELECT @kjoring, 'Observation', 'Bare i Artskart 3',
       (SELECT COUNT_BIG(*) FROM (SELECT ProxyId FROM #a3obs EXCEPT SELECT ProxyId FROM #a2obs) x),
       (SELECT COUNT_BIG(*) FROM #a3obs), 0, NULL;

----------------------------------------------------------------------------------------
-- 1b. ENSIDIGE POSTER, ATTRIBUERT
--
-- «Ensidig» = finnes i bare én av basene. Det er den viktigste kategorien i hele
-- målingen, for en post som er med i én base og ikke i den andre er ikke et avvik i en
-- kolonne — det er en observasjon som finnes eller ikke finnes i kartet.
--
-- MERK ISNULL RUNDT HVER SUM. Blir settet tomt — og det er malet — gir SUM over null
-- rader NULL, ikke 0, og INSERT feiler pa en kolonne som ikke tar NULL. Det skjedde
-- forste gang avviket faktisk gikk til null.
--
-- MÅLET ER AT HVER ENSIDIGE POST SKAL HA EN GRUNN. Tellingene over sier hvor mange, og
-- disse radene sier hvorfor. Står det noe igjen på «ikke attribuert», er det der neste
-- undersøkelse begynner.
--
-- Attribusjonen bruker Artskart 2s egen avvisningslogg (`RejectedRecord` +
-- `ProcessRecordResult`) og rangen på taksonet hver side landet på. Begrunnelsene er
-- dokumentert post for post i `ForskjellerAK2OgAK3.md`.
----------------------------------------------------------------------------------------

-- Hvorfor Artskart 2 avviste en post Artskart 3 tok inn, og hva Artskart 3 landet på.
-- Rang <= 20 er slekt eller underslekt: da kom treffet fra tredje forsøk i
-- navneoppslaget, der artsepitetet brukes som forfatterstreng.
CREATE TABLE #bare_a3
(
    ProxyId  nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    A2Kode   int NULL,
    A3Rang   int NULL
);

INSERT #bare_a3 (ProxyId, A2Kode, A3Rang)
SELECT o.ProxyId COLLATE DATABASE_DEFAULT,
       (SELECT MIN(p.ValidationCode)
        FROM $(A2Base).dbo.RejectedRecord r
        JOIN $(A2Base).dbo.ProcessRecordResult p ON p.RejectedRecord_Id = r.Id
        WHERE r.Gid COLLATE DATABASE_DEFAULT = o.ProxyId COLLATE DATABASE_DEFAULT),
       t.TaxonRankId
FROM $(A3Base).dbo.Observation o
LEFT JOIN $(A3Base).dbo.Taxon t ON t.Id = o.TaxonId
WHERE o.NodeId IN (SELECT NodeId FROM @noder)
  AND NOT EXISTS (SELECT 1 FROM #a2obs a WHERE a.ProxyId = o.ProxyId COLLATE DATABASE_DEFAULT);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation bare i Artskart 3',
       'Artskart 2 avviste pa NoTaxonomicMatch, Artskart 3 traff slekten',
       ISNULL(SUM(CASE WHEN A2Kode = 12 AND A3Rang <= 20 THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 1,
       'Taksonbufferen i Artskart 2 er nøklet på navnet alene: en søskenpost uten Genus bufret et bomskudd. Artskart 3 slår opp per post. ForskjellerAK2OgAK3.md kap. 1b.'
FROM #bare_a3
UNION ALL
SELECT @kjoring, 'Observation bare i Artskart 3',
       'Artskart 2 avviste pa NoTaxonomicMatch, Artskart 3 traff art eller lavere',
       ISNULL(SUM(CASE WHEN A2Kode = 12 AND A3Rang > 20 THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 0,
       'Artskart 3 fant arten der Artskart 2 ikke fant noe. Skal undersøkes - ikke samme mønster som 1b.'
FROM #bare_a3
UNION ALL
SELECT @kjoring, 'Observation bare i Artskart 3',
       'Artskart 2 avviste pa en annen kode enn NoTaxonomicMatch',
       ISNULL(SUM(CASE WHEN A2Kode IS NOT NULL AND A2Kode <> 12 THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 0, NULL
FROM #bare_a3
UNION ALL
SELECT @kjoring, 'Observation bare i Artskart 3',
       'Ikke attribuert: finnes ikke i Artskart 2s avvisningslogg',
       ISNULL(SUM(CASE WHEN A2Kode IS NULL THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 0,
       'Artskart 2 verken importerte eller avviste posten. Her begynner neste undersøkelse.'
FROM #bare_a3;

-- Og motsatt vei: poster Artskart 2 har og Artskart 3 avviste.
CREATE TABLE #bare_a2
(
    ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    A2Rang  int NULL
);

INSERT #bare_a2 (ProxyId, A2Rang)
SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TaxonRankId
FROM $(A2Base).dbo.Observation o
LEFT JOIN $(A2Base).dbo.Taxon t ON t.Id = o.TaxonId
WHERE o.NodeId IN (SELECT NodeId FROM @noder)
  AND NOT EXISTS (SELECT 1 FROM #a3obs a WHERE a.ProxyId = o.ProxyId COLLATE DATABASE_DEFAULT);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation bare i Artskart 2',
       'Artskart 2 matchet slekt eller underslekt',
       ISNULL(SUM(CASE WHEN A2Rang <= 20 THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 1,
       'Speilbildet av 1b: Artskart 2 arvet et slektstreff fra en søskenpost. Postens egne rangfelt peker ikke på noe takson. ForskjellerAK2OgAK3.md kap. 1c.'
FROM #bare_a2
UNION ALL
SELECT @kjoring, 'Observation bare i Artskart 2',
       'Artskart 2 matchet art eller lavere',
       ISNULL(SUM(CASE WHEN A2Rang > 20 THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 0,
       'Navnet lot seg slå opp entydig, så avvisningen i Artskart 3 kommer fra et annet steg enn taksonomien. Var 24 Jan Mayen-poster før Fid-rettingen i ImportGeometryStep.'
FROM #bare_a2;

-- Er alt attribuert, skal hovedtellingen si det. Da gjenstår ingen ensidig post uten
-- grunn, og forskjellen er et bevisst valg og ikke noe uforklart.
IF NOT EXISTS (SELECT 1 FROM #bare_a3 WHERE A2Kode IS NULL OR A2Kode <> 12 OR A3Rang > 20)
BEGIN
    UPDATE dbo.Avvik
    SET Forklart = 1,
        Forklaring = 'Alle attribuert: Artskart 2 avviste dem pa et bufret bomskudd. Se Observation bare i Artskart 3.'
    WHERE KjoringId = @kjoring AND Omrade = 'Observation' AND Maal = 'Bare i Artskart 3';
END;

IF NOT EXISTS (SELECT 1 FROM #bare_a2 WHERE A2Rang IS NULL OR A2Rang > 20)
BEGIN
    UPDATE dbo.Avvik
    SET Forklart = 1,
        Forklaring = 'Alle attribuert: Artskart 2 arvet et slektstreff. Se Observation bare i Artskart 2.'
    WHERE KjoringId = @kjoring AND Omrade = 'Observation' AND Maal = 'Bare i Artskart 2';
END;

----------------------------------------------------------------------------------------
-- 2. Observasjoner: felt for felt, delt på om posten er annotert
--
-- ANNOTERTE POSTER ER FORKLART. Annotasjonstjenesten er fase 10 og finnes ikke i
-- Artskart 3, så hver kolonne en annotasjon kan overskrive vil avvike. Artskart 2s
-- HasAnnotations er merket som sann der det har skjedd, og det er delingen under.
----------------------------------------------------------------------------------------

CREATE TABLE #par
(
    ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    NodeId int NOT NULL,
    -- Annotert er Artskart 2s HasAnnotations. Blokkert er Tag 7, som annotasjons-
    -- tjenesten ogsa setter, men UTEN a merke posten med HasAnnotations. Begge er
    -- fase 10, og begge ma med for at delingen skal bli riktig.
    Annotert bit NOT NULL,
    Blokkert bit NOT NULL,
    -- Maskert er Tag 10, satt av maskeringen i hver sin losning: koordinaten grovnes
    -- til en rutenettcelle, presisjonen settes til halve diagonalen (2 828 m for 4 km,
    -- 35 355 for 50 km) og datoen til den 1. i maneden.
    --
    -- BEGGE SIDER MASKERER NA (fase 8 er portert), sa de to flaggene skal vaere like for
    -- hver post. Er de ulike, har losningene tatt ulik avgjorelse om samme funn, og det
    -- er ikke lenger en forklaring -- det er et avvik. Derfor to kolonner.
    Maskert bit NOT NULL,
    A3Maskert bit NOT NULL,
    -- Settes etter innsettingen: ulik navne-Id, men samme navnestreng. Krever en join
    -- mot begge basenes TaxonName, og hoerer derfor ikke i INSERT-en.
    SammeNavnestreng bit NOT NULL DEFAULT 0,
    a_East int NULL, b_East int NULL,
    a_North int NULL, b_North int NULL,
    a_Lat float NULL, b_Lat float NULL,
    a_Lon float NULL, b_Lon float NULL,
    a_Presisjon int NULL, b_Presisjon int NULL,
    a_Takson int NULL, b_Takson int NULL,
    a_Taksongruppe int NULL, b_Taksongruppe int NULL,
    a_Navneid int NULL, b_Navneid int NULL,
    a_Kategori int NULL, b_Kategori int NULL,
    a_Funntype int NULL, b_Funntype int NULL,
    a_Hash int NULL, b_Hash int NULL,
    a_Katalognr nvarchar(200) COLLATE DATABASE_DEFAULT NULL, b_Katalognr nvarchar(200) COLLATE DATABASE_DEFAULT NULL,
    a_Occurrence nvarchar(400) COLLATE DATABASE_DEFAULT NULL, b_Occurrence nvarchar(400) COLLATE DATABASE_DEFAULT NULL,
    a_Samlet datetime2(7) NULL, b_Samlet datetime2(7) NULL,
    a_Bestemt datetime2(7) NULL, b_Bestemt datetime2(7) NULL,
    a_Endret datetime2(7) NULL, b_Endret datetime2(7) NULL,
    a_Aar int NULL, b_Aar int NULL,
    a_Maaned int NULL, b_Maaned int NULL,
    a_Feil bit NULL, b_Feil bit NULL,
    a_Kvalitet int NULL, b_Kvalitet int NULL,
    a_Motor int NULL, b_Motor int NULL,
    a_Annotert bit NULL, b_Annotert bit NULL
);

INSERT #par
SELECT a.ProxyId COLLATE DATABASE_DEFAULT, a.NodeId, a.HasAnnotations,
       CASE WHEN EXISTS (SELECT 1 FROM $(A2Base).dbo.ObservationTags t
                         WHERE t.ObservationId = a.Id AND t.TagId = 7) THEN 1 ELSE 0 END,
       CASE WHEN EXISTS (SELECT 1 FROM $(A2Base).dbo.ObservationTags t
                         WHERE t.ObservationId = a.Id AND t.TagId = 10) THEN 1 ELSE 0 END,
       CASE WHEN EXISTS (SELECT 1 FROM $(A3Base).dbo.ObservationTags t
                         WHERE t.ObservationId = b.Id AND t.TagId = 10) THEN 1 ELSE 0 END,
       0,
       a.East, b.East, a.North, b.North,
       -- LAT/LON RUNDES TIL LAGRET PRESISJON HER, ikke ved hver sammenligning.
       --
       -- Begge losningene lagrer seks desimaler - malt paa alle 266 000 lokaliteter i
       -- hver base - men de lander paa ULIKE double-bitmonstre for samme desimaltall:
       -- A2 har 1.0184557999999999e+001 der A3 har 1.0184558000000001e+001. Begge er
       -- 10,184558. Forskjellen er ~2e-15 grader, altsa under en nanometer.
       --
       -- Sammenlignet med <> rapporterte riggen 126 lokaliteter og 332
       -- observasjonsrester som avvik der verdiene er identiske til seks desimaler.
       -- Rundingen gjores ved innsetting slik at alle de elleve sammenligningsstedene
       -- nedenfor folger automatisk; ellers maatte hvert av dem treffes for seg.
       ROUND(a.Latitude, 6), ROUND(b.Latitude, 6),
       ROUND(a.Longitude, 6), ROUND(b.Longitude, 6),
       a.CoordinatePrecisionInMeters, b.CoordinatePrecisionInMeters,
       a.TaxonId, b.TaxonId, a.TaxonGroupId, b.TaxonGroupId,
       a.MatchedScientificNameId, b.MatchedScientificNameId,
       a.CategoryId, b.CategoryId, a.BasisOfRecordId, b.BasisOfRecordId,
       a.HashCode, b.HashCode,
       a.CatalogNumber COLLATE DATABASE_DEFAULT, b.CatalogNumber COLLATE DATABASE_DEFAULT,
       a.OccurenceId COLLATE DATABASE_DEFAULT, b.OccurrenceId COLLATE DATABASE_DEFAULT,
       a.DateTimeCollected, b.DateTimeCollected, a.DatetimeIdentified, b.DatetimeIdentified,
       a.DateLastModified, b.DateLastModified, a.YearCollected, b.YearCollected,
       a.MonthCollected, b.MonthCollected, a.HasErrors, b.HasErrors,
       a.ObservationQualityTypeId, b.ObservationQualityTypeId,
       a.ProcessEngineId, b.ProcessEngineId, a.HasAnnotations, b.HasAnnotations
FROM $(A2Base).dbo.Observation a
JOIN $(A3Base).dbo.Observation b
  ON b.ProxyId COLLATE DATABASE_DEFAULT = a.ProxyId COLLATE DATABASE_DEFAULT
WHERE a.NodeId IN (SELECT NodeId FROM @noder);

DECLARE @felles bigint = (SELECT COUNT_BIG(*) FROM #par);

-- Ulikhet med NULL regnet som en verdi: ISNULL-sammenligning på hver kolonne.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation', m.Maal, m.Antall, @felles, m.Forklart, m.Forklaring
FROM (
    SELECT 'East' AS Maal,
           SUM(CASE WHEN ISNULL(a_East,-2147483648) <> ISNULL(b_East,-2147483648) THEN 1 ELSE 0 END) AS Antall,
           CAST(1 AS bit) AS Forklart,
           'ProjNet 2.1 mot 1.2, inntil 1 m ost for ~26 grader ost. Plan 7.2 punkt 11.' AS Forklaring FROM #par
    UNION ALL SELECT 'North', SUM(CASE WHEN ISNULL(a_North,-2147483648) <> ISNULL(b_North,-2147483648) THEN 1 ELSE 0 END), 1,
           'ProjNet 2.1 mot 1.2. Plan 7.2 punkt 11.' FROM #par
    UNION ALL SELECT 'Latitude', SUM(CASE WHEN ISNULL(a_Lat,-999) <> ISNULL(b_Lat,-999) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'Longitude', SUM(CASE WHEN ISNULL(a_Lon,-999) <> ISNULL(b_Lon,-999) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'CoordinatePrecisionInMeters', SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'TaxonId', SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'TaxonGroupId', SUM(CASE WHEN ISNULL(a_Taksongruppe,-1) <> ISNULL(b_Taksongruppe,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'MatchedScientificNameId', SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'CategoryId', SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'BasisOfRecordId', SUM(CASE WHEN ISNULL(a_Funntype,-1) <> ISNULL(b_Funntype,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'HashCode', SUM(CASE WHEN ISNULL(a_Hash,-1) <> ISNULL(b_Hash,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'CatalogNumber', SUM(CASE WHEN ISNULL(a_Katalognr,'') <> ISNULL(b_Katalognr,'') THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'OccurenceId -> OccurrenceId', SUM(CASE WHEN ISNULL(a_Occurrence,'') <> ISNULL(b_Occurrence,'') THEN 1 ELSE 0 END), 0,
           'Skrivefeilen i Artskart 2s kolonnenavn er rettet i Artskart 3.' FROM #par
    UNION ALL SELECT 'DateTimeCollected', SUM(CASE WHEN ISNULL(a_Samlet,'1753-01-01') <> ISNULL(b_Samlet,'1753-01-01') THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'DatetimeIdentified', SUM(CASE WHEN ISNULL(a_Bestemt,'1753-01-01') <> ISNULL(b_Bestemt,'1753-01-01') THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'DateLastModified', SUM(CASE WHEN ISNULL(a_Endret,'1753-01-01') <> ISNULL(b_Endret,'1753-01-01') THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'YearCollected', SUM(CASE WHEN ISNULL(a_Aar,-1) <> ISNULL(b_Aar,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'MonthCollected', SUM(CASE WHEN ISNULL(a_Maaned,-1) <> ISNULL(b_Maaned,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'HasErrors', SUM(CASE WHEN ISNULL(a_Feil,0) <> ISNULL(b_Feil,0) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'ObservationQualityTypeId', SUM(CASE WHEN ISNULL(a_Kvalitet,-1) <> ISNULL(b_Kvalitet,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'ProcessEngineId', SUM(CASE WHEN ISNULL(a_Motor,-1) <> ISNULL(b_Motor,-1) THEN 1 ELSE 0 END), 0, NULL FROM #par
    UNION ALL SELECT 'HasAnnotations', SUM(CASE WHEN ISNULL(a_Annotert,0) <> ISNULL(b_Annotert,0) THEN 1 ELSE 0 END), 1,
           'Annotasjoner er fase 10 og finnes ikke i Artskart 3.' FROM #par
) m;

-- MASKERINGEN ER NA PORTERT, SA DEN ER IKKE LENGER EN FORKLARING. Blokka nedenfor er
-- derfor en paritetssjekk, ikke en attribusjon: tallene skal vaere 0. Var de for
-- forklart = 1 fordi fase 8 manglet i Artskart 3, og alle 750 maskerte poster avvek pa
-- lat, lon, presisjon, ost/nord og de to datoene.
--
-- SUM OVER ET TOMT SETT ER NULL, OG Avvik.Antall ER NOT NULL. Alle de nye malene
-- nedenfor har derfor ISNULL(..., 0) i det ytterste leddet. Kjores et sett uten
-- maskerte poster -- lite uten node 39, eller en enkelt node -- er #sens og de
-- maskeringsfiltrerte summene tomme, og uten vernet feiler INSERT-en. Den typen feil
-- dukker opp i den minste kjoringen og aldri i den store.
--
-- MASKERT/IKKE MASKERT KOMMER FORST. Er de to flaggene ulike for en post, har losningene
-- tatt ulik avgjorelse om samme funn, og da er feltsammenligningen for den posten uten
-- mening.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Maskering', m.Maal, ISNULL(m.Antall, 0), m.Totalt, 0, m.Forklaring
FROM (
    SELECT 'Maskert bare i Artskart 2' AS Maal,
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 0 THEN 1 ELSE 0 END) AS Antall,
           SUM(CASE WHEN Maskert = 1 THEN 1 ELSE 0 END) AS Totalt,
           CAST('Artskart 2 maskerte, Artskart 3 ikke. Reglene traff ulikt.' AS nvarchar(300)) AS Forklaring
    FROM #par
    UNION ALL SELECT 'Maskert bare i Artskart 3',
           SUM(CASE WHEN A3Maskert = 1 AND Maskert = 0 THEN 1 ELSE 0 END),
           SUM(CASE WHEN A3Maskert = 1 THEN 1 ELSE 0 END),
           'Artskart 3 maskerte, Artskart 2 ikke. Reglene traff ulikt.' FROM #par
) m;

-- Feltene maskeringen rorer, malt BARE pa postene begge sider har maskert. De
-- alminnelige Observation-malene over teller alle poster; dette er for a se om
-- maskeringen lander pa samme rute, samme presisjon og samme grovnede dato.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Maskering felt', m.Maal, ISNULL(m.Antall, 0), m.Totalt, 0,
       'Avvik pa poster BEGGE sider har maskert. Skal vaere 0.'
FROM (
    SELECT 'Latitude' AS Maal,
           SUM(CASE WHEN ISNULL(a_Lat,-999) <> ISNULL(b_Lat,-999) AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) AS Antall,
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) AS Totalt FROM #par
    UNION ALL SELECT 'Longitude',
           SUM(CASE WHEN ISNULL(a_Lon,-999) <> ISNULL(b_Lon,-999) AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'CoordinatePrecisionInMeters',
           SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'DateTimeCollected',
           SUM(CASE WHEN ISNULL(a_Samlet,'1753-01-01') <> ISNULL(b_Samlet,'1753-01-01') AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'DatetimeIdentified',
           SUM(CASE WHEN ISNULL(a_Bestemt,'1753-01-01') <> ISNULL(b_Bestemt,'1753-01-01') AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'East',
           SUM(CASE WHEN ISNULL(a_East,-2147483648) <> ISNULL(b_East,-2147483648) AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'North',
           SUM(CASE WHEN ISNULL(a_North,-2147483648) <> ISNULL(b_North,-2147483648) AND Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN Maskert = 1 AND A3Maskert = 1 THEN 1 ELSE 0 END) FROM #par
) m;

-- BESTEMMELSESDATOEN ER DET ENE FELTET SOM SKAL AVVIKE, og den attribueres derfor.
-- Artskart 2 grovner DatetimeIdentified bare nar den er samme DAG som
-- innsamlingsdatoen; er de ulike, star den eksakte bestemmelsesdatoen igjen i indeksen.
-- Artskart 3 grovner alltid. Malt for fase 8: 25 av 750 poster slipper unna i Artskart 2.
-- Beslutningen i plan 4.10.2 er at de 25 skal rettes, ikke gjenskapes -- sa dette er et
-- bevisst avvik i den trygge retningen, ikke en paritetsfeil.
UPDATE dbo.Avvik
SET Forklart = 1,
    Forklaring = N'Artskart 3 grovner alltid bestemmelsesdatoen; Artskart 2 bare nar den er samme dag som innsamlingsdatoen. Bevisst avvik, plan 4.10.2.'
WHERE KjoringId = @kjoring AND Omrade = 'Maskering felt' AND Maal = 'DatetimeIdentified';

-- SensitiveObservationData: originalen maskeringen la til side. Radantallet forst, og
-- deretter hvert felt paa de postene begge sider har en rad for.
--
-- MaskedProperties er JSON sortert paa nokkel i begge losningene, nettopp for at den
-- skal kunne sammenlignes som tekst.
DECLARE @a2sens bigint = (
    SELECT COUNT_BIG(*) FROM $(A2Base).dbo.SensitiveObservationData s
    JOIN $(A2Base).dbo.Observation o ON o.Id = s.ObservationId
    WHERE o.NodeId IN (SELECT NodeId FROM @noder));

DECLARE @a3sens bigint = (
    SELECT COUNT_BIG(*) FROM $(A3Base).dbo.SensitiveObservationData s
    JOIN $(A3Base).dbo.Observation o ON o.Id = s.ObservationId
    WHERE o.NodeId IN (SELECT NodeId FROM @noder));

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
VALUES (@kjoring, 'SensitiveObservationData', 'Radantall',
        ABS(@a2sens - @a3sens), @a2sens, 0,
        N'Differansen i antall sensitivrader. Skal vaere 0.');

CREATE TABLE #sens
(
    ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    a_Lat float NULL, b_Lat float NULL,
    a_Lon float NULL, b_Lon float NULL,
    a_East int NULL, b_East int NULL,
    a_North int NULL, b_North int NULL,
    a_Presisjon int NULL, b_Presisjon int NULL,
    a_Lokalitet nvarchar(1000) COLLATE DATABASE_DEFAULT NULL, b_Lokalitet nvarchar(1000) COLLATE DATABASE_DEFAULT NULL,
    a_Merknad nvarchar(max) COLLATE DATABASE_DEFAULT NULL, b_Merknad nvarchar(max) COLLATE DATABASE_DEFAULT NULL,
    a_Samlet datetime2(7) NULL, b_Samlet datetime2(7) NULL,
    a_Maskert nvarchar(max) COLLATE DATABASE_DEFAULT NULL, b_Maskert nvarchar(max) COLLATE DATABASE_DEFAULT NULL,
    a_Wkb varbinary(max) NULL, b_Wkb varbinary(max) NULL
);

INSERT #sens
SELECT oa.ProxyId COLLATE DATABASE_DEFAULT,
       ROUND(sa.Latitude, 6), ROUND(sb.Latitude, 6),
       ROUND(sa.Longitude, 6), ROUND(sb.Longitude, 6),
       sa.East, sb.East, sa.North, sb.North,
       sa.CoordinatePrecisionInMeters, sb.CoordinatePrecisionInMeters,
       sa.Locality COLLATE DATABASE_DEFAULT, sb.Locality COLLATE DATABASE_DEFAULT,
       sa.Notes COLLATE DATABASE_DEFAULT, sb.Notes COLLATE DATABASE_DEFAULT,
       sa.DateTimeCollected, sb.DateTimeCollected,
       sa.MaskedProperties COLLATE DATABASE_DEFAULT, sb.MaskedProperties COLLATE DATABASE_DEFAULT,
       sa.Geometry.STAsBinary(), sb.Geometry.STAsBinary()
FROM $(A2Base).dbo.SensitiveObservationData sa
JOIN $(A2Base).dbo.Observation oa ON oa.Id = sa.ObservationId
JOIN $(A3Base).dbo.Observation ob
  ON ob.ProxyId COLLATE DATABASE_DEFAULT = oa.ProxyId COLLATE DATABASE_DEFAULT
JOIN $(A3Base).dbo.SensitiveObservationData sb ON sb.ObservationId = ob.Id
WHERE oa.NodeId IN (SELECT NodeId FROM @noder);

DECLARE @sensfelles bigint = (SELECT COUNT_BIG(*) FROM #sens);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'SensitiveObservationData', m.Maal, ISNULL(m.Antall, 0), @sensfelles, 0,
       'Originalen maskeringen la til side. Skal vaere 0.'
FROM (
    SELECT 'Latitude' AS Maal, SUM(CASE WHEN ISNULL(a_Lat,-999) <> ISNULL(b_Lat,-999) THEN 1 ELSE 0 END) AS Antall FROM #sens
    UNION ALL SELECT 'Longitude', SUM(CASE WHEN ISNULL(a_Lon,-999) <> ISNULL(b_Lon,-999) THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'East', SUM(CASE WHEN ISNULL(a_East,-2147483648) <> ISNULL(b_East,-2147483648) THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'North', SUM(CASE WHEN ISNULL(a_North,-2147483648) <> ISNULL(b_North,-2147483648) THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'CoordinatePrecisionInMeters', SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'Locality', SUM(CASE WHEN ISNULL(a_Lokalitet,'') <> ISNULL(b_Lokalitet,'') THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'Notes', SUM(CASE WHEN ISNULL(a_Merknad,'') <> ISNULL(b_Merknad,'') THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'DateTimeCollected', SUM(CASE WHEN ISNULL(a_Samlet,'1753-01-01') <> ISNULL(b_Samlet,'1753-01-01') THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'MaskedProperties', SUM(CASE WHEN ISNULL(a_Maskert,'') <> ISNULL(b_Maskert,'') THEN 1 ELSE 0 END) FROM #sens
    UNION ALL SELECT 'Geometry (WKB)', SUM(CASE WHEN ISNULL(a_Wkb,0x) <> ISNULL(b_Wkb,0x) THEN 1 ELSE 0 END) FROM #sens
) m;

-- Hvor mye av avviket som ligger på annoterte poster. Er de to tallene like, er
-- kolonnen fullt ut forklart av at fase 10 mangler.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation annotert/blokkert', m.Maal, m.Antall, m.Totalt, 1,
       'Avvik pa poster Artskart 2 har annotert. Fase 10 mangler i Artskart 3.'
FROM (
    SELECT 'TaxonId' AS Maal,
           SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END) AS Antall,
           SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) THEN 1 ELSE 0 END) AS Totalt FROM #par
    UNION ALL SELECT 'MatchedScientificNameId',
           SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'CategoryId',
           SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'CoordinatePrecisionInMeters',
           SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'HashCode',
           SUM(CASE WHEN ISNULL(a_Hash,-1) <> ISNULL(b_Hash,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Hash,-1) <> ISNULL(b_Hash,-1) THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'ObservationQualityTypeId',
           SUM(CASE WHEN ISNULL(a_Kvalitet,-1) <> ISNULL(b_Kvalitet,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Kvalitet,-1) <> ISNULL(b_Kvalitet,-1) THEN 1 ELSE 0 END) FROM #par
    UNION ALL SELECT 'East',
           SUM(CASE WHEN ISNULL(a_East,-1) <> ISNULL(b_East,-1) AND (Annotert = 1 OR Blokkert = 1) THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_East,-1) <> ISNULL(b_East,-1) THEN 1 ELSE 0 END) FROM #par
) m;

-- TAKSONOMIEN I DE TO BASENE ER IKKE SAMME SNAPSHOT. Artskart 2s fasit har 152 818
-- taksoner, Artskart 3s referansedata 180 087, og et navn kan ha fått et nytt takson
-- mellom dem. Der navneoppslaget ga SAMME MatchedScientificNameId men ulik TaxonId, har
-- importen gjort det samme i begge — forskjellen ligger i referansedataene, ikke i
-- porten. Det er en egen forklaring enn annotasjonene, og den må måles, ikke antas.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation referansedata', 'TaxonId ulik, men samme MatchedScientificNameId',
       SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1)
                     AND ISNULL(a_Navneid,-1) = ISNULL(b_Navneid,-1)
                     AND Annotert = 0 AND Blokkert = 0
                THEN 1 ELSE 0 END),
       SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) THEN 1 ELSE 0 END), 1,
       'Ulikt taksonomisnapshot i de to basene. Navneoppslaget er likt, sa porten gjorde det samme.'
FROM #par;

-- OG SPEILVENDINGEN: ulik navne-Id, men SAMME navnestreng.
--
-- ID-ENE ER IKKE SURROGATER. Verken `TaxonName.Id` eller `Taxon.Id` er IDENTITY i noen
-- av basene — de er tildelt av taksonomikilden. Ulik Id betyr derfor ulik *navnerad*,
-- ikke en renummerering, og taksonomien kan være omstrukturert mellom snapshotene.
--
-- Målt for «Anthozoa»: Artskart 2 matcher navn 299928 (akseptert) på takson 227680 med
-- rang subphylum. Artskart 3 matcher navn 339 (akseptert) på takson 339 med rang class.
-- I Artskart 2 finnes navn 339 fortsatt, men som SYNONYM mot 227680. Navnet er altså
-- flyttet til et nytt takson på en annen rang, og har fått en ny akseptert navnerad.
--
-- Begge oppslagene velger den aksepterte raden for navnestrengen de får, så regelen er
-- den samme — men observasjonene havner på taksoner med ulik rang, og dermed i ulike
-- taksonfiltre. Det er referansedata, ikke porten, men det er ikke kosmetikk.
--
-- Navnestrengen er lagret med kursivmarkering i begge basene, og den sammenlignes
-- ordrett — det er samme kolonne og samme kilde, så markeringen er lik.
--
-- REGELEN KREVER NÅ SAMME TAKSON OGSÅ, og det er en innsnevring med en målt grunn.
-- Avsnittet over gjaldt da de to basene hadde ulike taksonomisnapshot. Etter speilingen
-- er taksonomien identisk, og da betyr «samme navnestreng, ulik navnerad» noe helt
-- annet: kilden har to rader med samme streng, og oppslaget valgte ulik rad. Gjør de to
-- det, og radene hører til ULIKE taksoner, er observasjonen filet på en annen art — det
-- er ikke referansedata, og det skal ikke stå som forklart.
--
-- Målt: tre poster med navnestrengen «Rhinanthus major». Artskart 2 valgte rad 211752
-- («auct. non L.», ikke akseptert) som hører til takson 201837 Rhinanthus
-- alectorolophus; Artskart 3 valgte rad 160788 («L.», akseptert) som hører til takson
-- 136778 Rhinanthus major. Alle tre postene oppgir selv forfatteren «L.», så Artskart 3
-- har rett — og den gamle regelen skjulte det. Se ForskjellerAK2OgAK3.md kapittel 1d.
UPDATE p
SET SammeNavnestreng = 1
FROM #par p
JOIN $(A2Base).dbo.TaxonName an ON an.Id = p.a_Navneid
JOIN $(A3Base).dbo.TaxonName bn ON bn.Id = p.b_Navneid
WHERE ISNULL(p.a_Navneid,-1) <> ISNULL(p.b_Navneid,-1)
  AND an.ScientificName COLLATE DATABASE_DEFAULT = bn.ScientificName COLLATE DATABASE_DEFAULT
  AND ISNULL(p.a_Takson,-1) = ISNULL(p.b_Takson,-1);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation referansedata', 'MatchedScientificNameId ulik, men samme navnestreng og takson',
       SUM(CASE WHEN SammeNavnestreng = 1 THEN 1 ELSE 0 END),
       SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END), 1,
       'To rader med samme navnestreng paa samme takson. Observasjonen havner paa samme art uansett hvilken rad som velges.'
FROM #par;

----------------------------------------------------------------------------------------
-- NAVNEOPPSLAGET: DE TRE RESTKATEGORIENE
--
-- Etter at annotasjonene er trukket fra, deler resten av navneavviket seg i tre, og de
-- betyr helt forskjellige ting. De telles derfor hver for seg i stedet for å ligge i én
-- «rest» man må grave i for hver kjøring.
----------------------------------------------------------------------------------------

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation navneoppslag', 'Ulik navnerad, men SAMME takson',
       SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1)
                     AND ISNULL(a_Takson,-1) = ISNULL(b_Takson,-1)
                     AND Annotert = 0 AND Blokkert = 0 AND SammeNavnestreng = 0
                THEN 1 ELSE 0 END),
       SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END), 1,
       'CleanScientificName fjerner rangforkortelsen (var/subsp/f), sa radene kolliderer paa oppslagsnokkelen. Begge losningene tar den forste kandidaten fra et usortert oppslag - utfallet er tilfeldig i BEGGE. Taksonet er likt, sa taksonfilteret ser ingen forskjell. Avklaring, ForskjellerAK2OgAK3.md kap. 3.'
FROM #par
UNION ALL
SELECT @kjoring, 'Observation navneoppslag', 'Ulik navnerad OG ulikt takson',
       SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1)
                     AND ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1)
                     AND Annotert = 0 AND Blokkert = 0
                THEN 1 ELSE 0 END),
       SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END), 1,
       'Observasjonen er filet paa en annen art i de to losningene. Malt pa gullsett medium: alle skyldes taksonbufferen i Artskart 2, som er noklet paa navnet alene - Artskart 3 slar opp per post og har rett. ForskjellerAK2OgAK3.md kap. 1a og 1d.'
FROM #par;

-- Hovedtellingene skal peke hit, så «REST 16» ikke leser som noe uoppklart.
UPDATE dbo.Avvik
SET Forklaring = 'Resten er delt opp under Observation navneoppslag: ulik navnerad med samme takson, og ulik navnerad med ulikt takson.'
WHERE KjoringId = @kjoring AND Omrade = 'Observation'
  AND Maal IN ('MatchedScientificNameId', 'TaxonId');

----------------------------------------------------------------------------------------
-- RØDLISTEKATEGORIEN: HVA RESTEN BESTÅR AV
--
-- CategoryId er rødlistekategorien eller fremmedartsrisikoen som gjelder DER
-- observasjonen ligger, og den avhenger av to ting: taksonets egenskaper, og om posten
-- ligger på Svalbard. Avviker den, er det derfor enten en følge av et taksonavvik, eller
-- en følge av at de to er uenige om Svalbard.
--
-- SVALBARD ER HARDKODET PÅ FID 21 I BEGGE LØSNINGENE — `FidForSvalbard` i Artskart 2,
-- `SvalbardFid` i Artskart 3 — og fid 21 betyr ikke det samme i de to basene. I
-- Artskart 2 er det landfylket «Svalbard», som ikke dekker sjøen rundt; der er det fid
-- 99 «Svalbard med sjøområder» som gjelder, og den ser koden ikke. I Artskart 3 er fid
-- 21 blitt «Svalbard og Bjørnøya med havområder» og dekker både land og sjø.
--
-- Målt: to poster nord av Svalbard. Artskart 2 fant ikke Svalbard og brukte
-- FASTLANDSVURDERINGEN — LC på den ene, EN «sterkt truet» på den andre. Artskart 3
-- finner Svalbard, og siden taksonene bare har en N-vurdering blir svaret NE «ikke
-- vurdert», som er nøyaktig det begge kodebasene sier skal skje. Se
-- ForskjellerAK2OgAK3.md kapittel 6.
----------------------------------------------------------------------------------------

CREATE TABLE #svalbard
(
    ProxyId  nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    IA2      bit NOT NULL,
    IA3      bit NOT NULL
);

INSERT #svalbard (ProxyId, IA2, IA3)
SELECT p.ProxyId,
       CASE WHEN EXISTS (
           SELECT 1 FROM $(A2Base).dbo.Observation o
           JOIN $(A2Base).dbo.LocationAreas la ON la.LocationId = o.LocationId
           JOIN $(A2Base).dbo.Area a ON a.Id = la.AreaId
           WHERE o.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId AND a.Fid = '21') THEN 1 ELSE 0 END,
       CASE WHEN EXISTS (
           SELECT 1 FROM $(A3Base).dbo.Observation o
           JOIN $(A3Base).dbo.LocationAreas la ON la.LocationId = o.LocationId
           JOIN $(A3Base).dbo.Area a ON a.Id = la.AreaId
           WHERE o.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId AND a.Fid = '21') THEN 1 ELSE 0 END
FROM #par p
WHERE ISNULL(p.a_Kategori,-1) <> ISNULL(p.b_Kategori,-1)
  AND p.Annotert = 0 AND p.Blokkert = 0
  AND ISNULL(p.a_Takson,-1) = ISNULL(p.b_Takson,-1);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation kategori', 'Folger av at taksonet er ulikt',
       SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1)
                     AND ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1)
                     AND Annotert = 0 AND Blokkert = 0
                THEN 1 ELSE 0 END),
       SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) THEN 1 ELSE 0 END), 1,
       'Ulikt takson gir ulike taksonegenskaper og dermed ulik kategori. Samme poster som Observation navneoppslag - ulik navnerad OG ulikt takson.'
FROM #par
UNION ALL
SELECT @kjoring, 'Observation kategori', 'Uenige om Svalbard (fid 21)',
       (SELECT COUNT_BIG(*) FROM #svalbard WHERE IA2 <> IA3),
       (SELECT COUNT_BIG(*) FROM #par WHERE ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1)), 1,
       'Fid 21 er landfylket Svalbard i Artskart 2 og Svalbard med havomrader i Artskart 3. Artskart 2 bommer paa sjoen rundt oya og bruker fastlandsvurderingen. Artskart 3 folger regelen begge kodebasene har.'
UNION ALL
SELECT @kjoring, 'Observation kategori', 'Ikke attribuert',
       (SELECT COUNT_BIG(*) FROM #svalbard WHERE IA2 = IA3),
       (SELECT COUNT_BIG(*) FROM #par WHERE ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1)), 0,
       'Samme takson og enige om Svalbard, men ulik kategori. Her begynner neste undersokelse.';

UPDATE dbo.Avvik
SET Forklaring = 'Resten er delt opp under Observation kategori.'
WHERE KjoringId = @kjoring AND Omrade = 'Observation' AND Maal = 'CategoryId';

-- OBSERVATIONQUALITYTYPEID ER IKKE IMPLEMENTERT I ARTSKART 3. Kolonnen star NULL paa
-- hver eneste post der, mens Artskart 2 setter den fra annotasjonstjenesten
-- (`Artskart.Annotation`) - altsa fase 10. Malt pa gullsett medium: 345 poster med
-- verdi 3 «Quality Issue - Hidden», som er eksakt de 345 med tag 7 `Blocked`, og 5 med
-- verdi 2 «Quality Issue», som har tag 8 `QualityIssue`.
--
-- DE 5 BLE STAENDE UFORKLART fordi tag 8 ikke er blant annotasjonssporene riggen leser
-- (den leser HasAnnotations, tag 7 og tag 10). Men a utvide den globale
-- «forklart»-regelen med tag 8 ville vaert galt: taggen star paa 13 331 poster, og da
-- ville ETHVERT avvik paa dem blitt forklart. Her attribueres derfor kolonnen som helhet.
--
-- BETINGET, SA DEN INVALIDERER SEG SELV. Implementeres kolonnen i Artskart 3, slutter
-- betingelsen a slaa til og avviket blir synlig igjen.
IF NOT EXISTS (SELECT 1 FROM $(A3Base).dbo.Observation WHERE ObservationQualityTypeId IS NOT NULL)
BEGIN
    UPDATE dbo.Avvik
    SET Forklart = 1,
        Forklaring = 'Kolonnen er ikke implementert i Artskart 3 - NULL paa alle poster. Artskart 2 setter den fra annotasjonstjenesten (fase 10): verdi 3 folger tag 7 Blocked, verdi 2 folger tag 8 QualityIssue.'
    WHERE KjoringId = @kjoring AND Omrade = 'Observation' AND Maal = 'ObservationQualityTypeId';
END;

-- ÉN SAMLET TELLING, IKKE EN SUM AV BØTTENE. En post kan ha flere forklaringer,
-- og da ville tre separate tall summert seg til mer enn avviket og «forklart» mer enn
-- det faktisk finnes. Her er forklaringen ett predikat per post, så hver post telles én
-- gang uansett hvor mange grunner den har.
--
-- Bøttene over står igjen fordi de sier HVILKEN forklaring som dominerer. Denne raden
-- sier bare om det er noe igjen å undersøke.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Observation forklart', m.Maal, m.Antall, m.Totalt, 1,
       'Poster som er annoterte/blokkerte (fase 10) eller rammet av taksonomisnapshotet.'
FROM (
    SELECT 'Latitude' AS Maal,
           SUM(CASE WHEN ISNULL(a_Lat,-999) <> ISNULL(b_Lat,-999) AND Forklart = 1 THEN 1 ELSE 0 END) AS Antall,
           SUM(CASE WHEN ISNULL(a_Lat,-999) <> ISNULL(b_Lat,-999) THEN 1 ELSE 0 END) AS Totalt
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'Longitude',
           SUM(CASE WHEN ISNULL(a_Lon,-999) <> ISNULL(b_Lon,-999) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Lon,-999) <> ISNULL(b_Lon,-999) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'CoordinatePrecisionInMeters',
           SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Presisjon,-1) <> ISNULL(b_Presisjon,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'DateTimeCollected',
           SUM(CASE WHEN ISNULL(a_Samlet,'1753-01-01') <> ISNULL(b_Samlet,'1753-01-01') AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Samlet,'1753-01-01') <> ISNULL(b_Samlet,'1753-01-01') THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'DatetimeIdentified',
           SUM(CASE WHEN ISNULL(a_Bestemt,'1753-01-01') <> ISNULL(b_Bestemt,'1753-01-01') AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Bestemt,'1753-01-01') <> ISNULL(b_Bestemt,'1753-01-01') THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'CategoryId',
           SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Kategori,-1) <> ISNULL(b_Kategori,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'HashCode',
           SUM(CASE WHEN ISNULL(a_Hash,-1) <> ISNULL(b_Hash,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Hash,-1) <> ISNULL(b_Hash,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'ObservationQualityTypeId',
           SUM(CASE WHEN ISNULL(a_Kvalitet,-1) <> ISNULL(b_Kvalitet,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Kvalitet,-1) <> ISNULL(b_Kvalitet,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    -- Taksonkolonnene har en forklaring mer: samme navneoppslag, nytt takson.
    UNION ALL SELECT 'TaxonId',
           SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1
                                   OR ISNULL(a_Navneid,-1) = ISNULL(b_Navneid,-1) 
                                   OR SammeNavnestreng = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
    UNION ALL SELECT 'MatchedScientificNameId',
           SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) AND Forklart = 1 THEN 1 ELSE 0 END),
           SUM(CASE WHEN ISNULL(a_Navneid,-1) <> ISNULL(b_Navneid,-1) THEN 1 ELSE 0 END)
    FROM (SELECT *, CAST(CASE WHEN Annotert = 1 OR Blokkert = 1
                                   OR SammeNavnestreng = 1 THEN 1 ELSE 0 END AS bit) Forklart FROM #par) p
) m;

-- MÅLINGEN AVGJØR, IKKE EN HARDKODET LISTE. Er hele avviket i en kolonne dekket av den
-- samlede tellingen, er kolonnen forklart — og det skal rapporten si av seg selv, ellers
-- må den tolkes for hånd hver gang.
UPDATE a
SET Forklart = 1,
    Forklaring = 'Hele avviket ligger pa poster som er annoterte/blokkerte eller rammet av taksonomisnapshotet.'
FROM dbo.Avvik a
JOIN dbo.Avvik samlet
  ON samlet.KjoringId = a.KjoringId AND samlet.Omrade = 'Observation forklart' AND samlet.Maal = a.Maal
WHERE a.KjoringId = @kjoring AND a.Omrade = 'Observation'
  AND a.Antall > 0 AND samlet.Antall = a.Antall;

----------------------------------------------------------------------------------------
-- 3. Lokaliteter
--
-- GEOMETRIEN SAMMENLIGNES SOM WKB, ikke med STEquals. STEquals returnerer NULL når
-- SRID-ene er ulike, og de ER ulike med vilje (32633 mot 25833, plan 4.12.3). WKB
-- bærer ikke SRID, så det er den sammenligningen som faktisk måler formen.
----------------------------------------------------------------------------------------

CREATE TABLE #locpar
(
    LookupId nvarchar(100) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    WkbUlik bit NOT NULL,
    A3Gyldig bit NOT NULL,
    A3GyldigEtterMakeValidLikA2 bit NOT NULL,
    FeltUlik bit NOT NULL,
    A3ErPunktA2ErOmriss bit NOT NULL,
    A2ErPunktA3ErOmriss bit NOT NULL,
    HjornerUlik bit NOT NULL
);

-- TRE PASS, IKKE ETT. STGeometryType og MakeValid kaster på en ugyldig instans, og en
-- CASE-vakt i en SELECT hjelper ikke: SQL Server garanterer ingen kortslutning for
-- UDT-kall, så hele INSERT-en ryker på én dårlig rad. En UPDATE evaluerer derimot SET
-- bare for radene WHERE slipper gjennom, så filteret virker der.
--
-- Det er også det billige: medium har 266 356 lokaliteter, og MakeValid på alle ville
-- vært arbeid for ingenting. Her kalles den bare på de ugyldige.
INSERT #locpar (LookupId, WkbUlik, A3Gyldig, A3GyldigEtterMakeValidLikA2, FeltUlik,
                A3ErPunktA2ErOmriss, A2ErPunktA3ErOmriss, HjornerUlik)
SELECT a.LookupId COLLATE DATABASE_DEFAULT,
       CASE WHEN a.Geometry.STAsBinary() = b.Geometry.STAsBinary() THEN 0 ELSE 1 END,
       b.Geometry.STIsValid(),
       0,
       -- Lat/lon paa lagret presisjon, av samme grunn som i #par over.
       CASE WHEN a.East = b.East AND a.North = b.North
                 AND ROUND(a.Latitude, 6) = ROUND(b.Latitude, 6)
                 AND ROUND(a.Longitude, 6) = ROUND(b.Longitude, 6)
                 AND ISNULL(a.CoordinatePrecision,-1) = ISNULL(b.CoordinatePrecision,-1)
                 AND ISNULL(a.Locality,'') COLLATE DATABASE_DEFAULT = ISNULL(b.Locality,'') COLLATE DATABASE_DEFAULT
                 AND ISNULL(a.LocationId,'') COLLATE DATABASE_DEFAULT = ISNULL(b.LocationId,'') COLLATE DATABASE_DEFAULT
            THEN 0 ELSE 1 END,
       0, 0, 0
FROM $(A2Base).dbo.Location a
JOIN $(A3Base).dbo.Location b
  ON b.LookupId COLLATE DATABASE_DEFAULT = a.LookupId COLLATE DATABASE_DEFAULT
WHERE a.NodeId IN (SELECT NodeId FROM @noder);

-- Lagrer Artskart 2 den reparerte geometrien? Bare for de ugyldige — og MakeValid er
-- malt til a vaere byte-identisk no-op pa en gyldig geometri, sa svaret er ikke
-- avhengig av at den utelates ellers.
UPDATE p
SET A3GyldigEtterMakeValidLikA2 = 1
FROM #locpar p
JOIN $(A2Base).dbo.Location a ON a.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
JOIN $(A3Base).dbo.Location b ON b.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
WHERE p.A3Gyldig = 0 AND b.Geometry.MakeValid().STAsBinary() = a.Geometry.STAsBinary();

-- Omrisset falt bort: Artskart 3 endte med et punkt der Artskart 2 har et polygon. Da
-- avviste TryTolk omrisset, og lokaliteten ble stedfestet av koordinaten alene. En
-- ugyldig geometri er aldri et punkt, sa A3Gyldig = 1 er en trygg og tilstrekkelig vakt.
UPDATE p
SET A3ErPunktA2ErOmriss = 1
FROM #locpar p
JOIN $(A2Base).dbo.Location a ON a.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
JOIN $(A3Base).dbo.Location b ON b.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
WHERE p.A3Gyldig = 1 AND p.WkbUlik = 1
  AND b.Geometry.STGeometryType() = 'Point' AND a.Geometry.STGeometryType() <> 'Point';

-- SPEILBILDET, OG DET MANGLET. Artskart 2 endte med et punkt der Artskart 3 har et
-- polygon: omrisset er tapt i ARTSKART 2, ikke i porten. Malt 30. oktober 2026 pa
-- gullsett medium: 1 lokalitet, der kilden har 7 233 hjorner over 3,8 km2 og
-- Artskart 2 lagret et punkt. Uten dette malet er den usynlig - den ligger inne i
-- de 62 WKB-avvikene, og hadde det vart 37 i stedet for 1 ville ingen sett det.
UPDATE p
SET A2ErPunktA3ErOmriss = 1
FROM #locpar p
JOIN $(A2Base).dbo.Location a ON a.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
JOIN $(A3Base).dbo.Location b ON b.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
WHERE p.A3Gyldig = 1 AND p.WkbUlik = 1
  AND a.Geometry.STGeometryType() = 'Point' AND b.Geometry.STGeometryType() <> 'Point';

-- OMRISSET HAR ULIK FORM. Samme geometritype pa begge sider, men ulikt antall
-- hjorner. Malt til 11 lokaliteter, med opptil 22,5 m sentroidforskyvning og 4,8 %
-- arealforskjell. Begge verdiene er gyldige kildeomriss: lokaliteten deles av flere
-- observasjoner med ulike FootprintWkt, og de to basene plukker ulikt.
--
-- PAVIRKER IKKE LocationAreas. Omradene slas opp fra punktet East/North
-- (ImportGeometryStep.cs:505), ikke fra Location.Geometry, og East/North er del av
-- LookupId. Avviket slar ut i det lagrede omrisset og i utsnittsfilteret.
UPDATE p
SET HjornerUlik = 1
FROM #locpar p
JOIN $(A2Base).dbo.Location a ON a.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
JOIN $(A3Base).dbo.Location b ON b.LookupId COLLATE DATABASE_DEFAULT = p.LookupId
WHERE p.A3Gyldig = 1 AND p.WkbUlik = 1
  AND a.Geometry.STGeometryType() = b.Geometry.STGeometryType()
  AND a.Geometry.STNumPoints() <> b.Geometry.STNumPoints();

DECLARE @lokfelles bigint = (SELECT COUNT_BIG(*) FROM #locpar);

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Location', 'Bare i Artskart 2',
       (SELECT COUNT_BIG(*) FROM (
            SELECT LookupId COLLATE DATABASE_DEFAULT k FROM $(A2Base).dbo.Location WHERE NodeId IN (SELECT NodeId FROM @noder)
            EXCEPT SELECT LookupId COLLATE DATABASE_DEFAULT FROM $(A3Base).dbo.Location) x),
       NULL, 1, 'Lokalitetsnokkelen inneholder ost, nord og presisjon, sa et ProjNet-skift eller en annotert presisjon flytter nokkelen.'
UNION ALL
SELECT @kjoring, 'Location', 'Bare i Artskart 3',
       (SELECT COUNT_BIG(*) FROM (
            SELECT LookupId COLLATE DATABASE_DEFAULT k FROM $(A3Base).dbo.Location
            EXCEPT SELECT LookupId COLLATE DATABASE_DEFAULT FROM $(A2Base).dbo.Location WHERE NodeId IN (SELECT NodeId FROM @noder)) x),
       NULL, 1, 'Som over.'
UNION ALL
SELECT @kjoring, 'Location', 'Feltavvik (ost, nord, lat, lon, presisjon, Locality, LocationId)',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE FeltUlik = 1), @lokfelles, 0, NULL
UNION ALL
SELECT @kjoring, 'Location', 'Geometriavvik (WKB)',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE WkbUlik = 1), @lokfelles, 0, NULL
UNION ALL
SELECT @kjoring, 'Location', 'Ugyldig geometri i Artskart 3',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE A3Gyldig = 0), @lokfelles, 0,
       'Artskart 2 validerer med SQL Servers STIsValid og reparerer; Artskart 3 avviser pa NTS sin IsValid. Se GeographyService.TryTolk.'
UNION ALL
SELECT @kjoring, 'Location', 'Ugyldig i Artskart 3, lik Artskart 2 etter MakeValid',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE A3GyldigEtterMakeValidLikA2 = 1), @lokfelles, 1,
       'Artskart 2 lagrer den reparerte geometrien. Artskart 3 lagrer den ureparerte.'
UNION ALL
SELECT @kjoring, 'Location', 'Artskart 3 lagret punkt der Artskart 2 lagret omriss',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE A3ErPunktA2ErOmriss = 1), @lokfelles, 0,
       'Omrisset er tapt. TryTolk avviser pa NTS sin IsValid der Artskart 2 reparerer og beholder polygonet.'
UNION ALL
SELECT @kjoring, 'Location', 'Artskart 2 lagret punkt der Artskart 3 lagret omriss',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE A2ErPunktA3ErOmriss = 1), @lokfelles, 0,
       'Omrisset er tapt i ARTSKART 2. Speilbildet av raden over - her er porten den som bevarer kildens omriss.'
UNION ALL
SELECT @kjoring, 'Location', 'Omriss med ulikt antall hjorner',
       (SELECT COUNT_BIG(*) FROM #locpar WHERE HjornerUlik = 1), @lokfelles, 0,
       'Samme geometritype, ulik form. Begge er gyldige kildeomriss - lokaliteten deles av poster med ulike FootprintWkt. Paavirker ikke LocationAreas.';

----------------------------------------------------------------------------------------
-- 4. Koblingstabeller, på forretningsnøkkel
----------------------------------------------------------------------------------------

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationTags', 'Bare i Artskart 2', COUNT_BIG(*), NULL, 1,
       'Tag 7 (Blocked) og Tag 9 (AnnotatedChanges) settes bare av annotasjonstjenesten. Fase 10.'
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TagId FROM $(A2Base).dbo.ObservationTags t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TagId FROM $(A3Base).dbo.ObservationTags t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId) x;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationTags', 'Bare i Artskart 3', COUNT_BIG(*), NULL, 0, NULL
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TagId FROM $(A3Base).dbo.ObservationTags t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TagId FROM $(A2Base).dbo.ObservationTags t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)) x;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationTaxons', 'Bare i Artskart 2', COUNT_BIG(*), NULL, 0, NULL
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TaxonId FROM $(A2Base).dbo.ObservationTaxons t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TaxonId FROM $(A3Base).dbo.ObservationTaxons t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId) x;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationTaxons', 'Bare i Artskart 3', COUNT_BIG(*), NULL, 0, NULL
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TaxonId FROM $(A3Base).dbo.ObservationTaxons t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TaxonId FROM $(A2Base).dbo.ObservationTaxons t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)) x;

-- ObservationTaxons er taksonhierarkiet for posten, så en annotert art eller et nytt
-- takson i referansedataene slår ut i flere rader per post. Målingen som avgjør er om
-- avviket finnes på en post som verken er annotert, blokkert eller rammet av
-- taksonomisnapshotet — det er i så fall porten som avviker.
-- DELT I TO, OG DET ER VIKTIG. Unntakslista under bygger på #par, som bare inneholder
-- poster begge basene har. En post som bare finnes på én side står ikke der, så alle
-- hierarkiradene hennes slapp gjennom filteret og ble lest som et portavvik. Målt på
-- gullsett medium var hele tallet (2 931) nøyaktig hierarkiradene til de ensidige
-- postene, og felles poster hadde null avvik.
--
-- Radene telles derfor hver for seg: den første er portsignalet, den andre er en
-- følge av at postene finnes eller ikke finnes — som allerede er attribuert i 1b.
CREATE TABLE #taxonsavvik (ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL, TaxonId int NOT NULL);

INSERT #taxonsavvik (ProxyId, TaxonId)
SELECT x.k, x.TaxonId
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TaxonId FROM $(A2Base).dbo.ObservationTaxons t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TaxonId FROM $(A3Base).dbo.ObservationTaxons t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId
    UNION
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.TaxonId FROM $(A3Base).dbo.ObservationTaxons t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.TaxonId FROM $(A2Base).dbo.ObservationTaxons t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)) x
WHERE x.k NOT IN (
    SELECT ProxyId FROM #par
    WHERE Annotert = 1 OR Blokkert = 1 OR ISNULL(a_Takson,-1) <> ISNULL(b_Takson,-1));

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationTaxons', 'Avvik pa en post uten annotasjon eller taksonskifte',
       ISNULL(SUM(CASE WHEN p.ProxyId IS NOT NULL THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 0,
       'Bare felles poster. Null her betyr at hele avviket folger av fase 10 og ulikt taksonomisnapshot.'
FROM #taxonsavvik x
LEFT JOIN #par p ON p.ProxyId = x.ProxyId
UNION ALL
SELECT @kjoring, 'ObservationTaxons', 'Rader som tilhorer en ensidig post',
       ISNULL(SUM(CASE WHEN p.ProxyId IS NULL THEN 1 ELSE 0 END), 0), COUNT_BIG(*), 1,
       'Hierarkirader for poster som bare finnes i en base. Postene selv er attribuert under Observation bare i Artskart 2/3.'
FROM #taxonsavvik x
LEFT JOIN #par p ON p.ProxyId = x.ProxyId;

IF (SELECT Antall FROM dbo.Avvik
    WHERE KjoringId = @kjoring AND Omrade = 'ObservationTaxons'
      AND Maal = 'Avvik pa en post uten annotasjon eller taksonskifte') = 0
BEGIN
    UPDATE dbo.Avvik
    SET Forklart = 1,
        Forklaring = 'Ligger bare pa annoterte/blokkerte poster og poster rammet av taksonomisnapshotet.'
    WHERE KjoringId = @kjoring AND Omrade = 'ObservationTaxons'
      AND Maal IN ('Bare i Artskart 2', 'Bare i Artskart 3');
END;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationBehaviors', 'Bare i Artskart 2', COUNT_BIG(*), NULL, 0, NULL
FROM (
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT k, t.BehaviorId FROM $(A2Base).dbo.ObservationBehaviors t
    JOIN $(A2Base).dbo.Observation o ON o.Id = t.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder)
    EXCEPT
    SELECT o.ProxyId COLLATE DATABASE_DEFAULT, t.BehaviorId FROM $(A3Base).dbo.ObservationBehaviors t
    JOIN $(A3Base).dbo.Observation o ON o.Id = t.ObservationId) x;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationError', 'Radtall Artskart 2 mot Artskart 3',
       ABS((SELECT COUNT_BIG(*) FROM $(A2Base).dbo.ObservationError e
            JOIN $(A2Base).dbo.Observation o ON o.Id = e.ObservationId WHERE o.NodeId IN (SELECT NodeId FROM @noder))
         - (SELECT COUNT_BIG(*) FROM $(A3Base).dbo.ObservationError)),
       (SELECT COUNT_BIG(*) FROM $(A3Base).dbo.ObservationError), 0, NULL;

----------------------------------------------------------------------------------------
-- 5. Områdekoblinger
--
-- OMRÅDE-ID-ER KAN IKKE SAMMENLIGNES. De to basene har ulike områdesnapshot, så
-- nøkkelen er lokalitetens LookupId pluss Area.Fid.
--
-- OG ARTSKART 3 FILTRERER TIL GJELDENDE OMRÅDER med vilje. Artskart 2 kobler også til
-- historiske områder — Aust-Agder i tillegg til Agder, to rader for samme kommune — og
-- de skal ikke med. Avviket deles derfor i to: de historiske, som er vedtatt, og de
-- gjeldende, som skal matche.
----------------------------------------------------------------------------------------

CREATE TABLE #a2la (k nvarchar(100) COLLATE DATABASE_DEFAULT, f nvarchar(60) COLLATE DATABASE_DEFAULT);
CREATE TABLE #a3la (k nvarchar(100) COLLATE DATABASE_DEFAULT, f nvarchar(60) COLLATE DATABASE_DEFAULT);

INSERT #a2la
SELECT l.LookupId COLLATE DATABASE_DEFAULT, a.Fid COLLATE DATABASE_DEFAULT
FROM $(A2Base).dbo.LocationAreas la
JOIN $(A2Base).dbo.Location l ON l.Id = la.LocationId
JOIN $(A2Base).dbo.Area a ON a.Id = la.AreaId
WHERE l.NodeId IN (SELECT NodeId FROM @noder) AND a.IsCurrent = 1;

INSERT #a3la
SELECT l.LookupId COLLATE DATABASE_DEFAULT, a.Fid COLLATE DATABASE_DEFAULT
FROM $(A3Base).dbo.LocationAreas la
JOIN $(A3Base).dbo.Location l ON l.Id = la.LocationId
JOIN $(A3Base).dbo.Area a ON a.Id = la.AreaId;

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'LocationAreas', 'Historiske koblinger bare i Artskart 2',
       (SELECT COUNT_BIG(*) FROM $(A2Base).dbo.LocationAreas la
        JOIN $(A2Base).dbo.Location l ON l.Id = la.LocationId
        JOIN $(A2Base).dbo.Area a ON a.Id = la.AreaId
        WHERE l.NodeId IN (SELECT NodeId FROM @noder) AND a.IsCurrent = 0),
       NULL, 1, 'Artskart 3 filtrerer til gjeldende omrader i GeographyService. Vedtatt avvik.'
UNION ALL
SELECT @kjoring, 'LocationAreas', 'Gjeldende koblinger bare i Artskart 2',
       (SELECT COUNT_BIG(*) FROM (SELECT * FROM #a2la EXCEPT SELECT * FROM #a3la) x),
       (SELECT COUNT_BIG(*) FROM #a2la), 0, NULL
UNION ALL
SELECT @kjoring, 'LocationAreas', 'Gjeldende koblinger bare i Artskart 3',
       (SELECT COUNT_BIG(*) FROM (SELECT * FROM #a3la EXCEPT SELECT * FROM #a2la) x),
       (SELECT COUNT_BIG(*) FROM #a3la), 0, NULL
UNION ALL
SELECT @kjoring, 'LocationAreas', 'Gjeldende avvik pa en lokalitet som finnes i BEGGE basene',
       (SELECT COUNT_BIG(*) FROM (SELECT * FROM #a2la EXCEPT SELECT * FROM #a3la) x
        WHERE x.k IN (SELECT LookupId COLLATE DATABASE_DEFAULT FROM #locpar))
     + (SELECT COUNT_BIG(*) FROM (SELECT * FROM #a3la EXCEPT SELECT * FROM #a2la) x
        WHERE x.k IN (SELECT LookupId COLLATE DATABASE_DEFAULT FROM #locpar)),
       NULL, 0,
       'Null her betyr at alle omradeavvik ligger pa lokaliteter som bare finnes i en base.';

-- Er avviket null på lokalitetene som finnes i begge basene, så er områdekoblingene
-- identiske der de kan sammenlignes, og de to settene «bare i …» følger bare av at
-- lokalitetsnøkkelen flyttet seg. Da er de forklart av ProjNet, ikke av områdeoppslaget.
IF (SELECT Antall FROM dbo.Avvik
    WHERE KjoringId = @kjoring AND Omrade = 'LocationAreas'
      AND Maal = 'Gjeldende avvik pa en lokalitet som finnes i BEGGE basene') = 0
BEGIN
    UPDATE dbo.Avvik
    SET Forklart = 1,
        Forklaring = 'Ligger bare pa lokaliteter som finnes i en base. Folger av at nokkelen flyttet seg (ProjNet).'
    WHERE KjoringId = @kjoring AND Omrade = 'LocationAreas'
      AND Maal IN ('Gjeldende koblinger bare i Artskart 2', 'Gjeldende koblinger bare i Artskart 3');
END;


----------------------------------------------------------------------------------------
-- 9. ObservationDetails
--
-- HER LIGGER FELTENE MASKERINGEN RORER, og tabellen var ikke sammenlignet i det hele
-- tatt for 3. november 2026. Locality, Notes, Habitat, GeoreferenceRemarks,
-- DateTimeCollectedStr, EventTime, AssociatedReferences og DynamicProperties er alle
-- her, og fase 8 skriver til hver av dem. Koordinatmalene over kan vaere null mens
-- maskeringen likevel har glippet pa et tekstfelt.
--
-- EN SCANNING, IKKE 26. Monsteret ellers i skriptet er UNION ALL over #par, der hver
-- linje er sin egen scanning. Det gar bra pa et par heltallskolonner, men her er
-- DynamicProperties nvarchar(max) over 2,6 millioner rader. Derfor beregnes alle
-- summene i ett gjennomlop, og CROSS APPLY (VALUES ...) gjor dem om til rader.
--
-- JOINEN: ObservationDetails.Id ER Observation.Id i begge basene (1:1, verifisert:
-- 0 detaljrader uten observasjon), men Id-ene er identiteter og kan ikke matche pa
-- tvers. Derfor gar koblingen om ProxyId, som ellers i skriptet.
--
-- IsDeleted/CreatedAt/UpdatedAt/DeletedAt finnes bare i Artskart 3 og sammenlignes
-- ikke -- det er revisjonskolonner, ikke importerte verdier.
----------------------------------------------------------------------------------------

WITH d AS (
    SELECT
        da.DatasetName COLLATE DATABASE_DEFAULT AS a_DatasetName, db2.DatasetName COLLATE DATABASE_DEFAULT AS b_DatasetName,
        da.DatasetId COLLATE DATABASE_DEFAULT AS a_DatasetId, db2.DatasetId COLLATE DATABASE_DEFAULT AS b_DatasetId,
        da.Collector COLLATE DATABASE_DEFAULT AS a_Collector, db2.Collector COLLATE DATABASE_DEFAULT AS b_Collector,
        da.IndividualCount COLLATE DATABASE_DEFAULT AS a_IndividualCount, db2.IndividualCount COLLATE DATABASE_DEFAULT AS b_IndividualCount,
        da.Notes COLLATE DATABASE_DEFAULT AS a_Notes, db2.Notes COLLATE DATABASE_DEFAULT AS b_Notes,
        da.IdentifiedBy COLLATE DATABASE_DEFAULT AS a_IdentifiedBy, db2.IdentifiedBy COLLATE DATABASE_DEFAULT AS b_IdentifiedBy,
        da.Locality COLLATE DATABASE_DEFAULT AS a_Locality, db2.Locality COLLATE DATABASE_DEFAULT AS b_Locality,
        da.Habitat COLLATE DATABASE_DEFAULT AS a_Habitat, db2.Habitat COLLATE DATABASE_DEFAULT AS b_Habitat,
        da.Sex COLLATE DATABASE_DEFAULT AS a_Sex, db2.Sex COLLATE DATABASE_DEFAULT AS b_Sex,
        da.DateTimeCollectedStr COLLATE DATABASE_DEFAULT AS a_DatoStr, db2.DateTimeCollectedStr COLLATE DATABASE_DEFAULT AS b_DatoStr,
        da.AssociatedReferences COLLATE DATABASE_DEFAULT AS a_Referanser, db2.AssociatedReferences COLLATE DATABASE_DEFAULT AS b_Referanser,
        da.CollectingMethod COLLATE DATABASE_DEFAULT AS a_Metode, db2.CollectingMethod COLLATE DATABASE_DEFAULT AS b_Metode,
        da.RecordNumber COLLATE DATABASE_DEFAULT AS a_RecordNumber, db2.RecordNumber COLLATE DATABASE_DEFAULT AS b_RecordNumber,
        da.FieldNumber COLLATE DATABASE_DEFAULT AS a_FieldNumber, db2.FieldNumber COLLATE DATABASE_DEFAULT AS b_FieldNumber,
        da.MeasurementMethod COLLATE DATABASE_DEFAULT AS a_MaaleMetode, db2.MeasurementMethod COLLATE DATABASE_DEFAULT AS b_MaaleMetode,
        da.GeoreferenceRemarks COLLATE DATABASE_DEFAULT AS a_GeoMerknad, db2.GeoreferenceRemarks COLLATE DATABASE_DEFAULT AS b_GeoMerknad,
        da.Preparations COLLATE DATABASE_DEFAULT AS a_Preparations, db2.Preparations COLLATE DATABASE_DEFAULT AS b_Preparations,
        da.OtherCatalogNumbers COLLATE DATABASE_DEFAULT AS a_AndreKatalognr, db2.OtherCatalogNumbers COLLATE DATABASE_DEFAULT AS b_AndreKatalognr,
        da.RelatedResourceId COLLATE DATABASE_DEFAULT AS a_RelatertId, db2.RelatedResourceId COLLATE DATABASE_DEFAULT AS b_RelatertId,
        da.RelationshipOfResource COLLATE DATABASE_DEFAULT AS a_Relasjon, db2.RelationshipOfResource COLLATE DATABASE_DEFAULT AS b_Relasjon,
        da.TypeStatus COLLATE DATABASE_DEFAULT AS a_TypeStatus, db2.TypeStatus COLLATE DATABASE_DEFAULT AS b_TypeStatus,
        da.EventTime COLLATE DATABASE_DEFAULT AS a_EventTime, db2.EventTime COLLATE DATABASE_DEFAULT AS b_EventTime,
        da.VerbatimDepth COLLATE DATABASE_DEFAULT AS a_Dybde, db2.VerbatimDepth COLLATE DATABASE_DEFAULT AS b_Dybde,
        da.DynamicProperties COLLATE DATABASE_DEFAULT AS a_Dynamiske, db2.DynamicProperties COLLATE DATABASE_DEFAULT AS b_Dynamiske,
        da.MaximumElevationInMeters AS a_MaksHoyde, db2.MaximumElevationInMeters AS b_MaksHoyde,
        da.MinimumElevationInMeters AS a_MinHoyde, db2.MinimumElevationInMeters AS b_MinHoyde
    FROM #par p
    JOIN $(A2Base).dbo.Observation oa ON oa.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A2Base).dbo.ObservationDetails da ON da.Id = oa.Id
    JOIN $(A3Base).dbo.Observation ob ON ob.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A3Base).dbo.ObservationDetails db2 ON db2.Id = ob.Id
),
t AS (
    SELECT
        COUNT_BIG(*) AS Felles,
        SUM(CASE WHEN ISNULL(a_DatasetName,'') <> ISNULL(b_DatasetName,'') THEN 1 ELSE 0 END) AS DatasetName,
        SUM(CASE WHEN ISNULL(a_DatasetId,'') <> ISNULL(b_DatasetId,'') THEN 1 ELSE 0 END) AS DatasetId,
        SUM(CASE WHEN ISNULL(a_Collector,'') <> ISNULL(b_Collector,'') THEN 1 ELSE 0 END) AS Collector,
        SUM(CASE WHEN ISNULL(a_IndividualCount,'') <> ISNULL(b_IndividualCount,'') THEN 1 ELSE 0 END) AS IndividualCount,
        SUM(CASE WHEN ISNULL(a_Notes,'') <> ISNULL(b_Notes,'') THEN 1 ELSE 0 END) AS Notes,
        SUM(CASE WHEN ISNULL(a_IdentifiedBy,'') <> ISNULL(b_IdentifiedBy,'') THEN 1 ELSE 0 END) AS IdentifiedBy,
        SUM(CASE WHEN ISNULL(a_Locality,'') <> ISNULL(b_Locality,'') THEN 1 ELSE 0 END) AS Locality,
        SUM(CASE WHEN ISNULL(a_Habitat,'') <> ISNULL(b_Habitat,'') THEN 1 ELSE 0 END) AS Habitat,
        SUM(CASE WHEN ISNULL(a_Sex,'') <> ISNULL(b_Sex,'') THEN 1 ELSE 0 END) AS Sex,
        SUM(CASE WHEN ISNULL(a_DatoStr,'') <> ISNULL(b_DatoStr,'') THEN 1 ELSE 0 END) AS DateTimeCollectedStr,
        SUM(CASE WHEN ISNULL(a_Referanser,'') <> ISNULL(b_Referanser,'') THEN 1 ELSE 0 END) AS AssociatedReferences,
        SUM(CASE WHEN ISNULL(a_Metode,'') <> ISNULL(b_Metode,'') THEN 1 ELSE 0 END) AS CollectingMethod,
        SUM(CASE WHEN ISNULL(a_RecordNumber,'') <> ISNULL(b_RecordNumber,'') THEN 1 ELSE 0 END) AS RecordNumber,
        SUM(CASE WHEN ISNULL(a_FieldNumber,'') <> ISNULL(b_FieldNumber,'') THEN 1 ELSE 0 END) AS FieldNumber,
        SUM(CASE WHEN ISNULL(a_MaaleMetode,'') <> ISNULL(b_MaaleMetode,'') THEN 1 ELSE 0 END) AS MeasurementMethod,
        SUM(CASE WHEN ISNULL(a_GeoMerknad,'') <> ISNULL(b_GeoMerknad,'') THEN 1 ELSE 0 END) AS GeoreferenceRemarks,
        SUM(CASE WHEN ISNULL(a_Preparations,'') <> ISNULL(b_Preparations,'') THEN 1 ELSE 0 END) AS Preparations,
        SUM(CASE WHEN ISNULL(a_AndreKatalognr,'') <> ISNULL(b_AndreKatalognr,'') THEN 1 ELSE 0 END) AS OtherCatalogNumbers,
        SUM(CASE WHEN ISNULL(a_RelatertId,'') <> ISNULL(b_RelatertId,'') THEN 1 ELSE 0 END) AS RelatedResourceId,
        SUM(CASE WHEN ISNULL(a_Relasjon,'') <> ISNULL(b_Relasjon,'') THEN 1 ELSE 0 END) AS RelationshipOfResource,
        SUM(CASE WHEN ISNULL(a_TypeStatus,'') <> ISNULL(b_TypeStatus,'') THEN 1 ELSE 0 END) AS TypeStatus,
        SUM(CASE WHEN ISNULL(a_EventTime,'') <> ISNULL(b_EventTime,'') THEN 1 ELSE 0 END) AS EventTime,
        SUM(CASE WHEN ISNULL(a_Dybde,'') <> ISNULL(b_Dybde,'') THEN 1 ELSE 0 END) AS VerbatimDepth,
        SUM(CASE WHEN ISNULL(a_Dynamiske,'') <> ISNULL(b_Dynamiske,'') THEN 1 ELSE 0 END) AS DynamicProperties,
        SUM(CASE WHEN ISNULL(a_MaksHoyde,-2147483648) <> ISNULL(b_MaksHoyde,-2147483648) THEN 1 ELSE 0 END) AS MaximumElevationInMeters,
        SUM(CASE WHEN ISNULL(a_MinHoyde,-2147483648) <> ISNULL(b_MinHoyde,-2147483648) THEN 1 ELSE 0 END) AS MinimumElevationInMeters
    FROM d
)
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'ObservationDetails', v.Maal, ISNULL(v.Antall, 0), t.Felles, 0, NULL
FROM t
CROSS APPLY (VALUES
    ('DatasetName', t.DatasetName), ('DatasetId', t.DatasetId),
    ('Collector', t.Collector), ('IndividualCount', t.IndividualCount),
    ('Notes', t.Notes), ('IdentifiedBy', t.IdentifiedBy),
    ('Locality', t.Locality), ('Habitat', t.Habitat), ('Sex', t.Sex),
    ('DateTimeCollectedStr', t.DateTimeCollectedStr),
    ('AssociatedReferences', t.AssociatedReferences),
    ('CollectingMethod', t.CollectingMethod), ('RecordNumber', t.RecordNumber),
    ('FieldNumber', t.FieldNumber), ('MeasurementMethod', t.MeasurementMethod),
    ('GeoreferenceRemarks', t.GeoreferenceRemarks), ('Preparations', t.Preparations),
    ('OtherCatalogNumbers', t.OtherCatalogNumbers),
    ('RelatedResourceId', t.RelatedResourceId),
    ('RelationshipOfResource', t.RelationshipOfResource),
    ('TypeStatus', t.TypeStatus), ('EventTime', t.EventTime),
    ('VerbatimDepth', t.VerbatimDepth), ('DynamicProperties', t.DynamicProperties),
    ('MaximumElevationInMeters', t.MaximumElevationInMeters),
    ('MinimumElevationInMeters', t.MinimumElevationInMeters)
) v(Maal, Antall);

-- Maskeringens egne tekstfelt, malt BARE pa postene begge sider har maskert. De skal
-- vaere like, og de er de eneste radene i ObservationDetails der en forskjell betyr at
-- maskeringen har glippet og ikke at tolkningen avviker.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Maskering detaljer', v.Maal, ISNULL(v.Antall, 0), t.Felles, 0,
       'Tekstfeltene maskeringen rorer, pa poster BEGGE sider har maskert. Skal vaere 0.'
FROM (
    SELECT
        COUNT_BIG(*) AS Felles,
        SUM(CASE WHEN ISNULL(da.Locality COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.Locality COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS Locality,
        SUM(CASE WHEN ISNULL(da.Notes COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.Notes COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS Notes,
        SUM(CASE WHEN ISNULL(da.Habitat COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.Habitat COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS Habitat,
        SUM(CASE WHEN ISNULL(da.GeoreferenceRemarks COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.GeoreferenceRemarks COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS GeoreferenceRemarks,
        SUM(CASE WHEN ISNULL(da.DateTimeCollectedStr COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.DateTimeCollectedStr COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS DateTimeCollectedStr,
        SUM(CASE WHEN ISNULL(da.EventTime COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.EventTime COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS EventTime,
        SUM(CASE WHEN ISNULL(da.AssociatedReferences COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.AssociatedReferences COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS AssociatedReferences,
        SUM(CASE WHEN ISNULL(da.DynamicProperties COLLATE DATABASE_DEFAULT,'') <> ISNULL(db2.DynamicProperties COLLATE DATABASE_DEFAULT,'') THEN 1 ELSE 0 END) AS DynamicProperties
    FROM #par p
    JOIN $(A2Base).dbo.Observation oa ON oa.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A2Base).dbo.ObservationDetails da ON da.Id = oa.Id
    JOIN $(A3Base).dbo.Observation ob ON ob.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A3Base).dbo.ObservationDetails db2 ON db2.Id = ob.Id
    WHERE p.Maskert = 1 AND p.A3Maskert = 1
) t
CROSS APPLY (VALUES
    ('Locality', t.Locality), ('Notes', t.Notes), ('Habitat', t.Habitat),
    ('GeoreferenceRemarks', t.GeoreferenceRemarks),
    ('DateTimeCollectedStr', t.DateTimeCollectedStr), ('EventTime', t.EventTime),
    ('AssociatedReferences', t.AssociatedReferences),
    ('DynamicProperties', t.DynamicProperties)
) v(Maal, Antall);

----------------------------------------------------------------------------------------
-- 10. MediaFile
--
-- MASKERINGEN TOMMER MEDIELISTA, og rekkefolgen er ulik: Artskart 2 tommer den FOR
-- mediesteget har fylt den, Artskart 3 etter. Blir det forskjell, er det her den vises.
--
-- NOKKEL: ProxyId + Origin. Id-ene er identiteter og kan ikke matche pa tvers. Malt:
-- maks EN mediefil per observasjon i begge basene og ingen duplikate Origin per
-- observasjon -- men Origin er med i nokkelen likevel, sa malingen ikke stilner om det
-- endrer seg. Origin er NOT NULL i begge, sa den kan bruke som nokkel.
--
-- FINNES-FLAGG, IKKE "ER Size NULL". Size er NOT NULL i dag, men a utlede radens
-- eksistens fra en verdikolonne gir feil svar den dagen den blir nullbar.
--
-- Image og Downloaded sammenlignes ikke: 0 av 4 687 rader har bilde eller er lastet ned
-- i noen av basene. Nedlastingen er en egen jobb, ikke importen.
----------------------------------------------------------------------------------------

CREATE TABLE #media
(
    ProxyId nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL,
    Origin nvarchar(2000) COLLATE DATABASE_DEFAULT NOT NULL,
    a_Finnes bit NOT NULL,
    b_Finnes bit NOT NULL,
    a_Size int NULL, b_Size int NULL,
    a_Type int NULL, b_Type int NULL,
    a_Lisens nvarchar(1000) COLLATE DATABASE_DEFAULT NULL, b_Lisens nvarchar(1000) COLLATE DATABASE_DEFAULT NULL,
    a_Rettighet nvarchar(1000) COLLATE DATABASE_DEFAULT NULL, b_Rettighet nvarchar(1000) COLLATE DATABASE_DEFAULT NULL,
    a_Beskrivelse nvarchar(1000) COLLATE DATABASE_DEFAULT NULL, b_Beskrivelse nvarchar(1000) COLLATE DATABASE_DEFAULT NULL
);

-- Nokkelsettet er UNIONEN av begge sider, slik at en fil bare den ene har blir en rad
-- med finnes-flagget av. Et FULL OUTER JOIN midt i en kjede av inner joins ville gitt
-- rader der ProxyId selv er NULL.
INSERT #media (ProxyId, Origin, a_Finnes, b_Finnes, a_Size, b_Size, a_Type, b_Type,
               a_Lisens, b_Lisens, a_Rettighet, b_Rettighet, a_Beskrivelse, b_Beskrivelse)
SELECT k.ProxyId, k.Origin,
       CASE WHEN ma.Id IS NULL THEN 0 ELSE 1 END,
       CASE WHEN mb.Id IS NULL THEN 0 ELSE 1 END,
       ma.Size, mb.Size, ma.MediaFileTypeId, mb.MediaFileTypeId,
       ma.License COLLATE DATABASE_DEFAULT, mb.License COLLATE DATABASE_DEFAULT,
       ma.RightsHolder COLLATE DATABASE_DEFAULT, mb.RightsHolder COLLATE DATABASE_DEFAULT,
       ma.Description COLLATE DATABASE_DEFAULT, mb.Description COLLATE DATABASE_DEFAULT
FROM (
    SELECT p.ProxyId, ma.Origin COLLATE DATABASE_DEFAULT AS Origin
    FROM #par p
    JOIN $(A2Base).dbo.Observation oa ON oa.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A2Base).dbo.MediaFile ma ON ma.Observation_Id = oa.Id
    UNION
    SELECT p.ProxyId, mb.Origin COLLATE DATABASE_DEFAULT
    FROM #par p
    JOIN $(A3Base).dbo.Observation ob ON ob.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
    JOIN $(A3Base).dbo.MediaFile mb ON mb.Observation_Id = ob.Id
) k
LEFT JOIN $(A2Base).dbo.Observation oa2 ON oa2.ProxyId COLLATE DATABASE_DEFAULT = k.ProxyId
LEFT JOIN $(A2Base).dbo.MediaFile ma
       ON ma.Observation_Id = oa2.Id AND ma.Origin COLLATE DATABASE_DEFAULT = k.Origin
LEFT JOIN $(A3Base).dbo.Observation ob2 ON ob2.ProxyId COLLATE DATABASE_DEFAULT = k.ProxyId
LEFT JOIN $(A3Base).dbo.MediaFile mb
       ON mb.Observation_Id = ob2.Id AND mb.Origin COLLATE DATABASE_DEFAULT = k.Origin;

DECLARE @a2media bigint = (
    SELECT COUNT_BIG(*) FROM $(A2Base).dbo.MediaFile ma
    JOIN $(A2Base).dbo.Observation oa ON oa.Id = ma.Observation_Id
    WHERE oa.NodeId IN (SELECT NodeId FROM @noder));

DECLARE @a3media bigint = (
    SELECT COUNT_BIG(*) FROM $(A3Base).dbo.MediaFile mb
    JOIN $(A3Base).dbo.Observation ob ON ob.Id = mb.Observation_Id
    WHERE ob.NodeId IN (SELECT NodeId FROM @noder));

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
VALUES (@kjoring, 'MediaFile', 'Radantall',
        ABS(@a2media - @a3media), @a2media, 0,
        N'Differansen i antall mediefiler. Skal vaere 0.');

INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'MediaFile', v.Maal, ISNULL(v.Antall, 0), t.Felles, 0, NULL
FROM (
    SELECT
        COUNT_BIG(*) AS Felles,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 0 THEN 1 ELSE 0 END) AS BareIA2,
        SUM(CASE WHEN a_Finnes = 0 AND b_Finnes = 1 THEN 1 ELSE 0 END) AS BareIA3,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 1 AND ISNULL(a_Size,-1) <> ISNULL(b_Size,-1) THEN 1 ELSE 0 END) AS Size,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 1 AND ISNULL(a_Type,-1) <> ISNULL(b_Type,-1) THEN 1 ELSE 0 END) AS MediaFileTypeId,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 1 AND ISNULL(a_Lisens,'') <> ISNULL(b_Lisens,'') THEN 1 ELSE 0 END) AS License,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 1 AND ISNULL(a_Rettighet,'') <> ISNULL(b_Rettighet,'') THEN 1 ELSE 0 END) AS RightsHolder,
        SUM(CASE WHEN a_Finnes = 1 AND b_Finnes = 1 AND ISNULL(a_Beskrivelse,'') <> ISNULL(b_Beskrivelse,'') THEN 1 ELSE 0 END) AS Description
    FROM #media
) t
CROSS APPLY (VALUES
    ('Bare i Artskart 2', t.BareIA2), ('Bare i Artskart 3', t.BareIA3),
    ('Size', t.Size), ('MediaFileTypeId', t.MediaFileTypeId),
    ('License', t.License), ('RightsHolder', t.RightsHolder),
    ('Description', t.Description)
) v(Maal, Antall);

-- MEDIEFILER PA MASKERTE POSTER SKAL IKKE FINNES. Begge losningene tommer lista; at
-- Artskart 2 gjor det for mediesteget har fylt den er en rekkefolgefeil der, men
-- utfallet skal vaere det samme: null mediefiler.
INSERT dbo.Avvik (KjoringId, Omrade, Maal, Antall, Av, Forklart, Forklaring)
SELECT @kjoring, 'Maskering medier', v.Maal, ISNULL(v.Antall, 0),
       (SELECT COUNT_BIG(*) FROM #par WHERE Maskert = 1 OR A3Maskert = 1), 0,
       'Mediefiler pa maskerte poster. Skal vaere 0 i begge.'
FROM (
    SELECT
        (SELECT COUNT_BIG(*) FROM #par p
         JOIN $(A2Base).dbo.Observation oa ON oa.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
         JOIN $(A2Base).dbo.MediaFile ma ON ma.Observation_Id = oa.Id
         WHERE p.Maskert = 1) AS IA2,
        (SELECT COUNT_BIG(*) FROM #par p
         JOIN $(A3Base).dbo.Observation ob ON ob.ProxyId COLLATE DATABASE_DEFAULT = p.ProxyId
         JOIN $(A3Base).dbo.MediaFile mb ON mb.Observation_Id = ob.Id
         WHERE p.A3Maskert = 1) AS IA3
) t
CROSS APPLY (VALUES
    ('Mediefiler pa maskert post i Artskart 2', t.IA2),
    ('Mediefiler pa maskert post i Artskart 3', t.IA3)
) v(Maal, Antall);
----------------------------------------------------------------------------------------
-- Rapport
----------------------------------------------------------------------------------------

-- RESTEN ER TALLET SOM BETYR NOE. En kolonne med 4 013 avvik der 3 993 er attribuert
-- har 20 å undersøke, og «4 013 UFORKLART» leser som noe helt annet. Resten vises
-- derfor ved siden av, og den sorterer rapporten.
SELECT a.Omrade, a.Maal, a.Antall, a.Av,
       Rest = CASE WHEN f.Antall IS NULL THEN NULL ELSE a.Antall - f.Antall END,
       Status = CASE WHEN a.Antall = 0 THEN 'likt'
                     WHEN a.Forklart = 1 THEN 'forklart'
                     WHEN f.Antall > 0 THEN '** REST ' + CAST(a.Antall - f.Antall AS varchar(12)) + ' **'
                     ELSE '** UFORKLART **' END,
       a.Forklaring
FROM dbo.Avvik a
LEFT JOIN dbo.Avvik f
  ON f.KjoringId = a.KjoringId AND f.Omrade = 'Observation forklart' AND f.Maal = a.Maal
     AND a.Omrade = 'Observation'
WHERE a.KjoringId = @kjoring
ORDER BY CASE WHEN a.Antall = 0 THEN 3 WHEN a.Forklart = 1 THEN 2
              WHEN f.Antall > 0 THEN 1 ELSE 0 END,
         a.Omrade, a.Maal;

DROP TABLE #a2obs; DROP TABLE #a3obs; DROP TABLE #par;
DROP TABLE #bare_a2; DROP TABLE #bare_a3; DROP TABLE #taxonsavvik; DROP TABLE #svalbard;
DROP TABLE #locpar; DROP TABLE #a2la; DROP TABLE #a3la;
DROP TABLE #sens; DROP TABLE #media;
