using System.Reflection;
using Artskart3.Api.Configuration;
using Artskart3.Api.Controllers;
using Artskart3.Api.Filters;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Unit;

public class SlowQueryLoggingFilterTests
{
    private readonly ServiceProvider _services;
    private readonly SlowQueryLoggingFilter _sut;

    public SlowQueryLoggingFilterTests()
    {
        var databaseName = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<ArtskartDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .BuildServiceProvider();
        _sut = new SlowQueryLoggingFilter(
            NullLogger<SlowQueryLoggingFilter>.Instance,
            Options.Create(new SlowQueryLoggingOptions { ThresholdMs = 0 }),
            _services.GetRequiredService<IServiceScopeFactory>());
    }

    [Fact]
    public async Task SlowRequest_WithFilter_StoresTheFilterTypesAndABodyWithoutNulls()
    {
        var filter = new ObservationSearchFilterDto { TaxonIds = [31133] };

        await RunAsync(new Dictionary<string, object?> { ["filter"] = filter }, typeof(ObservationSearchFilterDto));

        var log = await SingleLogAsync();
        log.FilterTypes.Should().Be("taxon");
        log.Cancelled.Should().BeFalse();
        log.RequestBody.Should().Contain("\"TaxonIds\":[31133]").And.NotContain("null");
    }

    [Fact]
    public async Task SlowRequest_WithoutTheOptionalFilter_StoresNone()
    {
        await RunAsync(new Dictionary<string, object?>(), typeof(LocationSearchFilterDto), typeof(CancellationToken));

        (await SingleLogAsync()).FilterTypes.Should().Be(ObservationFilterTypes.None);
    }

    [Fact]
    public async Task SlowRequest_ForTheObservationSummary_UsesTheFilterInTheRequest()
    {
        var request = new ObservationSummaryRequestDto { LocationIds = [1], Filter = new ObservationSearchFilterDto { CountyIds = ["50"] } };

        await RunAsync(new Dictionary<string, object?> { ["request"] = request }, typeof(ObservationSummaryRequestDto));

        (await SingleLogAsync()).FilterTypes.Should().Be("county");
    }

    [Fact]
    public async Task SlowRequest_ForAnObservationSummaryPage_UsesTheFilterInTheRequest()
    {
        var request = new ObservationSummaryPageRequestDto { LocationIds = [1], Filter = new ObservationSearchFilterDto { CountyIds = ["50"] } };

        await RunAsync(new Dictionary<string, object?> { ["request"] = request }, typeof(ObservationSummaryPageRequestDto));

        (await SingleLogAsync()).FilterTypes.Should().Be("county");
    }

    [Fact]
    public async Task SlowRequest_ForAnActionWithoutFilter_StoresNoFilterTypes()
    {
        await RunAsync(new Dictionary<string, object?> { ["name"] = "parus" }, typeof(string));

        (await SingleLogAsync()).FilterTypes.Should().BeNull();
    }

    [Fact]
    public async Task SlowRequest_ThatTheClientCancelled_IsStoredAsCancelled()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();

        await RunAsync(new Dictionary<string, object?>(), [typeof(LocationSearchFilterDto)], aborted.Token);

        (await SingleLogAsync()).Cancelled.Should().BeTrue();
    }

    /// <summary>
    /// Artssøket venter på NorTaxa og hører ikke hjemme her, men et nytt søk med filter gjør det.
    /// </summary>
    [Fact]
    public void SearchController_LogsSlowRequestsForExactlyTheActionsThatTakeAFilter()
    {
        var onController = typeof(SearchController).GetCustomAttributes<ServiceFilterAttribute>()
            .Any(attribute => attribute.ServiceType == typeof(SlowQueryLoggingFilter));

        var mismatches = typeof(SearchController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
            .Select(method => new
            {
                method.Name,
                TakesFilter = method.GetParameters().Any(parameter =>
                    typeof(IObservationFilter).IsAssignableFrom(parameter.ParameterType) ||
                    parameter.ParameterType == typeof(ObservationSummaryRequestDto) ||
                    parameter.ParameterType == typeof(ObservationSummaryPageRequestDto)),
                Logged = onController || method.GetCustomAttributes<ServiceFilterAttribute>()
                    .Any(attribute => attribute.ServiceType == typeof(SlowQueryLoggingFilter)),
            })
            .Where(action => action.TakesFilter != action.Logged)
            .Select(action => action.Name);

        mismatches.Should().BeEmpty();
    }

    [Fact]
    public async Task SlowRequest_ThatStreamsItsResponse_IsTimedUntilTheQueryIsDone()
    {
        await RunAsync(new Dictionary<string, object?>(), [typeof(LocationSearchFilterDto)], CancellationToken.None,
            async httpContext =>
            {
                SlowQueryLoggingFilter.MarkQueryDone(httpContext);
                await Task.Delay(300);
            });

        (await SingleLogAsync()).QueryTimeMs.Should().BeLessThan(300);
    }

    private Task RunAsync(Dictionary<string, object?> arguments, params Type[] parameterTypes) =>
        RunAsync(arguments, parameterTypes, CancellationToken.None);

    private async Task RunAsync(Dictionary<string, object?> arguments, Type[] parameterTypes, CancellationToken requestAborted,
        Func<HttpContext, Task>? actionBody = null)
    {
        var httpContext = new DefaultHttpContext { RequestAborted = requestAborted };
        httpContext.Request.Path = "/api/Test/Search";
        var action = new ControllerActionDescriptor
        {
            RouteValues = new Dictionary<string, string?> { ["action"] = "Search" },
            Parameters = parameterTypes
                .Select((type, index) => new ParameterDescriptor { Name = $"p{index}", ParameterType = type })
                .ToList(),
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), action);
        var controller = new TestController();
        var context = new ActionExecutingContext(actionContext, new List<IFilterMetadata>(), arguments, controller);

        await _sut.OnActionExecutionAsync(context, async () =>
        {
            if (actionBody != null) await actionBody(httpContext);
            return new ActionExecutedContext(actionContext, new List<IFilterMetadata>(), controller);
        });
    }

    private async Task<SlowQueryLog> SingleLogAsync()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ArtskartDbContext>().SlowQueryLogs.SingleAsync();
    }

    private sealed class TestController : ControllerBase;
}
