using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Artskart3.Api.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Artskart3.Api.Filters;

public class SlowQueryLoggingFilter : IAsyncActionFilter
{
    private static readonly JsonSerializerOptions RequestBodyJson = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(5);

    private const string QueryDoneKey = "SlowQueryLoggingFilter.QueryDone";

    /// <summary>
    /// For handlinger som strømmer svaret selv: tiden måles hit, ikke til klienten har lest alt.
    /// </summary>
    public static void MarkQueryDone(HttpContext httpContext) =>
        httpContext.Items[QueryDoneKey] = Stopwatch.GetTimestamp();

    private readonly ILogger<SlowQueryLoggingFilter> _logger;
    private readonly IOptions<SlowQueryLoggingOptions> _options;
    private readonly IServiceScopeFactory _scopeFactory;

    public SlowQueryLoggingFilter(
        ILogger<SlowQueryLoggingFilter> logger,
        IOptions<SlowQueryLoggingOptions> options,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _options = options;
        _scopeFactory = scopeFactory;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var options = _options.Value;

        if (!options.Enabled)
        {
            await next();
            return;
        }

        var start = Stopwatch.GetTimestamp();
        await next();
        var end = context.HttpContext.Items.TryGetValue(QueryDoneKey, out var queryDone) && queryDone is long queryDoneAt
            ? queryDoneAt
            : Stopwatch.GetTimestamp();

        var elapsedMs = (long)Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;

        if (elapsedMs >= options.ThresholdMs)
        {
            var endpoint = $"{context.Controller.GetType().Name.Replace("Controller", "")}/{context.ActionDescriptor.RouteValues["action"]}";
            var requestPath = context.HttpContext.Request.Path + context.HttpContext.Request.QueryString;
            var cancelled = context.HttpContext.RequestAborted.IsCancellationRequested;

            string? requestBody = null;
            if (context.ActionArguments.Count > 0)
            {
                var serializableArgs = context.ActionArguments
                    .Where(kvp => kvp.Value is not CancellationToken)
                    .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                try
                {
                    requestBody = JsonSerializer.Serialize(serializableArgs, RequestBodyJson);
                }
                catch
                {
                    requestBody = JsonSerializer.Serialize(
                        serializableArgs.ToDictionary(kvp => kvp.Key, kvp => kvp.Value?.GetType().Name ?? "null"));
                }
            }

            var logEntry = new SlowQueryLog
            {
                Endpoint = endpoint,
                QueryTimeMs = elapsedMs,
                ThresholdMs = options.ThresholdMs,
                RequestPath = requestPath,
                RequestBody = requestBody?.Length > 4000 ? requestBody[..4000] : requestBody,
                FilterTypes = FilterTypesOf(context),
                Cancelled = cancelled,
                OccurredAt = DateTime.UtcNow
            };

            // Bruker egen scope for å unngå å dele DbContext med request-ens repositories.
            // Dette sikrer at SaveChangesAsync kun persisterer logg-raden, ikke eventuelle
            // trackede entiteter fra action-pipelinen.
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
                dbContext.SlowQueryLogs.Add(logEntry);
                // Ikke RequestAborted, så også avbrutte kall lagres. Kallet holder søkeplassen til lagringen er ferdig.
                using var saveTimeout = new CancellationTokenSource(SaveTimeout);
                await dbContext.SaveChangesAsync(saveTimeout.Token);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist slow query log for endpoint {Endpoint}", endpoint);
            }

            _logger.LogWarning(
                "Slow query detected: {Endpoint} took {ElapsedMs}ms (threshold: {ThresholdMs}ms, cancelled: {Cancelled})",
                endpoint, elapsedMs, options.ThresholdMs, cancelled);
        }
    }

    /// <summary>Null for handlinger uten filter. Et filter som mangler i kallet, gir <see cref="ObservationFilterTypes.None"/>.</summary>
    private static string? FilterTypesOf(ActionExecutingContext context)
    {
        if (!context.ActionDescriptor.Parameters.Any(parameter => TakesFilter(parameter.ParameterType)))
            return null;

        var filter = context.ActionArguments.Values
            .Select(argument => argument switch
            {
                IObservationFilter observationFilter => observationFilter,
                ObservationSummaryRequestDto request => request.Filter,
                ObservationSummaryPageRequestDto request => request.Filter,
                _ => null,
            })
            .FirstOrDefault(observationFilter => observationFilter != null);

        return ObservationFilterTypes.Of(filter);
    }

    private static bool TakesFilter(Type parameterType) =>
        typeof(IObservationFilter).IsAssignableFrom(parameterType)
        || parameterType == typeof(ObservationSummaryRequestDto)
        || parameterType == typeof(ObservationSummaryPageRequestDto);
}
