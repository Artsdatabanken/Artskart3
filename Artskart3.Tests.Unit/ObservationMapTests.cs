using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Services;
using FluentAssertions;
using Microsoft.AspNetCore.WebUtilities;
using Moq;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace Artskart3.Tests.Unit;

public class ObservationMapTests
{
    private static readonly ObservationPointDto Point = new(60, 10, 200000, 6500000);
    private const int Center = ObservationMapService.LocalSize / 2;

    [Fact]
    public void LocalLayout_Shows5KmAroundThePoint()
    {
        var layout = ObservationMapService.GetLocalLayout(Subject(Point));
        layout.Extent.Should().Equal(197500, 6497500, 202500, 6502500);
        layout.ShowShape.Should().BeFalse();
        layout.RingRadius.Should().Be(0);
    }

    [Theory]
    [InlineData(500, 2500, 80)]
    [InlineData(2000, 2500, 320)]
    [InlineData(15000, 18000, 333.333)]
    [InlineData(50, 2500, 0)]
    [InlineData(220000, 250000, 352)]
    [InlineData(300000, 250000, 480)]
    public void LocalLayout_FitsPrecisionRingLargerThanTheMarker(int precision, double halfSize, float radius)
    {
        var layout = ObservationMapService.GetLocalLayout(Subject(Point, precision));
        layout.Extent.Should().Equal(Point.East - halfSize, Point.North - halfSize, Point.East + halfSize, Point.North + halfSize);
        layout.ShowShape.Should().BeFalse();
        layout.RingRadius.Should().BeApproximately(radius, 0.001f);
    }

    [Fact]
    public void LocalLayout_CentresOnShapeAndDropsRing()
    {
        var layout = ObservationMapService.GetLocalLayout(Subject(Point, 5000, Square(230000, 6520000, 15000)));
        layout.Extent.Should().Equal(212000, 6502000, 248000, 6538000);
        layout.ShowShape.Should().BeTrue();
        layout.RingRadius.Should().Be(0);
    }

    [Fact]
    public void LocalLayout_ShowsShapeSmallerThanTheMarkerAsThePoint()
    {
        var layout = ObservationMapService.GetLocalLayout(Subject(Point, 5000, Square(200050, 6500050, 50)));
        layout.Extent.Should().Equal(197500, 6497500, 202500, 6502500);
        layout.ShowShape.Should().BeFalse();
        layout.RingRadius.Should().Be(0);
    }

    [Fact]
    public void OverviewExtent_PreservesAspectRatioAndIncludesOutlyingPoint()
    {
        var point = new ObservationPointDto(71, -8, -800000, 7900000);
        var overview = ObservationMapService.GetOverviewExtent(point);
        ((overview[2] - overview[0]) / (overview[3] - overview[1])).Should().BeApproximately(0.625, 0.00001);
        point.East.Should().BeInRange((int)overview[0], (int)overview[2]);
        point.North.Should().BeInRange((int)overview[1], (int)overview[3]);
    }

    [Fact]
    public void Fingerprint_ChangesWithEverythingTheLocalMapIsDrawnFrom()
    {
        using var service = CreateService(new WmsHandler());
        var prints = new[]
        {
            Subject(Point), Subject(Point with { East = 200001 }), Subject(Point, 2000),
            Subject(Point, shape: Square(200000, 6500000, 3000)), Subject(Point, shape: Square(200000, 6500000, 3000), maskingSquare: true),
            Subject(Point, status: RegistrationStatus.Absent), Subject(Point, status: RegistrationStatus.NotRecovered),
        }.Select(subject => service.Fingerprint(subject, false)).ToList();
        prints.Should().OnlyHaveUniqueItems();
        service.Fingerprint(Subject(Point, 2000), true).Should().Be(service.Fingerprint(Subject(Point), true));
        new[] { RegistrationStatus.Found, RegistrationStatus.Absent, RegistrationStatus.NotRecovered }
            .Select(status => service.Fingerprint(Subject(Point, status: status), true))
            .Should().OnlyHaveUniqueItems("the overview also draws the marker for the status");
    }

    [Theory]
    [InlineData(false, ObservationMapService.LocalSize, ObservationMapService.LocalSize, 2)]
    [InlineData(true, ObservationMapService.OverviewWidth, ObservationMapService.OverviewHeight, 3)]
    public async Task Renderer_ReturnsWebpWithCorrectDimensionsAndCaches(bool overview, int width, int height, int layers)
    {
        using var handler = new WmsHandler();
        using var service = CreateService(handler);
        var image = await service.RenderAsync(Subject(Point), overview, default);
        image.ContentType.Should().Be("image/webp");
        using var bitmap = Decode(image.Bytes);
        bitmap.Width.Should().Be(width);
        bitmap.Height.Should().Be(height);
        if (!overview) ShouldBeNear(bitmap.GetPixel(Center, Center), new SKColor(0, 90, 113));
        handler.Calls.Should().Be(layers);
        (await service.RenderAsync(Subject(Point), overview, default)).Bytes.Should().BeSameAs(image.Bytes);
        handler.Calls.Should().Be(layers);
    }

    [Fact]
    public async Task Renderer_FetchesOverviewBackgroundOnce()
    {
        using var handler = new WmsHandler();
        using var service = CreateService(handler);
        var first = await service.RenderAsync(Subject(Point), true, default);
        var second = await service.RenderAsync(Subject(new ObservationPointDto(63, 10, 260000, 7000000)), true, default);
        second.Bytes.Should().NotEqual(first.Bytes);
        handler.Calls.Should().Be(3);
    }

    [Fact]
    public async Task Renderer_DrawsEdgeOverviewsInParallelWithoutSharingTheirBackground()
    {
        using var handler = new WmsHandler { Release = new TaskCompletionSource() };
        using var service = CreateService(handler);
        // Fire funn, fordi to av dem kan havne på samme stripelås og da tegnes etter hverandre.
        var edgeFinds = new[] { 1_070_000, 1_080_000, 1_090_000, 1_100_000 }
            .Select(east => service.RenderAsync(Subject(new ObservationPointDto(69.7, 30, east, 7_780_000)), true, default))
            .ToList();
        await WaitUntilAsync(() => handler.Calls >= 6);
        handler.Release.SetResult();
        await Task.WhenAll(edgeFinds);

        await service.RenderAsync(Subject(Point), true, default);
        handler.Calls.Should().Be(15, "the default background is fetched on its own");
    }

    [Fact]
    public async Task Renderer_StopsTheOtherLayersWhenOneFails()
    {
        using var handler = new WmsHandler { DelayMilliseconds = 20_000, FailingLayer = "wms.topo" };
        using var service = CreateService(handler);
        var stopwatch = Stopwatch.StartNew();
        await service.Invoking(s => s.RenderAsync(Subject(Point), false, default)).Should().ThrowAsync<HttpRequestException>();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Renderer_DrawsPrecisionRingAroundTheMarker()
    {
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(Point, 500), false, default)).Bytes);
        ShouldBeNear(bitmap.GetPixel(Center, Center), new SKColor(0, 90, 113));
        ShouldBeTinted(bitmap.GetPixel(Center + 50, Center));
        ShouldBeNear(bitmap.GetPixel(Center + 80, Center), new SKColor(0, 90, 113), OutlineTolerance);
        ShouldBeNear(bitmap.GetPixel(Center + 120, Center), SKColors.White);
    }

    [Theory]
    [InlineData(RegistrationStatus.Absent)]
    [InlineData(RegistrationStatus.NotRecovered)]
    public async Task Renderer_DrawsTheMainMapMarkerForFindsThatWereNotFound(RegistrationStatus status)
    {
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(Point, status: status), false, default)).Bytes);
        ShouldBeNear(bitmap.GetPixel(Center, Center - 7), NegativeMarkerFill);
        // Krysset går gjennom diagonalen, streken gjennom midtlinjen.
        var (onGlyph, offGlyph) = status == RegistrationStatus.Absent
            ? (bitmap.GetPixel(Center + 3, Center + 3), bitmap.GetPixel(Center + 3, Center))
            : (bitmap.GetPixel(Center + 3, Center), bitmap.GetPixel(Center + 3, Center + 3));
        ShouldBeGlyph(onGlyph);
        ShouldBeNear(offGlyph, NegativeMarkerFill, OutlineTolerance);
    }

    [Fact]
    public async Task Renderer_DrawsTheNotFoundMarkerInTheOverview()
    {
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(Point, status: RegistrationStatus.NotRecovered), true, default)).Bytes);
        var extent = ObservationMapService.GetOverviewExtent(Point);
        var x = (int)Math.Round((Point.East - extent[0]) / (extent[2] - extent[0]) * ObservationMapService.OverviewWidth);
        var y = (int)Math.Round((extent[3] - Point.North) / (extent[3] - extent[1]) * ObservationMapService.OverviewHeight);
        ShouldBeNear(bitmap.GetPixel(x, y - 7), NegativeMarkerFill);
    }

    [Theory]
    [InlineData(1, "100 m", 100)]
    [InlineData(6.25, "1 km", 160)]
    [InlineData(45, "5 km", 111.111)]
    [InlineData(625, "100 km", 160)]
    public void ScaleLine_PicksTheShortestRoundLengthOfAtLeastTheMinimumWidth(double metersPerPixel, string label, float width)
    {
        var length = ObservationMapControls.MeasureScaleLine(metersPerPixel);
        length.Label.Should().Be(label);
        length.Width.Should().BeApproximately(width, 0.001f);
    }

    [Fact]
    public async Task Renderer_DrawsTheScaleLineInTheCloseUpMapOnly()
    {
        using var service = CreateService(new WmsHandler());
        using var local = Decode((await service.RenderAsync(Subject(Point), false, default)).Bytes);
        using var overview = Decode((await service.RenderAsync(Subject(Point), true, default)).Bytes);
        // Nederste strek i målestokken, og teksten «1 km» midt over den.
        DarkPixels(local, SKRectI.Create(40, 782, 100, 1)).Should().Be(100);
        DarkPixels(local, SKRectI.Create(70, 760, 60, 20)).Should().BeGreaterThan(30, "the label is drawn with the embedded font");
        // Til venstre for funnet (rundt 196, 769) og kildehenvisningen i oversiktskartet.
        DarkPixels(overview, SKRectI.Create(0, 700, 100, 100)).Should().Be(0);
    }

    [Theory]
    [InlineData(60, false, new[] { "Kartverket", "GEBCO" })]
    [InlineData(78, false, new[] { "Kartverket", "GEBCO", "Norsk Polarinstitutt" })]
    [InlineData(60, true, new[] { "Kartverket", "GEBCO", "Norsk Polarinstitutt" })]
    public void Attribution_NamesTheSourcesOfTheLayersDrawn(double latitude, bool overview, string[] credits) =>
        ObservationMapService.GetCredits(Point with { Latitude = latitude }, overview).Should().Equal(credits);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ScaleLine_RejectsResolutionsItCannotMeasure(double metersPerPixel) =>
        FluentActions.Invoking(() => ObservationMapControls.MeasureScaleLine(metersPerPixel)).Should().Throw<ArgumentOutOfRangeException>();

    [Fact]
    public async Task Renderer_DrawsTheOverviewMarkerOverTheAttribution()
    {
        // Et funn i Sverige som havner under kildehenvisningen nederst til høyre.
        var point = new ObservationPointDto(59.3, 18.1, 673615, 6578750);
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(point), true, default)).Bytes);
        var extent = ObservationMapService.GetOverviewExtent(point);
        var x = (int)Math.Round((point.East - extent[0]) / (extent[2] - extent[0]) * ObservationMapService.OverviewWidth);
        var y = (int)Math.Round((extent[3] - point.North) / (extent[3] - extent[1]) * ObservationMapService.OverviewHeight);
        DarkPixels(bitmap, SKRectI.Create(260, 725, 230, 65)).Should().BeGreaterThan(0, "the attribution is drawn around the find");
        ShouldBeNear(bitmap.GetPixel(x, y), new SKColor(0, 90, 113));
    }

    [Fact]
    public void Attribution_WrapsBetweenSourcesWhenALineGetsTooWide()
    {
        ObservationMapControls.WrapAttribution(["Kartverket", "GEBCO"], 320).Should().Equal("© Kartverket, GEBCO");
        ObservationMapControls.WrapAttribution(["Kartverket", "GEBCO", "Norsk Polarinstitutt"], 200)
            .Should().Equal("© Kartverket, GEBCO,", "Norsk Polarinstitutt");
    }

    [Theory]
    [InlineData(false, ObservationMapService.LocalSize)]
    [InlineData(true, ObservationMapService.OverviewWidth)]
    public async Task Renderer_DrawsTheAttributionInTheLowerRightCorner(bool overview, int width)
    {
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(Point), overview, default)).Bytes);
        DarkPixels(bitmap, SKRectI.Create(width - 120, 765, 100, 20)).Should().BeGreaterThan(100, "the attribution ends at the right edge");
    }

    [Fact]
    public async Task Renderer_DrawsShapeInsteadOfTheMarker()
    {
        using var service = CreateService(new WmsHandler());
        using var bitmap = Decode((await service.RenderAsync(Subject(Point, 2000, Square(200000, 6500000, 750)), false, default)).Bytes);
        ShouldBeTinted(bitmap.GetPixel(Center, Center));
        ShouldBeNear(bitmap.GetPixel(Center + 120, Center), new SKColor(0, 90, 113), OutlineTolerance);
        ShouldBeNear(bitmap.GetPixel(Center + 200, Center), SKColors.White);
    }

    [Fact]
    public async Task Renderer_RejectsXmlExceptionEvenWithHttp200AndDoesNotCacheFailure()
    {
        using var handler = new WmsHandler { XmlError = true };
        using var service = CreateService(handler);
        Func<Task> render = () => service.RenderAsync(Subject(Point), false, default);
        await render.Should().ThrowAsync<InvalidDataException>();
        handler.XmlError = false;
        (await service.RenderAsync(Subject(Point), false, default)).Bytes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Renderer_CancelsSupersededWorkWithoutFailingAnotherCaller()
    {
        using var handler = new WmsHandler { DelayMilliseconds = 25 };
        using var service = CreateService(handler);
        using var cancellation = new CancellationTokenSource();
        var first = service.RenderAsync(Subject(Point), false, cancellation.Token);
        var second = service.RenderAsync(Subject(Point), false, default);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        (await second).Bytes.Should().NotBeEmpty();
        handler.Calls.Should().Be(4);
    }

    [Fact]
    public async Task Renderer_RejectsRendersBeyondTheQueueAndServesTheRest()
    {
        using var handler = new WmsHandler { Release = new TaskCompletionSource() };
        using var service = CreateService(handler);
        var renders = Enumerable.Range(0, 64)
            .Select(i => service.RenderAsync(Subject(Point with { East = 200000 + i }), false, default))
            .ToList();
        var firstDone = await Task.WhenAny(renders);
        await firstDone.Invoking(task => task).Should().ThrowAsync<ObservationMapBusyException>();

        handler.Release.SetResult();
        var served = await Task.WhenAll(renders.Select(async render =>
        {
            try
            {
                await render;
                return true;
            }
            catch (ObservationMapBusyException)
            {
                return false;
            }
        }));
        served.Count(ok => ok).Should().Be(20, "four render at once and sixteen wait");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(10);
        condition().Should().BeTrue();
    }

    private static ObservationMapSubject Subject(
        ObservationPointDto point, int? precision = null, Geometry? shape = null, bool maskingSquare = false,
        RegistrationStatus status = RegistrationStatus.Found) =>
        new(point, precision, shape, maskingSquare, status);

    private static Polygon Square(double x, double y, double half) => new GeometryFactory().CreatePolygon(
    [
        new(x - half, y - half), new(x + half, y - half), new(x + half, y + half), new(x - half, y + half), new(x - half, y - half),
    ]);

    private static ObservationMapService CreateService(WmsHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(ObservationMapService.ClientName)).Returns(() => new HttpClient(handler, false));
        return new ObservationMapService(factory.Object);
    }

    private static SKBitmap Decode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        codec.EncodedFormat.Should().Be(SKEncodedImageFormat.Webp);
        return SKBitmap.Decode(codec);
    }

    // WebP er tapsbeheftet og lagrer fargen med halv oppløsning, så tynne linjer avviker mest.
    private const int OutlineTolerance = 40;

    private static readonly SKColor NegativeMarkerFill = new(0xD2, 0xDD, 0xE0);

    // WebP gjør den smale røde streken mørkere, men den er fortsatt tydelig rød.
    private static void ShouldBeGlyph(SKColor actual)
    {
        actual.Green.Should().BeLessThan(100, $"{actual} is the red glyph");
        (actual.Red - actual.Green).Should().BeGreaterThan(80, $"{actual} is the red glyph");
    }

    private static void ShouldBeNear(SKColor actual, SKColor expected, int tolerance = 16)
    {
        Math.Abs(actual.Red - expected.Red).Should().BeLessThan(tolerance, $"{actual} ≈ {expected}");
        Math.Abs(actual.Green - expected.Green).Should().BeLessThan(tolerance, $"{actual} ≈ {expected}");
        Math.Abs(actual.Blue - expected.Blue).Should().BeLessThan(tolerance, $"{actual} ≈ {expected}");
    }

    private static int DarkPixels(SKBitmap bitmap, SKRectI area)
    {
        var count = 0;
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
                if (bitmap.GetPixel(x, y).Green < 128) count++;
        return count;
    }

    private static void ShouldBeTinted(SKColor actual) =>
        actual.Red.Should().BeInRange((byte)200, (byte)235, $"{actual} is the translucent area fill over white");

    private sealed class WmsHandler : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;
        public bool XmlError { get; set; }
        public int DelayMilliseconds { get; set; }
        public TaskCompletionSource? Release { get; init; }
        public string? FailingLayer { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            if (FailingLayer is not null && request.RequestUri!.AbsolutePath.Contains(FailingLayer))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            await Task.Delay(DelayMilliseconds, cancellationToken);
            if (Release is not null) await Release.Task.WaitAsync(cancellationToken);
            if (XmlError)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<ServiceException/>") };
            var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
            query["SRS"].ToString().Should().Be("EPSG:25833");
            using var surface = SKSurface.Create(new SKImageInfo(int.Parse(query["WIDTH"].ToString()), int.Parse(query["HEIGHT"].ToString())));
            surface.Canvas.Clear(SKColors.Transparent);
            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png.ToArray()) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return response;
        }
    }
}
