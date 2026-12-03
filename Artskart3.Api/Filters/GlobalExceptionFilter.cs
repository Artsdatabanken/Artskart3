using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;

namespace Artskart3.Api.Filters;

public class GlobalExceptionFilter : IExceptionFilter
{
    private readonly ILogger<GlobalExceptionFilter> _logger;

    public GlobalExceptionFilter(ILogger<GlobalExceptionFilter> logger)
    {
        _logger = logger;
    }

    public void OnException(ExceptionContext context)
    {
        if (context.ExceptionHandled)
            return;

        var endpoint = $"{context.RouteData.Values["controller"]}/{context.RouteData.Values["action"]}";

        // Klienten har gått, så svaret når ingen. En annen feil som skjedde samtidig, logges likevel.
        if (context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            if (IsTheAbort(context.Exception))
                _logger.LogDebug(context.Exception, "Request aborted by the client at {Endpoint}", endpoint);
            else
                _logger.LogWarning(context.Exception, "Error at {Endpoint} after the client aborted the request", endpoint);

            context.Result = new StatusCodeResult(StatusCodes.Status499ClientClosedRequest);
            context.ExceptionHandled = true;
            return;
        }

        switch (context.Exception)
        {
            case ApplicationException ex:
                _logger.LogWarning(ex, "Application error at {Endpoint}", endpoint);
                context.Result = new ObjectResult(new { error = "An error occurred while processing your request. Please try again later." })
                {
                    StatusCode = 500
                };
                break;

            default:
                _logger.LogError(context.Exception, "Unexpected error at {Endpoint}", endpoint);
                context.Result = new ObjectResult(new { error = "An unexpected error occurred while processing your request. Please try again later." })
                {
                    StatusCode = 500
                };
                break;
        }

        context.ExceptionHandled = true;
    }

    // SqlClient melder et avbrutt søk som SqlException med nummer 0, ikke alltid som OperationCanceledException.
    private static bool IsTheAbort(Exception exception) =>
        exception is OperationCanceledException
        || exception is SqlException { Number: 0 } sqlException
            && sqlException.Message.Contains("Operation cancelled by user", StringComparison.Ordinal)
        || exception.InnerException is { } inner && IsTheAbort(inner);
}
