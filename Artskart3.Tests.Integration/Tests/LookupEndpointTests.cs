using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.IO;
using AreaType = Artskart3.Core.Domain.Enums.AreaType;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class LookupEndpointTests : IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public LookupEndpointTests(DatabaseFixture db)
    {
        _factory = new CustomWebApplicationFactory(db.ConnectionString, false);
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-CSRF", "1");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Categories
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetCategories_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Categories");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetCategories_ResponseContentTypeIsApplicationJson()
    {
        var response = await _client.GetAsync("/api/Lookup/Categories");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/CadastralUnit
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetCadastralUnit_WithInvalidFormat_Returns400()
    {
        // Et ukjent navn på rate limit-policyen ville gitt 500 her.
        var response = await _client.GetAsync("/api/Lookup/CadastralUnit?id=abc");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/BasisOfRecords
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetBasisOfRecords_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/BasisOfRecords");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetBasisOfRecords_OmitsTypesWithoutObservations()
    {
        int[] ids = [930101, 930102, 930103];
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            context.Set<BasisOfRecord>().AddRange(
                new BasisOfRecord { Id = ids[0], Name = "TestMedFunn", Variants = "TestMedFunn", ObservationCount = 5 },
                new BasisOfRecord { Id = ids[1], Name = "TestNullFunn", Variants = "TestNullFunn", ObservationCount = null },
                new BasisOfRecord { Id = ids[2], Name = "TestNullteFunn", Variants = "TestNullteFunn", ObservationCount = 0 });
            await context.SaveChangesAsync();
        }

        try
        {
            var response = await _client.GetAsync("/api/Lookup/BasisOfRecords");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var returnedIds = (await response.Content.ReadFromJsonAsync<JsonElement>())
                .EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToList();
            returnedIds.Should().Contain(ids[0]);
            returnedIds.Should().NotContain([ids[1], ids[2]]);
        }
        finally
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            await context.Set<BasisOfRecord>().Where(b => ids.Contains(b.Id)).ExecuteDeleteAsync();
        }
    }
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Behaviors
    // -----------------------------------------------------------------------
    // GET /api/Lookup/Behaviors
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetBehaviors_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Behaviors");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetBehaviors_OmitsBehaviorsWithoutObservations()
    {
        int[] ids = [930201, 930202, 930203];
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            context.Set<Behavior>().AddRange(
                new Behavior { Id = ids[0], Name = "TestMedFunn", Variants = "TestMedFunn", ObservationCount = 5 },
                new Behavior { Id = ids[1], Name = "TestNullFunn", Variants = "TestNullFunn", ObservationCount = null },
                new Behavior { Id = ids[2], Name = "TestNullteFunn", Variants = "TestNullteFunn", ObservationCount = 0 });
            await context.SaveChangesAsync();
        }

        try
        {
            var response = await _client.GetAsync("/api/Lookup/Behaviors");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var returnedIds = (await response.Content.ReadFromJsonAsync<JsonElement>())
                .EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToList();
            returnedIds.Should().Contain(ids[0]);
            returnedIds.Should().NotContain([ids[1], ids[2]]);
        }
        finally
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            await context.Set<Behavior>().Where(b => ids.Contains(b.Id)).ExecuteDeleteAsync();
        }
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Institutions
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetInstitutions_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Institutions");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/SearchOrganizations
    // -----------------------------------------------------------------------


    [Fact]
    public async Task GetSearchOrganizations_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Organizations?search=test&maxCount=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Datasets
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSearchDatasets_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Datasets?search=a&maxCount=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    /// <summary>
    /// Blankt søk avvises av modellvalideringen til [ApiController] med «The search
    /// field is required», FØR handlingen kjører. IsNullOrWhiteSpace-vakten inne i
    /// endepunktet er derfor uåtakelig over HTTP — den dekker bare direkte kall på
    /// metoden. Testen fester det som faktisk skjer, ikke det vakten antyder.
    /// </summary>
    [Fact]
    public async Task GetSearchDatasets_WithBlankSearch_Returns400()
    {
        var response = await _client.GetAsync("/api/Lookup/Datasets?search=%20");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Projects
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSearchProjects_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/Projects?search=a&maxCount=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetSearchProjects_WithMaxCountOutOfRange_Returns400()
    {
        var response = await _client.GetAsync("/api/Lookup/Projects?search=a&maxCount=0");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/CatalogNumbers
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSearchCatalogNumbers_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/CatalogNumbers?search=10&maxCount=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    /// <summary>
    /// Minstelengden håndheves på serveren, ikke bare i typeaheaden: endepunktet
    /// kan kalles direkte, og et prefikssøk på ett tegn ville skannet 61M rader.
    /// </summary>
    [Fact]
    public async Task GetSearchCatalogNumbers_WithSearchShorterThanMinimum_ReturnsEmptyArray()
    {
        var response = await _client.GetAsync("/api/Lookup/CatalogNumbers?search=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetArrayLength().Should().Be(0);
    }

    // -----------------------------------------------------------------------
    // Eksakt oppslag paa ProxyId / OccurrenceId
    //
    // Artskart 2 soekte paa katalognummer, ProxyId og OccurrenceId under ett, med
    // LIKE '%x%'. Maalt paa produksjonslik kopi koster det 12,2 s og 29,0 s per
    // soek, saa de to URN-kolonnene matches eksakt i stedet. Prefiks er ikke et
    // alternativ: katalognummeret ligger til SLUTT i dem
    // (biofokus/biofokus/104168), saa 'x%' ville aldri truffet.
    // -----------------------------------------------------------------------

    private const string SeededProxyId = "biofokus/biofokus/104168";
    private const int SeededObservationId = 8368071;

    [Fact]
    public async Task GetSearchCatalogNumbers_WithExactProxyId_ReturnsThatObservation()
    {
        var response = await _client.GetAsync(
            $"/api/Lookup/CatalogNumbers?search={Uri.EscapeDataString(SeededProxyId)}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var ider = doc.RootElement.EnumerateArray()
            .SelectMany(m => m.GetProperty("observationIds").EnumerateArray())
            .Select(id => id.GetInt32())
            .ToList();

        ider.Should().Contain(SeededObservationId,
            "et innlimt ProxyId skal finne observasjonen sin");
    }

    /// <summary>
    /// Sorteringen i databasen er case-insensitiv, og ProxyId og OccurrenceId er
    /// samme verdi med ulik bokstavstoerrelse. Kopierer brukeren fra en kilde som
    /// versaliserer, skal treffet vaere det samme.
    /// </summary>
    [Fact]
    public async Task GetSearchCatalogNumbers_WithExactProxyIdInUpperCase_ReturnsSameObservation()
    {
        var response = await _client.GetAsync(
            $"/api/Lookup/CatalogNumbers?search={Uri.EscapeDataString(SeededProxyId.ToUpperInvariant())}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var ider = doc.RootElement.EnumerateArray()
            .SelectMany(m => m.GetProperty("observationIds").EnumerateArray())
            .Select(id => id.GetInt32())
            .ToList();

        ider.Should().Contain(SeededObservationId);
    }

    /// <summary>
    /// Bare EKSAKT treff. Et halvt ProxyId skal ikke gi noe - ellers er vi tilbake
    /// til delstrengsoeket som kostet 12-29 sekunder.
    /// </summary>
    [Fact]
    public async Task GetSearchCatalogNumbers_WithPartialProxyId_ReturnsNothingForIt()
    {
        var delvis = SeededProxyId[..12];

        var response = await _client.GetAsync(
            $"/api/Lookup/CatalogNumbers?search={Uri.EscapeDataString(delvis)}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var ider = doc.RootElement.EnumerateArray()
            .SelectMany(m => m.GetProperty("observationIds").EnumerateArray())
            .Select(id => id.GetInt32())
            .ToList();

        ider.Should().NotContain(SeededObservationId,
            "delvis ProxyId er ikke stoettet - eksakt treff er hele poenget");
    }

    /// <summary>
    /// Katalognummersoeket skal fortsatt virke som prefikssoek. Regresjonsvakt for
    /// at det eksakte oppslaget ikke fortrenger den opprinnelige oppfoerselen.
    /// </summary>
    [Fact]
    public async Task GetSearchCatalogNumbers_WithCatalogNumberPrefix_StillReturnsMatches()
    {
        var response = await _client.GetAsync("/api/Lookup/CatalogNumbers?search=10416");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        doc.RootElement.GetArrayLength().Should().BeGreaterThan(0,
            "prefikssoek paa katalognummer er den opprinnelige funksjonen");
    }

    [Fact]
    public async Task GetSearchCatalogNumbers_WithUnknownIdentifier_ReturnsEmptyArray()
    {
        var response = await _client.GetAsync(
            "/api/Lookup/CatalogNumbers?search=finnes-helt-sikkert-ikke-42");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetArrayLength().Should().Be(0);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Areas
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetAreas_Returns200WithJsonObject()
    {
        var response = await _client.GetAsync("/api/Lookup/Areas");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/RestrictedAreaOutline
    // -----------------------------------------------------------------------

    /// <summary>
    /// Hjørnet midt på sørkanten ligger en halv meter utenfor linjen og forsvinner i forenklingen.
    /// </summary>
    [Fact]
    public async Task GetRestrictedAreaOutline_WithKnownFid_ReturnsSimplifiedOutlineAndExtent()
    {
        const string fid = "Naturbase VV99990001";
        await AddRestrictedAreaAsync(
            fid, "POLYGON ((262000 6650000, 262500 6650000.5, 263000 6650000, 263000 6651000, 262000 6651000, 262000 6650000))");

        try
        {
            var response = await _client.GetAsync("/api/Lookup/RestrictedAreaOutline?fid=Naturbase%20VV99990001");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("fid").GetString().Should().Be(fid);
            var wkt = doc.RootElement.GetProperty("wktPolygon").GetString();
            wkt.Should().StartWith("POLYGON").And.NotContain("262500");
            var extent = doc.RootElement.GetProperty("extent");
            extent.GetProperty("minX").GetDouble().Should().Be(262000);
            extent.GetProperty("minY").GetDouble().Should().Be(6650000);
            extent.GetProperty("maxX").GetDouble().Should().Be(263000);
            extent.GetProperty("maxY").GetDouble().Should().Be(6651000);
        }
        finally
        {
            await RemoveAreaAsync(fid);
        }
    }

    [Fact]
    public async Task GetRestrictedAreaOutline_WithEmptyGeometry_Returns404()
    {
        const string fid = "Naturbase VV99990003";
        await AddRestrictedAreaAsync(fid, "POLYGON EMPTY");

        try
        {
            var response = await _client.GetAsync("/api/Lookup/RestrictedAreaOutline?fid=Naturbase%20VV99990003");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await RemoveAreaAsync(fid);
        }
    }

    private async Task AddRestrictedAreaAsync(string fid, string wkt)
    {
        var geometry = new WKTReader().Read(wkt);
        geometry.SRID = 32633;

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        context.Set<Area>().Add(new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = fid,
            Name = "Testreservatet",
            AreaTypeId = (int)AreaType.RestrictedArea,
            ZoomLevel = 0,
            ParentFid = "",
            SyncDateTime = DateTime.UtcNow,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
            WktPolygon = geometry,
        });
        await context.SaveChangesAsync();
    }

    private async Task RemoveAreaAsync(string fid)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        await context.Set<Area>().Where(a => a.Fid == fid).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task GetRestrictedAreaOutline_WithUnknownFid_Returns404()
    {
        var response = await _client.GetAsync("/api/Lookup/RestrictedAreaOutline?fid=Naturbase%20VV99990002");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetRestrictedAreaOutline_WithBlankFid_Returns400()
    {
        var response = await _client.GetAsync("/api/Lookup/RestrictedAreaOutline?fid=%20");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/TaxonGroups
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetTaxonGroups_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/TaxonGroups");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/TaxonTree
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetTaxonTree_WithoutParent_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/TaxonTree");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetTaxonTree_WithParentTaxonId_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/Lookup/TaxonTree?parentTaxonId=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/TaxonAncestry
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetTaxonAncestry_WithoutIds_Returns200WithEmptyArray()
    {
        var response = await _client.GetAsync("/api/Lookup/TaxonAncestry");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task GetTaxonAncestry_WithIds_Returns200WithOneEntryPerDistinctId()
    {
        var response = await _client.GetAsync("/api/Lookup/TaxonAncestry?taxonIds=1&taxonIds=2&taxonIds=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(2);

        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            entry.TryGetProperty("id", out _).Should().BeTrue();
            entry.TryGetProperty("parentIds", out var parentIds).Should().BeTrue();
            parentIds.ValueKind.Should().Be(JsonValueKind.Array);
        }
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/CadastralUnit
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetCadastralUnit_WithIncompleteNumber_Returns400()
    {
        var response = await _client.GetAsync("/api/Lookup/CadastralUnit?id=1101-1");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// Kartverket byttes ut med en stub, så testen sjekker ruting, normalisering og
    /// JSON-formen uten å være avhengig av nettverket.
    /// </summary>
    [Fact]
    public async Task GetCadastralUnit_WithKnownNumber_ReturnsNormalizedIdAndOutline()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ICadastralUnitService>(new StubCadastralUnitService(new() { ["1101-1/2"] = [1] }))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        var response = await client.GetAsync("/api/Lookup/CadastralUnit?id=1101-01%2F2");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("id").GetString().Should().Be("1101-1/2");
        doc.RootElement.GetProperty("wktPolygon").GetString().Should().StartWith("MULTIPOLYGON");
    }

    [Fact]
    public async Task GetCadastralUnit_WithUnknownNumber_Returns404()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ICadastralUnitService>(new StubCadastralUnitService())));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        var response = await client.GetAsync("/api/Lookup/CadastralUnit?id=1101-99999%2F1");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -----------------------------------------------------------------------
    // POST /api/Lookup/CustomArea
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LookupCustomArea_WithInvalidPolygon_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Lookup/CustomArea", new { wkt = "POLYGON ((0 0, 10 0, 0 0))" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// Den ekte tjenesten mot testdatabasen, så også oppsettet i DI blir prøvd.
    /// </summary>
    [Fact]
    public async Task LookupCustomArea_WithSmallArea_CanBeUsed()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/Lookup/CustomArea", new { wkt = "POLYGON ((262000 6650000, 263000 6650000, 263000 6651000, 262000 6650000))" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("tooManyLocations").GetBoolean().Should().BeFalse();
        doc.RootElement.GetProperty("maxLocationCount").GetInt32().Should().Be(SearchConstants.MaxCustomAreaLocations);
    }

    [Fact]
    public async Task LookupCustomArea_WithTooManyLocations_SaysSo()
    {
        const string wkt = "POLYGON ((0 0, 1000 0, 1000 1000, 0 0))";
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ICustomAreaService>(new StubCustomAreaService(new() { [wkt] = null }))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        var response = await client.PostAsJsonAsync("/api/Lookup/CustomArea", new { wkt });
        var search = await client.PostAsJsonAsync("/api/Search/LocationCount", new { customAreaWkt = wkt });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("tooManyLocations").GetBoolean().Should().BeTrue();
        search.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // Omvendte oppslag for lagrede filtre
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetOrganizationById_WithUnknownId_Returns404()
    {
        var response = await _client.GetAsync("/api/Lookup/Organizations/999999999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetOrganizationById_WithExistingOrganization_ReturnsName()
    {
        int organizationId;
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            const int organizationTypeId = 9003;
            if (!await context.OrganizationTypes.AnyAsync(t => t.Id == organizationTypeId))
            {
                context.OrganizationTypes.Add(new OrganizationType { Id = organizationTypeId, Name = "Test", Description = "Test" });
            }
            var organization = new Organization { Name = "Testprosjekt for lagrede filter", OrganizationTypeId = organizationTypeId, DateCreated = DateTime.UtcNow, DateModified = DateTime.UtcNow };
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();
            organizationId = organization.Id;
        }

        var response = await _client.GetAsync($"/api/Lookup/Organizations/{organizationId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("name").GetString().Should().Be("Testprosjekt for lagrede filter");
        doc.RootElement.GetProperty("organizationTypeId").GetInt32().Should().Be(9003);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Artskart2Bookmarks/{id}
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetArtskart2Bookmark_WithUnknownId_Returns404()
    {
        var response = await _client.GetAsync($"/api/Lookup/Artskart2Bookmarks/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetArtskart2Bookmark_WithStoredBookmark_ReturnsItsFilterJson()
    {
        // Artskart 2 lagret GUID-en som første felt i JSON-en, ikke som tabellens Id.
        var id = Guid.NewGuid();
        var serializedFilter = $"{{\"Id\":\"{id}\",\"Name\":\"Brugde\",\"TaxonIds\":[26016]}}";
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
            context.Set<Filter>().Add(new Filter { Name = "Brugde", SerializedFilter = serializedFilter });
            await context.SaveChangesAsync();
        }

        var response = await _client.GetAsync($"/api/Lookup/Artskart2Bookmarks/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("Id").GetString().Should().Be(id.ToString());
        doc.RootElement.GetProperty("TaxonIds")[0].GetInt32().Should().Be(26016);
    }

    // -----------------------------------------------------------------------
    // GET /api/Lookup/Areas/Search og /api/Lookup/Areas/{id}
    // -----------------------------------------------------------------------

    /// <summary>
    /// Et historisk område uten lokasjoner i HistoricalAreaLocation ville gitt et tomt
    /// søk, så det skal ikke tilbys.
    /// </summary>
    [Fact]
    public async Task SearchAreas_ReturnsHistoricalAreasOnlyWhenTheyHaveLocations()
    {
        var (linked, unlinked) = await SeedHistoricalAreasAsync("Arealsøk historisk");

        try
        {
            var response = await _client.GetAsync("/api/Lookup/Areas/Search?search=Arealsøk%20historisk");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var ids = doc.RootElement.EnumerateArray().Select(a => a.GetProperty("id").GetInt32()).ToList();
            ids.Should().Contain(linked.Id).And.NotContain(unlinked.Id);

            var area = doc.RootElement.EnumerateArray().Single(a => a.GetProperty("id").GetInt32() == linked.Id);
            area.GetProperty("isCurrent").GetBoolean().Should().BeFalse();
            area.GetProperty("endYear").GetInt32().Should().Be(2020);
        }
        finally
        {
            await RemoveAreasAsync(linked.Id, unlinked.Id);
        }
    }

    [Fact]
    public async Task SearchAreas_WithMaxCountOutOfRange_Returns400()
    {
        var response = await _client.GetAsync("/api/Lookup/Areas/Search?search=oslo&maxCount=0");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetAreaById_WithHistoricalArea_ReturnsIt()
    {
        var (linked, unlinked) = await SeedHistoricalAreasAsync("Arealoppslag historisk");

        try
        {
            var response = await _client.GetAsync($"/api/Lookup/Areas/{unlinked.Id}");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("name").GetString().Should().Be(unlinked.Name);
        }
        finally
        {
            await RemoveAreasAsync(linked.Id, unlinked.Id);
        }
    }

    [Fact]
    public async Task GetAreaById_WithUnknownId_Returns404()
    {
        var response = await _client.GetAsync("/api/Lookup/Areas/2147483647");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<(Area Linked, Area Unlinked)> SeedHistoricalAreasAsync(string name)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var linked = HistoricalMunicipality($"{name} med lokasjoner");
        var unlinked = HistoricalMunicipality($"{name} uten lokasjoner");
        context.Set<Area>().AddRange(linked, unlinked);
        await context.SaveChangesAsync();
        context.Set<HistoricalAreaLocation>().Add(new HistoricalAreaLocation { AreaId = linked.Id, LocationId = 1 });
        await context.SaveChangesAsync();
        return (linked, unlinked);
    }

    private static Area HistoricalMunicipality(string name) => new()
    {
        DocumentId = Guid.NewGuid().ToString("N"),
        Fid = "9902",
        Name = name,
        AreaTypeId = 1,
        ParentFid = "99",
        SyncDateTime = DateTime.UtcNow,
        Bbox = "bbox",
        TimeStamp = new DateTime(2019, 1, 29),
        IsCurrent = false,
    };

    private async Task RemoveAreasAsync(params int[] areaIds)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        await context.Set<HistoricalAreaLocation>().Where(h => areaIds.Contains(h.AreaId)).ExecuteDeleteAsync();
        await context.Set<Area>().Where(a => areaIds.Contains(a.Id)).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task GetCatalogNumberByObservationIds_WithSeededObservation_ReturnsCatalogNumber()
    {
        var response = await _client.PostAsJsonAsync("/api/Lookup/CatalogNumbers/ByObservationIds", new[] { SeededObservationId });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("catalogNumber").GetString().Should().Be("104168");
    }

    [Fact]
    public async Task GetCatalogNumberByObservationIds_WithEmptyList_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Lookup/CatalogNumbers/ByObservationIds", Array.Empty<int>());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
