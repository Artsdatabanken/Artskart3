using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Kartutsnittet mot flatelokaliteter.
///
/// FEILEN SOM RETTES. Utsnittsfilteret sammenlignet <c>Location.East/North</c> med
/// utsnittet. For et punkt ER det punktet, men for en flate er det tyngdepunktet: en
/// kommune, en innsjø eller et transekt som strekker seg inn i utsnittet, men har
/// tyngdepunkt utenfor, falt helt ut av søket. Det gjelder 75 999 av 5 100 794
/// lokaliteter, og de bærer 3,9 millioner observasjoner.
///
/// HVORFOR INTEGRASJONSTEST. Rettelsen ER en SQL-oversettelse: <c>STIntersects</c> mot
/// det spatiale indekset, unionert med punktstien. Ingen in-memory-provider oversetter
/// det, og SRID-en må stemme — <c>STIntersects</c> mellom to ulike SRID-er svarer NULL,
/// ikke «nei», så en feil der gir null treff i stillhet.
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class UtsnittFlaterIntegrationTests
{
    private const int NodeId = 9047;

    /// <summary>Utsnittet testen søker i: 10 km × 10 km.</summary>
    private const int MinX = 600_000;
    private const int MaxX = 610_000;
    private const int MinY = 6_600_000;
    private const int MaxY = 6_610_000;

    private readonly DatabaseFixture _db;

    public UtsnittFlaterIntegrationTests(DatabaseFixture db) => _db = db;

    /// <summary>
    /// Fem lokaliteter. Den første er poenget: en flate som dekker 630 000–640 000 i øst,
    /// altså utenfor utsnittet, OG 605 000–615 000, altså inn i det. Tyngdepunktet ligger
    /// utenfor, så East/North-predikatet alene finner den ikke.
    /// </summary>
    private static string Såkorn(int srid) => $"""
        SET XACT_ABORT ON;

        DECLARE @srid int = {srid};

        -- Flate som strekker seg INN i utsnittet, med tyngdepunkt utenfor.
        INSERT INTO dbo.Location (LookupId, NodeId, East, North, TimeStamp, Geometry, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('{NodeId}_flate_inn', {NodeId}, 622500, 6605000, SYSUTCDATETIME(),
            geometry::STGeomFromText('POLYGON((605000 6604000, 640000 6604000, 640000 6606000, 605000 6606000, 605000 6604000))', @srid),
            SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        DECLARE @flateInn int = SCOPE_IDENTITY();

        -- Flate helt utenfor utsnittet.
        INSERT INTO dbo.Location (LookupId, NodeId, East, North, TimeStamp, Geometry, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('{NodeId}_flate_ut', {NodeId}, 700000, 6605000, SYSUTCDATETIME(),
            geometry::STGeomFromText('POLYGON((690000 6604000, 710000 6604000, 710000 6606000, 690000 6606000, 690000 6604000))', @srid),
            SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        DECLARE @flateUt int = SCOPE_IDENTITY();

        -- Punkt inne i utsnittet. Kontrollen som sier at punktstien er urørt.
        INSERT INTO dbo.Location (LookupId, NodeId, East, North, TimeStamp, Geometry, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('{NodeId}_punkt_inn', {NodeId}, 605000, 6605000, SYSUTCDATETIME(),
            geometry::STPointFromText('POINT(605000 6605000)', @srid),
            SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        DECLARE @punktInn int = SCOPE_IDENTITY();

        -- Lokalitet uten geometri inne i utsnittet. GeometryTypeId blir 0, ikke punkt.
        INSERT INTO dbo.Location (LookupId, NodeId, East, North, TimeStamp, Geometry, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('{NodeId}_uten_geometri', {NodeId}, 606000, 6606000, SYSUTCDATETIME(),
            NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        DECLARE @utenGeometri int = SCOPE_IDENTITY();

        -- Punkt utenfor utsnittet.
        INSERT INTO dbo.Location (LookupId, NodeId, East, North, TimeStamp, Geometry, CreatedAt, UpdatedAt, IsDeleted)
        VALUES ('{NodeId}_punkt_ut', {NodeId}, 650000, 6605000, SYSUTCDATETIME(),
            geometry::STPointFromText('POINT(650000 6605000)', @srid),
            SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        DECLARE @punktUt int = SCOPE_IDENTITY();

        DECLARE @taxon int = (SELECT TOP 1 Id FROM dbo.Taxon ORDER BY Id);
        DECLARE @basis int = (SELECT TOP 1 Id FROM dbo.BasisOfRecord ORDER BY Id);
        DECLARE @gruppe int = (SELECT TOP 1 Id FROM dbo.TaxonGroup ORDER BY Id);

        -- ObservationEntityIndex har ingen fremmednokkel til Observation, saa radene kan
        -- settes inn direkte. Det er nettopp tabellen utsnittsfilteret leser.
        INSERT INTO dbo.ObservationEntityIndex
            (ObservationId, LocationId, EntityTypeId, EntityId, BasisOfRecordId, TaxonGroupId,
             RegistrationStatusId, HasMediaFiles, ChangedByAnnotation, Sensitive,
             Introduced, UncertainIdentification, HiddenByAnnotation)
        SELECT v.ObservationId, v.LocationId, 1, @taxon, @basis, @gruppe, 1, 0, 0, 0, 0, 0, 0
        FROM (VALUES
            (-{NodeId}1, @flateInn),
            (-{NodeId}2, @flateUt),
            (-{NodeId}3, @punktInn),
            (-{NodeId}4, @utenGeometri),
            (-{NodeId}5, @punktUt)
        ) AS v(ObservationId, LocationId);

        SELECT @flateInn AS FlateInn, @flateUt AS FlateUt, @punktInn AS PunktInn, @utenGeometri AS UtenGeometri,
               @punktUt AS PunktUt;
        """;

    private sealed record Treff(int FlateInn, int FlateUt, int PunktInn, int UtenGeometri, int PunktUt, int[] Funnet);

    private const string Matrikkelenhet = "9047-1/1";

    /// <summary>
    /// Kjører søket i en transaksjon som rulles tilbake. Gir lokalitets-id-ene søket fant.
    /// Med <paramref name="somMatrikkelenhet"/> søkes det i tillegg på en matrikkelenhet med
    /// alle lokalitetene.
    /// </summary>
    private async Task<Treff> Søk(bool somMatrikkelenhet = false)
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        // SRID-en må være den samme som resten av basen bruker, ellers svarer
        // STIntersects NULL og testen ville målt SRID-feilen i stedet for filteret.
        int srid;

        await using (var les = new SqlCommand(
            "SELECT TOP 1 Geometry.STSrid FROM dbo.Location WHERE Geometry IS NOT NULL;",
            tilkobling, transaksjon))
        {
            srid = await les.ExecuteScalarAsync() as int? ?? 25833;
        }

        int flateInn, flateUt, punktInn, utenGeometri, punktUt;

        await using (var kommando = new SqlCommand(Såkorn(srid), tilkobling, transaksjon))
        await using (var leser = await kommando.ExecuteReaderAsync())
        {
            (await leser.ReadAsync()).Should().BeTrue("såkornet skal gi tilbake id-ene");

            flateInn = leser.GetInt32(0);
            flateUt = leser.GetInt32(1);
            punktInn = leser.GetInt32(2);
            utenGeometri = leser.GetInt32(3);
            punktUt = leser.GetInt32(4);
        }

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        var repository = new SearchRepository(
            context,
            NullLogger<SearchRepository>.Instance,
            Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(),
            new StubTaxonHierarchyService(),
            new StubCadastralUnitService(new Dictionary<string, int[]>
            {
                [Matrikkelenhet] = [flateInn, flateUt, punktInn, utenGeometri, punktUt],
            }),
            new StubCustomAreaService());

        var treff = await repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            Envelope = new EnvelopeDto { MinX = MinX, MinY = MinY, MaxX = MaxX, MaxY = MaxY },
            CadastralUnitIds = somMatrikkelenhet ? [Matrikkelenhet] : null,
        });

        await transaksjon.RollbackAsync();

        return new Treff(flateInn, flateUt, punktInn, utenGeometri, punktUt, [.. treff.Select(x => x.Id)]);
    }

    /// <summary>
    /// Flaten strekker seg inn i utsnittet, men tyngdepunktet ligger 12 km utenfor. Før
    /// rettelsen falt den ut, og det er denne testen som fanger en tilbakerulling.
    /// </summary>
    [Fact]
    public async Task Finner_en_flate_som_nar_inn_i_utsnittet()
    {
        var t = await Søk();

        t.Funnet.Should().Contain(t.FlateInn,
            "flaten dekker 605 000–640 000 i øst og når inn i utsnittet, selv om East/North ligger utenfor");
    }

    /// <summary>Punktstien skal være urørt — den er 98,5 % av lokalitetene.</summary>
    [Fact]
    public async Task Finner_fortsatt_punktet_inne_i_utsnittet()
    {
        var t = await Søk();

        t.Funnet.Should().Contain(t.PunktInn);
    }

    /// <summary>Uten geometri finnes bare East/North å gå etter.</summary>
    [Fact]
    public async Task Finner_en_lokalitet_uten_geometri_inne_i_utsnittet()
    {
        var t = await Søk();

        t.Funnet.Should().Contain(t.UtenGeometri);
    }

    /// <summary>
    /// Vakten mot at rettelsen tar med alt: en flate helt utenfor utsnittet skal ikke
    /// med. Uten denne ville en for romslig geometritest sett ut som en suksess.
    /// </summary>
    [Fact]
    public async Task Tar_ikke_med_en_flate_utenfor_utsnittet()
    {
        var t = await Søk();

        t.Funnet.Should().NotContain([t.FlateUt, t.PunktUt]);
    }

    /// <summary>
    /// En matrikkelenhet snevres inn til utsnittet før søket, og da står utsnittet ikke i
    /// hovedspørringen. Svaret skal være det samme som med utsnittet alene.
    /// </summary>
    [Fact]
    public async Task Matrikkelenhet_gir_lokalitetene_i_utsnittet()
    {
        var t = await Søk(somMatrikkelenhet: true);

        t.Funnet.Should().BeEquivalentTo([t.FlateInn, t.PunktInn, t.UtenGeometri]);
    }
}
