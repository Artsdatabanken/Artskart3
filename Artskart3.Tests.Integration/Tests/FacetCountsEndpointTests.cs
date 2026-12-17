using System.Net;
using System.Net.Http.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Area = Artskart3.Core.Domain.Entities.Area;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Fasett-tallene gjennom hele API-et, med den ekte parallelle kjøringen. Tre funn i samme
/// kommune: ett synlig med bilde på lokasjon 1, ett synlig på lokasjon 2 og ett skjult på
/// lokasjon 1.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class FacetCountsEndpointTests : IAsyncLifetime
{
    private const string Wkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))";
    private const string TooLargeWkt = "POLYGON ((0 0, 1000 0, 1000 1000, 0 0))";
    private const string AreaFid = "963010";
    private const int AreaEntityId = 963010;
    private const int TaxonGroupId = 963100;
    private const string HistoricalAreaFid = "963200";
    private const string LocationTwoLookupId = "fasett-endepunkt-lokasjon-to";
    private const int LocationOne = 963301;

    private int _locationTwo;
    private int _historicalAreaId;

    private readonly CustomWebApplicationFactory _baseFactory;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public FacetCountsEndpointTests(DatabaseFixture db)
    {
        _baseFactory = new CustomWebApplicationFactory(db.ConnectionString, useTestAuthentication: true);
        _factory = _baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ICustomAreaService>(
                new StubCustomAreaService(new() { [Wkt] = [LocationOne], [TooLargeWkt] = null }))));
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-CSRF", "1");
    }

    public async Task InitializeAsync()
    {
        await RemoveTestDataAsync();

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        context.Set<Area>().Add(new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = AreaFid,
            Name = "Fasett endepunkt kommune",
            AreaTypeId = (int)ObservationIndexEntityType.Municipality,
            ZoomLevel = 2,
            ParentFid = "96",
            SyncDateTime = DateTime.UtcNow,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
        });
        // LocationAreas krever en ekte lokasjon, det gjør ikke indeksradene.
        var locationTwo = new Location
        {
            LookupId = LocationTwoLookupId,
            East = 300_000,
            North = 6_600_000,
            TimeStamp = DateTime.UtcNow,
            NodeId = 1,
        };
        context.Set<Location>().Add(locationTwo);
        await context.SaveChangesAsync();
        _locationTwo = locationTwo.Id;

        context.Set<ObservationEntityIndex>().AddRange(
            Row(963401, LocationOne, hasImage: true),
            Row(963402, _locationTwo),
            Row(963403, LocationOne, hidden: true));
        await context.SaveChangesAsync();
        _historicalAreaId = await HistoricalAreaSeed.AddAsync(context, HistoricalAreaFid, _locationTwo);
    }

    public async Task DisposeAsync()
    {
        await RemoveTestDataAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
        await _baseFactory.DisposeAsync();
    }

    /// <summary>
    /// Områdetallet følger polygonet, men ikke det historiske området, som er et områdevalg.
    /// </summary>
    [Theory]
    [InlineData("none", 2, 2, 1, 1)]
    [InlineData("customArea", 1, 1, 1, 0)]
    [InlineData("historicalArea", 1, 2, 0, 1)]
    [InlineData("hiddenOnly", 1, 1, 0, 1)]
    [InlineData("hiddenIncluded", 3, 3, 1, 2)]
    public async Task GetFacetCounts_FollowsTheFilter(
        string filterName, int taxonGroupCount, int areaCount, int withImages, int withoutImages)
    {
        // Artsgruppen skiller testens funn fra resten av databasen.
        var filter = new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] };
        switch (filterName)
        {
            case "customArea": filter.CustomAreaWkt = Wkt; break;
            case "historicalArea": filter.HistoricalAreaIds = [_historicalAreaId]; break;
            case "hiddenOnly": filter.HiddenObservations = HiddenObservationFilter.Only; break;
            case "hiddenIncluded": filter.HiddenObservations = HiddenObservationFilter.Include; break;
        }

        // Flere grupper, så tellingene kjører samtidig.
        var response = await _client.PostAsJsonAsync(
            "/api/Search/FacetCounts?dimensions=taxonGroup,category,basisOfRecord,registrationStatus"
            + "&boolFilters=withImages&includeAreas=true", filter);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<FacetCountsResponseDto>())!;

        result.Dimensions.Select(d => d.Key).Should().Equal("taxonGroup", "category", "basisOfRecord", "registrationStatus");
        result.Dimensions[0].Buckets.Should().ContainSingle(b => b.Id == TaxonGroupId).Which.Count.Should().Be(taxonGroupCount);
        result.Areas.Should().ContainSingle(a => a.Fid == AreaFid).Which.Count.Should().Be(areaCount);
        var images = result.BoolFilters.Should().ContainSingle().Subject;
        images.WhenTrue.Should().Be(withImages);
        images.WhenFalse.Should().Be(withoutImages);
    }

    [Theory]
    [InlineData("none", 2)]
    [InlineData("customArea", 1)]
    [InlineData("historicalArea", 1)]
    [InlineData("hiddenOnly", 1)]
    [InlineData("hiddenIncluded", 3)]
    [InlineData("withImages", 1)]
    public async Task GetFacetCounts_WithOnlyTheTotal_CountsTheWholeFilter(string filterName, int total)
    {
        var filter = new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] };
        switch (filterName)
        {
            case "customArea": filter.CustomAreaWkt = Wkt; break;
            case "historicalArea": filter.HistoricalAreaIds = [_historicalAreaId]; break;
            case "hiddenOnly": filter.HiddenObservations = HiddenObservationFilter.Only; break;
            case "hiddenIncluded": filter.HiddenObservations = HiddenObservationFilter.Include; break;
            case "withImages": filter.WithImages = true; break;
        }

        var response = await _client.PostAsJsonAsync("/api/Search/FacetCounts?includeTotal=true", filter);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<FacetCountsResponseDto>())!;

        result.Total.Should().Be(total);
        result.Dimensions.Should().BeEmpty();
        result.BoolFilters.Should().BeEmpty();
        result.Areas.Should().BeEmpty();
    }

    [Fact]
    public async Task GetFacetCounts_WithTooManyLocationsInTheCustomArea_Returns400()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/Search/FacetCounts?dimensions=taxonGroup", new { customAreaWkt = TooLargeWkt });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetFacetCounts_WithoutAnyGroups_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/FacetCounts", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static ObservationEntityIndex Row(
        int observationId, int locationId, bool hasImage = false, bool hidden = false) => new()
        {
            ObservationId = observationId,
            EntityTypeId = (int)ObservationIndexEntityType.Municipality,
            EntityId = AreaEntityId,
            TaxonGroupId = TaxonGroupId,
            BasisOfRecordId = 963500,
            RegistrationStatusId = 1,
            LocationId = locationId,
            HasMediaFiles = hasImage,
            HiddenByAnnotation = hidden,
        };

    private async Task RemoveTestDataAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        await context.Set<ObservationEntityIndex>().Where(i => i.TaxonGroupId == TaxonGroupId).ExecuteDeleteAsync();
        foreach (var id in await context.Set<Area>().Where(a => a.Fid == HistoricalAreaFid && !a.IsCurrent).Select(a => a.Id).ToListAsync())
            await HistoricalAreaSeed.RemoveAsync(context, id);
        await context.Set<Location>().Where(l => l.LookupId == LocationTwoLookupId).ExecuteDeleteAsync();
        await context.Set<Area>().Where(a => a.Fid == AreaFid).ExecuteDeleteAsync();
    }
}
