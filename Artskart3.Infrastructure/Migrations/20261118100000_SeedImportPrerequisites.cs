using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// De tre oppslagstabellene importen ikke kan kjøre uten, og som ingen migrasjon
/// fylte. Fase 9.
///
/// HVORFOR DEN FINNES. Nulldagsimporten går mot en TOM base, og da er dette ikke
/// referansedata man «også bør ha» — det er tre harde stopp:
///
/// <list type="bullet">
/// <item><c>ProsessEngineHistory</c> — <c>ImportService.HentProsessmotorId</c> leser
/// <c>MAX(Id)</c> og KASTER på en tom tabell: «Uten en prosessmotor-Id kan ingen post
/// merkes med hvilken versjon av tolkningen som skrev den». Første node feiler.</item>
/// <item><c>Tag</c> — importen setter <c>QualityIssue</c>, <c>HasImage</c>,
/// <c>Absent</c> og <c>Sensitive</c> på poster, og <c>ObservationTags.TagId</c> har
/// fremmednøkkel hit. Første bunt med en tagget post velter HELE runden, ikke bare
/// den posten.</item>
/// <item><c>MediaFileType</c> — <c>MediaFile.MediaFileTypeId</c> er <c>NOT NULL</c>
/// med fremmednøkkel. Enhver node med bilder eller lyd feiler.</item>
/// </list>
///
/// VERDIENE ER MÅLT, IKKE FUNNET OPP. Alle tre er lest ut av
/// <c>Artskart3IndexProdLikeTestMigrations</c>, som er speilet av Artskart 2.
///
/// <c>Tag</c>-id-ene er dessuten kontrollert mot enumen
/// <c>Artskart3.Core.Domain.Enums.Tag</c> — de ti verdiene og navnene stemmer én til
/// én. Avviker de, skriver importen en <c>TagId</c> som betyr noe annet enn koden
/// tror.
///
/// PROSESSMOTOREN ER ARTSKART 2s FEM RADER, ikke en ny A3-rad, og det er et bevisst
/// valg: <c>MAX(Id)</c> blir 4, som er verdien BEGGE gullbasene har på hver eneste
/// observasjon (62 823 653 i Artskart 2, 64 575 583 i Artskart 3). En egen A3-rad med
/// Id 5 ville gjort kolonnen til et avvik i paritetsmålingen, og den ville dessuten
/// kastet bort revisjonssporet: radene forteller HVA som endret seg i tolkningen, og
/// de er skrevet fem ganger på ni år.
///
/// IDEMPOTENT. Migrasjonen kjøres i alle miljøer, også baser som alt har radene fra
/// Artskart 2. Hver innsetting er derfor vaktet med <c>NOT EXISTS</c> på Id.
///
/// INGEN AV TABELLENE HAR IDENTITY på <c>Id</c>, så verdiene settes direkte uten
/// <c>IDENTITY_INSERT</c>.
/// </summary>
public partial class SeedImportPrerequisites : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DECLARE @naa datetime2 = SYSUTCDATETIME();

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
            """);

        migrationBuilder.Sql("""
            DECLARE @naa datetime2 = SYSUTCDATETIME();

            -- Navnene og id-ene er enumen Artskart3.Core.Domain.Enums.Tag.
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
            """);

        migrationBuilder.Sql("""
            DECLARE @naa datetime2 = SYSUTCDATETIME();

            INSERT INTO dbo.MediaFileType (Id, MediaTypeName, MimeType, CreatedAt, UpdatedAt, IsDeleted)
            SELECT v.Id, v.MediaTypeName, v.MimeType, @naa, @naa, 0
            FROM (VALUES
                (1, N'Jpeg', N'image/jpeg'),
                (2, N'Audio', N'audio/mp3')
            ) AS v(Id, MediaTypeName, MimeType)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.MediaFileType m WHERE m.Id = v.Id);
            """);
    }

    /// <summary>
    /// SLETTER IKKE RADENE. <c>Observation</c>, <c>ObservationTags</c> og
    /// <c>MediaFile</c> peker på dem med fremmednøkler, så en <c>DELETE</c> ville
    /// feilet på en base med data — og lyktes, ødeleggende, på en base uten.
    /// Oppslagsverdier er ikke noe man ruller tilbake.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
