using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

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

        // SqlClient kaster ikke alltid OperationCanceledException når et søk avbrytes,
        // så det er forespørselens token som avgjør, ikke unntakstypen.
        if (context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug(context.Exception, "Request aborted by the client at {Endpoint}", endpoint);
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
}
