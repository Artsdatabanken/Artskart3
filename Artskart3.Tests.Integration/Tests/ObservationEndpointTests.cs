using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ObservationIndexEntityType = Artskart3.Core.Domain.Enums.ObservationIndexEntityType;
using ObservationSortColumn = Artskart3.Core.Domain.Enums.ObservationSortColumn;
using RegistrationStatus = Artskart3.Core.Domain.Enums.RegistrationStatus;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class ObservationEndpointTests : IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public ObservationEndpointTests(DatabaseFixture db)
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
    // POST /api/Search/ObservationImages
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationImages_WithoutPagination_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/ObservationImages", new ObservationSearchFilterDto());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetObservationImages_ReturnsViewableImagesOfFilteredObservationsNewestFirst()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observations = await context.Observations.Where(o => !o.IsDeleted).OrderBy(o => o.Id).Take(3).ToListAsync();
        var imageType = new MediaFileType { Id = 987660, MediaTypeName = "Image", MimeType = "image/jpeg" };
        var documentType = new MediaFileType { Id = 987661, MediaTypeName = "Document", MimeType = "application/pdf" };
        MediaFile Media(Observation observation, MediaFileType type, bool deleted = false) => new()
        {
            ObservationId = observation.Id, Origin = $"https://example.org/{observation.Id}.jpg",
            MediaFileType = type, Downloaded = false, IsDeleted = deleted, RightsHolder = "Photographer",
        };
        var viewable = new[] { Media(observations[0], imageType), Media(observations[0], imageType), Media(observations[1], imageType) };
        var hidden = new[] { Media(observations[1], imageType, deleted: true), Media(observations[1], documentType), Media(observations[2], imageType) };
        context.MediaFiles.AddRange(viewable.Concat(hidden));
        var hadMediaFiles = observations.ToDictionary(o => o.Id, o => o.HasMediaFiles);
        observations.ForEach(o => o.HasMediaFiles = true);
        await context.SaveChangesAsync();
        try
        {
            var filter = new ObservationSearchFilterDto
            {
                ObservationIds = [observations[0].Id, observations[1].Id], PageNumber = 1, ResultsPerPage = 2,
            };
            var firstPage = await PostObservationImagesAsync(filter);
            filter.PageNumber = 2;
            var secondPage = await PostObservationImagesAsync(filter);

            var expectedOrder = observations.Take(2)
                .OrderByDescending(o => o.DateTimeCollected).ThenByDescending(o => o.Id)
                .SelectMany(o => viewable.Where(m => m.ObservationId == o.Id).OrderBy(m => m.Id))
                .Select(m => m.Id);
            firstPage.Items!.Concat(secondPage.Items!).Select(i => i.Image.Id).Should().Equal(expectedOrder);
            firstPage.LookaheadCount.Should().Be(1);
            firstPage.HasMorePages.Should().BeFalse();
            firstPage.Items!.Should().OnlyContain(i => i.Image.RightsHolder == "Photographer" && !i.Image.HasStoredImage);
            var first = observations.Single(o => o.Id == firstPage.Items!.First().ObservationId);
            firstPage.Items!.First().CoordinatePrecision.Should().Be(first.CoordinatePrecisionInMeters);
            var point = new ObservationPointDto(first.Latitude, first.Longitude, first.East, first.North);
            firstPage.Items!.First().Point.Should().Be(ObservationPointValidator.IsUsable(point) ? point : null);
            var author = await context.Set<Taxon>().Where(t => t.Id == first.TaxonId).Select(t => t.ValidScientificNameAuthorship).SingleAsync();
            firstPage.Items!.First().Author.Should().Be(author);
        }
        finally
        {
            context.MediaFiles.RemoveRange(viewable.Concat(hidden));
            context.Set<MediaFileType>().RemoveRange(imageType, documentType);
            observations.ForEach(o => o.HasMediaFiles = hadMediaFiles[o.Id]);
            await context.SaveChangesAsync();
        }
    }

    private async Task<PagedObservationImageResponseDto> PostObservationImagesAsync(ObservationSearchFilterDto filter)
    {
        var response = await _client.PostAsJsonAsync("/api/Search/ObservationImages", filter);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PagedObservationImageResponseDto>())!;
    }

    // -----------------------------------------------------------------------
    // POST /api/Search/Observation
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservations_WithEmptyFilter_Returns200WithJsonArray()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/Observation", new ObservationSearchFilterDto());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetObservations_WithPageNumberZero_Returns400()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 0, ResultsPerPage = 10 };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetObservations_WithResultsPerPageTooHigh_Returns400()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 99999 };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetObservations_WithResultsPerPageZero_Returns400()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 0 };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetObservations_WithValidPagination_Returns200WithPagedStructure()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.TryGetProperty("pageNumber", out var pageNumber).Should().BeTrue();
        pageNumber.GetInt32().Should().Be(1);
        doc.RootElement.TryGetProperty("resultsPerPage", out var resultsPerPage).Should().BeTrue();
        resultsPerPage.GetInt32().Should().Be(10);
    }

    [Fact]
    public async Task GetObservations_WithSort_ReturnsThePagesInThatOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var ids = await context.Observations.Where(o => !o.IsDeleted && !o.HiddenByAnnotation && o.CoordinatePrecisionInMeters != null)
            .OrderBy(o => o.Id).Select(o => o.Id).Take(5).ToArrayAsync();
        var filter = new ObservationListRequestDto
        {
            ObservationIds = ids, PageNumber = 1, ResultsPerPage = 3,
            Sort = new ObservationSortDto { Column = ObservationSortColumn.CoordinatePrecision, Descending = true },
        };

        var first = await PostObservationsAsync(filter);
        filter.PageNumber = 2;
        var second = await PostObservationsAsync(filter);

        first.LookaheadCount.Should().Be(1);
        first.SortLimitExceeded.Should().BeFalse();
        var observations = first.Items!.Concat(second.Items!).ToList();
        observations.Select(o => o.Id).Should().BeEquivalentTo(ids);
        observations.Select(o => o.CoordinatePrecisionInMeters).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task GetObservations_WithUnknownSortColumn_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/Observation",
            new { pageNumber = 1, resultsPerPage = 10, sort = new { column = "Unknown" } });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<PagedObservationResponseDto> PostObservationsAsync(ObservationListRequestDto filter)
    {
        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PagedObservationResponseDto>())!;
    }

    [Fact]
    public async Task GetObservations_ReturnsDatasetDetailsCountyAndLookupIds()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.Where(o => !o.IsDeleted).OrderBy(o => o.Id).FirstAsync();
        (await context.ObservationDetails.AnyAsync(d => d.Id == observation.Id)).Should().BeFalse();
        const int organizationTypeId = 9548;
        var addedType = !await context.OrganizationTypes.AnyAsync(t => t.Id == organizationTypeId);
        if (addedType)
        {
            context.OrganizationTypes.Add(new OrganizationType { Id = organizationTypeId, Name = "Test", Description = "Test" });
        }
        var dataset = new Organization
        {
            Name = "so2-test hos Testforening", Code = "so2-test", OrganizationTypeId = organizationTypeId,
            DateCreated = DateTime.UtcNow, DateModified = DateTime.UtcNow,
        };
        context.Organizations.Add(dataset);
        await context.SaveChangesAsync();
        var detail = new ObservationDetail
        {
            Id = observation.Id, Collector = "Ola Nordmann|Kari Nordmann", IndividualCount = "3", AssociatedReferences = "",
        };
        var county = new ObservationEntityIndex
        {
            ObservationId = observation.Id, EntityTypeId = (int)ObservationIndexEntityType.County, EntityId = 42,
            TaxonGroupId = observation.TaxonGroupId, BasisOfRecordId = observation.BasisOfRecordId,
        };
        var (datasetOrgId, behaviorId, registrationStatusId) = (observation.DatasetOrgId, observation.BehaviorId, observation.RegistrationStatusId);
        try
        {
            context.ObservationDetails.Add(detail);
            context.Set<ObservationEntityIndex>().Add(county);
            observation.DatasetOrgId = dataset.Id;
            observation.BehaviorId = 3;
            observation.RegistrationStatusId = (byte)RegistrationStatus.NotRecovered;
            await context.SaveChangesAsync();
            var filter = new ObservationSearchFilterDto { ObservationIds = [observation.Id], PageNumber = 1, ResultsPerPage = 10 };

            var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var item = (await response.Content.ReadFromJsonAsync<PagedObservationResponseDto>())!.Items.Should().ContainSingle().Subject;
            item.Dataset.Should().Be("so2-test hos Testforening");
            item.CountyId.Should().Be("42");
            item.BasisOfRecordId.Should().Be(observation.BasisOfRecordId);
            item.BehaviorId.Should().Be(3);
            item.RegistrationStatusId.Should().Be((int)RegistrationStatus.NotRecovered);
            item.IndividualCount.Should().Be("3");
            item.Collector.Should().Be("Ola Nordmann|Kari Nordmann");
        }
        finally
        {
            context.ObservationDetails.Remove(detail);
            context.Set<ObservationEntityIndex>().Remove(county);
            observation.DatasetOrgId = datasetOrgId;
            observation.BehaviorId = behaviorId;
            observation.RegistrationStatusId = registrationStatusId;
            await context.SaveChangesAsync();
            context.Organizations.Remove(dataset);
            if (addedType)
            {
                context.OrganizationTypes.Remove(await context.OrganizationTypes.SingleAsync(t => t.Id == organizationTypeId));
            }
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetObservations_WithRestrictedAreaFilter_Returns200WithJsonArray()
    {
        var filter = new ObservationSearchFilterDto { RestrictedAreaIds = ["1"] };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task GetObservations_WithOceanAreaFilter_Returns200WithJsonArray()
    {
        var filter = new ObservationSearchFilterDto { OceanAreaIds = ["1"] };

        var response = await _client.PostAsJsonAsync("/api/Search/Observation", filter);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
    }

    // -----------------------------------------------------------------------
    // POST /api/Search/ObservationSummary
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationSummary_WithValidIds_ReturnsCountsAndAreaNames()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/ObservationSummary",
            new ObservationSummaryRequestDto { LocationIds = [953202] });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rows = (await response.Content.ReadFromJsonAsync<List<ObservationSummaryRowDto>>())!;
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var expected = await context.Observations.Where(o => o.LocationId == 953202)
            .GroupBy(o => new { o.TaxonId, o.TaxonGroupId, o.CategoryId, o.RegistrationStatusId })
            .Select(g => new
            {
                g.Key.TaxonId,
                g.Key.TaxonGroupId,
                g.Key.CategoryId,
                RegistrationStatusId = (int)g.Key.RegistrationStatusId,
                Count = g.Count(),
            })
            .ToListAsync();
        expected.Should().NotBeEmpty();
        rows.Select(r => new { r.TaxonId, r.TaxonGroupId, r.CategoryId, r.RegistrationStatusId, r.Count }).Should().BeEquivalentTo(expected);
        rows.Should().AllSatisfy(r =>
        {
            r.MunicipalityName.Should().Be("Skien");
            r.CountyName.Should().Be("Telemark");
        });
    }

    [Fact]
    public async Task GetObservationSummary_WithTooManyLocationIds_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Search/ObservationSummary", new ObservationSummaryRequestDto
        {
            LocationIds = Enumerable.Range(1, SearchConstants.MaxLocationIdsObservationSummary + 1),
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -----------------------------------------------------------------------
    // POST /api/Search/ObservationSummary/Observations
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationSummaryPage_WithValidRequest_ReturnsObservationsNewestFirst()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var first = await context.Observations.Where(o => o.LocationId == 953202).OrderBy(o => o.Id)
            .Select(o => new { o.TaxonId, o.RegistrationStatusId }).FirstAsync();
        var expected = await context.Observations
            .Where(o => o.LocationId == 953202 && o.TaxonId == first.TaxonId && o.RegistrationStatusId == first.RegistrationStatusId)
            .OrderByDescending(o => o.DateTimeCollected).ThenByDescending(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync();

        var response = await _client.PostAsJsonAsync("/api/Search/ObservationSummary/Observations", new ObservationSummaryPageRequestDto
        {
            LocationIds = [953202],
            TaxonId = first.TaxonId,
            RegistrationStatusId = first.RegistrationStatusId,
            Take = 25,
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<List<ObservationSummaryItemDto>>())!;
        page.Select(o => o.Id).Should().Equal(expected.Take(25));
    }

    [Theory]
    [InlineData(0, 0, 25)]
    [InlineData(4, 0, 25)]
    [InlineData(1, -1, 25)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 0, SearchConstants.MaxObservationSummaryPageSize + 1)]
    public async Task GetObservationSummaryPage_WithInvalidRequest_Returns400(int registrationStatusId, int skip, int take)
    {
        var response = await _client.PostAsJsonAsync("/api/Search/ObservationSummary/Observations", new ObservationSummaryPageRequestDto
        {
            LocationIds = [953202],
            TaxonId = 1,
            RegistrationStatusId = registrationStatusId,
            Skip = skip,
            Take = take,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
