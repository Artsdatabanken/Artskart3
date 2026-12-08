using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Services;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.IO;
using SkiaSharp;
using Tag = Artskart3.Core.Domain.Entities.Tag;
using TagEnum = Artskart3.Core.Domain.Enums.Tag;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public sealed class ObservationDetailsEndpointTests(DatabaseFixture db) : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory factory = new(db.ConnectionString, false);
    private HttpClient client = null!;
    public Task InitializeAsync()
    {
        client = factory.CreateClient();
        return Task.CompletedTask;
    }

    private const int ObservationId = 8368071;

    [Fact]
    public async Task Get_ProjectsPublicCoordinatesAndMediaWithoutBinaryPayload()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.SingleAsync(o => o.Id == ObservationId);
        var (media, type) = await AddStoredImageAsync(context);
        var sensitive = new SensitiveObservationDatum
        {
            ObservationId = ObservationId, Latitude = 61.123456, Longitude = 11.123456,
            East = 290000, North = 6900000, Locality = "Private locality",
        };
        context.Set<SensitiveObservationDatum>().Add(sensitive);
        await context.SaveChangesAsync();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/observations/{ObservationId}");
            request.Headers.Add("X-CSRF", "1");
            var response = await client.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var detail = await response.Content.ReadFromJsonAsync<ObservationDetailDto>();
            detail!.Point.Should().Be(new ObservationPointDto(observation.Latitude, observation.Longitude, observation.East, observation.North));
            detail.LocationId.Should().Be(observation.LocationId);
            detail.Images.Should().ContainSingle(m => m.Id == media.Id && m.HasStoredImage);
            var author = await context.Set<Taxon>().Where(t => t.Id == observation.TaxonId).Select(t => t.ValidScientificNameAuthorship).SingleAsync();
            detail.Author.Should().Be(author);
            var json = await response.Content.ReadAsStringAsync();
            json.Should().NotContain("iVBORw").And.NotContain("base64").And.NotContain("sensitive")
                .And.NotContain("Private locality").And.NotContain("61.123456");
        }
        finally
        {
            context.Set<SensitiveObservationDatum>().Remove(sensitive);
            await RemoveStoredImageAsync(context, media, type);
        }
    }

    [Fact]
    public async Task Get_ReturnsFirstWebUrlFromAssociatedReferencesAsOriginalUrl()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var detailRow = new ObservationDetail
        {
            Id = ObservationId,
            AssociatedReferences = "Schartau et al. 1997|https://mobil.artsobservasjoner.no/sighting/5299619|https://www.gbif.org/occurrence/1",
        };
        context.ObservationDetails.Add(detailRow);
        await context.SaveChangesAsync();
        try
        {
            (await GetDetailAsync()).OriginalUrl.Should().Be("https://mobil.artsobservasjoner.no/sighting/5299619");

            detailRow.AssociatedReferences = "#http://www.jbjordal.no/publikasjoner/Rogaland2007.PDF#";
            await context.SaveChangesAsync();
            (await GetDetailAsync()).OriginalUrl.Should().BeNull();
        }
        finally
        {
            context.ObservationDetails.Remove(detailRow);
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Get_ReadsObservationDetailFreeTextAndProtectedAreas()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.Include(o => o.Location!).ThenInclude(l => l.Areas)
            .SingleAsync(o => o.Id == ObservationId);
        var detailRow = new ObservationDetail
        {
            Id = ObservationId,
            AssociatedReferences = "",
            IdentifiedBy = "Leif Galten Validator: Frode Falkenberg",
            IndividualCount = "3",
            Notes = "Omtrent midt på sletta Activity: Display/Song. Validationstatus: Approved Documented",
            Habitat = "Bjørke oreskog Substratbeskrivelse:Bjørkelåg",
            DynamicProperties = """
                {"EventDate":"2010-09-02/2010-09-05","Activity":"Call","habitatRemark":"Bjørke oreskog",
                 "substrateRemark":"Bjørkelåg","OrganismQuantity":"3","OrganismQuantityType":"Plants"}
                """,
        };
        var protectedArea = new Area
        {
            DocumentId = "Areas/test-745", Fid = "Naturbase VV-TEST-745", Name = "Testmarka naturreservat", AreaTypeId = 3,
            ParentFid = "", Bbox = "", IsCurrent = true, SyncDateTime = DateTime.UtcNow, TimeStamp = DateTime.UtcNow,
        };
        context.ObservationDetails.Add(detailRow);
        observation.Location!.Areas.Add(protectedArea);
        await context.SaveChangesAsync();
        var createdSensitiveTag = !await context.Set<Tag>().AnyAsync(t => t.Id == (int)TagEnum.Sensitive);
        try
        {
            (await GetDetailAsync()).Should().BeEquivalentTo(new
            {
                IdentifiedBy = "Leif Galten",
                IdentifiedYear = observation.DatetimeIdentified?.Year,
                IdentificationRemarks = "Validator: Frode Falkenberg",
                CollectedPeriod = new ObservationPeriodDto("2010-09-02", "2010-09-05"),
                Activity = "Call",
                Count = "3",
                CountUnit = "Plants",
                Habitat = "Bjørke oreskog",
                Substrate = "Bjørkelåg",
                Notes = "Omtrent midt på sletta",
                ProtectedAreas = new[] { "Testmarka naturreservat" },
                // Lokaliteten har også de historiske områdene «Vestfold og Telemark» og et eldre «Skien».
                Counties = new[] { "Telemark" },
                Municipalities = new[] { "Skien" },
                observation.OccurrenceId,
            });

            await TagSensitiveAsync(context, createdSensitiveTag);
            var masked = await GetDetailAsync();
            masked.CollectedPeriod.Should().BeNull();
            masked.Habitat.Should().BeNull();
            masked.Substrate.Should().BeNull();
            masked.ProtectedAreas.Should().BeEmpty();
            masked.Notes.Should().Be("Omtrent midt på sletta");
        }
        finally
        {
            observation.Location.Areas.Remove(protectedArea);
            context.Remove(protectedArea);
            context.ObservationDetails.Remove(detailRow);
            await context.SaveChangesAsync();
            await UntagSensitiveAsync(context, createdSensitiveTag);
        }
    }

    private static DbSet<Dictionary<string, object>> ObservationTags(ArtskartDbContext context) =>
        context.Set<Dictionary<string, object>>("ObservationTag");

    private static async Task TagSensitiveAsync(ArtskartDbContext context, bool createTag)
    {
        if (createTag) context.Set<Tag>().Add(new Tag { Id = (int)TagEnum.Sensitive, Name = nameof(TagEnum.Sensitive) });
        ObservationTags(context).Add(new Dictionary<string, object> { ["ObservationId"] = ObservationId, ["TagId"] = (int)TagEnum.Sensitive });
        await context.SaveChangesAsync();
    }

    private static async Task UntagSensitiveAsync(ArtskartDbContext context, bool removeTag)
    {
        ObservationTags(context).RemoveRange(ObservationTags(context)
            .Where(ot => (int)ot["ObservationId"] == ObservationId && (int)ot["TagId"] == (int)TagEnum.Sensitive));
        if (removeTag) context.Set<Tag>().RemoveRange(context.Set<Tag>().Where(t => t.Id == (int)TagEnum.Sensitive));
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task FindByOccurrenceId_MatchesOccurrenceIdOrProxyId()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.SingleAsync(o => o.Id == ObservationId);
        var (originalOccurrenceId, originalProxyId) = (observation.OccurrenceId, observation.ProxyId);
        // Samme form som NINA-data: GUID-en i OccurrenceId, kildekvalifisert verdi i ProxyId.
        observation.OccurrenceId = "0008EF28-TEST-OCCURRENCE-LINK";
        observation.ProxyId = "nina/skandobs/0008ef28-test-occurrence-link";
        await context.SaveChangesAsync();
        try
        {
            // Angular sender skråstrek ukodet i spørrestrengen, eksterne lenker sender %2F. Store og
            // små bokstaver matcher bare gjennom databasens sortering, som InMemory ikke har.
            foreach (var encoded in new[]
                     {
                         observation.OccurrenceId, observation.OccurrenceId.ToLowerInvariant(),
                         observation.ProxyId, Uri.EscapeDataString(observation.ProxyId.ToUpperInvariant()),
                     })
            {
                var found = await GetByOccurrenceIdAsync(encoded);
                found.StatusCode.Should().Be(HttpStatusCode.OK, encoded);
                (await found.Content.ReadFromJsonAsync<int>()).Should().Be(ObservationId);
            }
            (await GetByOccurrenceIdAsync("nina%2Fskandobs%2F0008ef28-test")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await GetByOccurrenceIdAsync("")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            (observation.OccurrenceId, observation.ProxyId) = (originalOccurrenceId, originalProxyId);
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Image_ReturnsStoredBytesWithoutCsrfHeaderAndHidesForeignOrDeletedMedia()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var (media, type) = await AddStoredImageAsync(context);
        try
        {
            var imageResponse = await client.GetAsync($"/api/observations/{ObservationId}/media/{media.Id}/image");
            imageResponse.StatusCode.Should().Be(HttpStatusCode.OK, "public images do not require a CSRF header");
            (await imageResponse.Content.ReadAsByteArrayAsync()).Should().Equal(media.Image);
            (await client.GetAsync($"/api/observations/8373539/media/{media.Id}/image")).StatusCode.Should().Be(HttpStatusCode.NotFound);

            media.IsDeleted = true;
            await context.SaveChangesAsync();
            (await client.GetAsync($"/api/observations/{ObservationId}/media/{media.Id}/image")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await RemoveStoredImageAsync(context, media, type);
        }
    }

    /// <summary>
    /// Annoteringstjenesten byttes ut med en stub. Testen sjekker at oppslaget av egenskapene
    /// (datasett via NodeId, matchet navn, gjeldende fylke) lar seg oversette mot SQL Server.
    /// </summary>
    [Fact]
    public async Task Annotations_SendsObservationPropertiesAndReturnsTheComment()
    {
        var handler = new CapturingHandler("""
            [{ "id": 837, "comment": "Uten dokumentasjon og forkastes.", "authorName": "Reidar Elven",
               "dateCreated": "2024-09-17T17:41:49", "fields": [], "actions": { "acceptChanges": true },
               "observations": [{ "observationProxyId": "x" }] }]
            """);
        await using var stubbed = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient<IObservationAnnotationService, ObservationAnnotationService>()
                .ConfigurePrimaryHttpMessageHandler(() => handler)));
        using var stubbedClient = stubbed.CreateClient();
        stubbedClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.SingleAsync(o => o.Id == ObservationId);
        var scientificName = await context.Set<TaxonName>()
            .Where(n => n.Id == observation.MatchedScientificNameId).Select(n => n.ScientificName).SingleAsync();
        var county = await context.Set<Location>().Where(l => l.Id == observation.LocationId)
            .SelectMany(l => l.Areas).Where(a => !a.IsDeleted && a.IsCurrent && a.AreaTypeId == 2)
            .OrderBy(a => a.Name).Select(a => a.Name).FirstOrDefaultAsync();
        var datasetId = await context.Set<ImportState>().Where(s => s.Id == observation.NodeId)
            .Select(s => (Guid?)s.GbifDataSetId).FirstOrDefaultAsync();

        var response = await stubbedClient.GetAsync($"/api/observations/{ObservationId}/annotations");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var annotations = await response.Content.ReadFromJsonAsync<List<ObservationAnnotationDto>>();
        annotations.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Author = "Reidar Elven", Comment = "Uten dokumentasjon og forkastes.", Changes = Array.Empty<object>(),
        });
        handler.RequestUri!.AbsolutePath.Should().EndWith("/annotationapi/api/public-annotations/forObservation");
        using var body = JsonDocument.Parse(handler.RequestBody!);
        body.RootElement.GetProperty("occurrenceId").GetString().Should().Be(observation.ProxyId ?? "");
        body.RootElement.GetProperty("scientificName").GetString().Should().Be(scientificName);
        body.RootElement.GetProperty("stateProvince").GetString().Should().Be(county ?? "");
        body.RootElement.GetProperty("gbifDataSetId").GetGuid().Should().Be(datasetId ?? Guid.Empty);

        (await stubbedClient.GetAsync("/api/observations/999999999/annotations")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Map_InvalidPresetIsRejectedWithoutCsrfHeader()
    {
        (await client.GetAsync($"/api/observations/{ObservationId}/maps/arbitrary")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/observations/999999999/maps/local")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Map_DrawsTheLocationShapeAndAnswersNotModifiedWithoutFetchingMaps()
    {
        using var wms = new TransparentWmsHandler();
        using var mapFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IObservationMapService>(_ => new ObservationMapService(new StubHttpClientFactory(wms)))));
        using var mapClient = mapFactory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.Include(o => o.Location).SingleAsync(o => o.Id == ObservationId);
        var location = observation.Location!;
        var originalGeometry = location.Geometry;
        var url = $"/api/observations/{ObservationId}/maps/local";

        var first = await mapClient.GetAsync(url);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        first.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        first.Headers.CacheControl!.MaxAge.Should().Be(TimeSpan.FromMinutes(5));
        var etag = first.Headers.ETag!;
        etag.IsWeak.Should().BeTrue();
        wms.Calls.Should().Be(2);

        using (var revalidation = new HttpRequestMessage(HttpMethod.Get, url))
        {
            revalidation.Headers.IfNoneMatch.Add(etag);
            (await mapClient.SendAsync(revalidation)).StatusCode.Should().Be(HttpStatusCode.NotModified);
        }
        wms.Calls.Should().Be(2);

        // En sekskant rundt funnet, så GeometryTypeId-kolonnen sier Polygon og rektangelregelen ikke slår inn.
        var (east, north) = (observation.East, observation.North);
        location.Geometry = new WKTReader().Read(FormattableString.Invariant(
            $"POLYGON (({east - 3000} {north}, {east - 1500} {north - 2600}, {east + 1500} {north - 2600}, {east + 3000} {north}, {east + 1500} {north + 2600}, {east - 1500} {north + 2600}, {east - 3000} {north}))"));
        location.Geometry.SRID = originalGeometry?.SRID ?? 25833;
        await context.SaveChangesAsync();
        try
        {
            using var changed = new HttpRequestMessage(HttpMethod.Get, url);
            changed.Headers.IfNoneMatch.Add(etag);
            var response = await mapClient.SendAsync(changed);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.ETag.Should().NotBe(etag);
            using var bitmap = SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
            bitmap.GetPixel(400, 400).Red.Should().BeInRange((byte)200, (byte)235, "the shape's fill replaces the marker");
        }
        finally
        {
            location.Geometry = originalGeometry;
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Map_DrawsTheNotFoundMarkerFromTheRegistrationStatus()
    {
        using var wms = new TransparentWmsHandler();
        using var mapFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IObservationMapService>(_ => new ObservationMapService(new StubHttpClientFactory(wms)))));
        using var mapClient = mapFactory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var observation = await context.Observations.SingleAsync(o => o.Id == ObservationId);
        var originalStatus = observation.RegistrationStatusId;
        observation.RegistrationStatusId = (byte)RegistrationStatus.NotRecovered;
        await context.SaveChangesAsync();
        try
        {
            var response = await mapClient.GetAsync($"/api/observations/{ObservationId}/maps/overview");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var bitmap = SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
            var extent = ObservationMapService.GetOverviewExtent(new ObservationPointDto(0, 0, observation.East, observation.North));
            var x = (int)Math.Round((observation.East - extent[0]) / (extent[2] - extent[0]) * ObservationMapService.OverviewWidth);
            var y = (int)Math.Round((extent[3] - observation.North) / (extent[3] - extent[1]) * ObservationMapService.OverviewHeight);
            var fill = bitmap.GetPixel(x, y - 7);
            // Den lyse fyllfargen #D2DDE0, verken den blå markøren eller tomt kart.
            new[] { fill.Red - 0xD2, fill.Green - 0xDD, fill.Blue - 0xE0 }.Should()
                .OnlyContain(difference => Math.Abs(difference) < 16, $"{fill} is the light fill of the not found marker");
        }
        finally
        {
            observation.RegistrationStatusId = originalStatus;
            await context.SaveChangesAsync();
        }
    }

    private async Task<ObservationDetailDto> GetDetailAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/observations/{ObservationId}");
        request.Headers.Add("X-CSRF", "1");
        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ObservationDetailDto>())!;
    }

    private async Task<HttpResponseMessage> GetByOccurrenceIdAsync(string encodedOccurrenceId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/observations/by-occurrence-id?occurrenceId={encodedOccurrenceId}");
        request.Headers.Add("X-CSRF", "1");
        return await client.SendAsync(request);
    }

    private static async Task<(MediaFile Media, MediaFileType Type)> AddStoredImageAsync(ArtskartDbContext context)
    {
        var type = new MediaFileType { Id = 987654, MediaTypeName = "Image", MimeType = "image/png" };
        var media = new MediaFile
        {
            ObservationId = ObservationId, Origin = "https://example.org/observation.png", MediaFileType = type,
            Downloaded = false, Image = [137, 80, 78, 71], RightsHolder = "Photographer", License = "CC BY 4.0",
        };
        context.MediaFiles.Add(media);
        await context.SaveChangesAsync();
        return (media, type);
    }

    private static async Task RemoveStoredImageAsync(ArtskartDbContext context, MediaFile media, MediaFileType type)
    {
        context.MediaFiles.Remove(media);
        context.Set<MediaFileType>().Remove(type);
        await context.SaveChangesAsync();
    }

    private sealed class CapturingHandler(string json) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }

    private sealed class TransparentWmsHandler : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
            using var surface = SKSurface.Create(new SKImageInfo(int.Parse(query["WIDTH"].ToString()), int.Parse(query["HEIGHT"].ToString())));
            surface.Canvas.Clear(SKColors.Transparent);
            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png.ToArray()) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(response);
        }
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }
}
