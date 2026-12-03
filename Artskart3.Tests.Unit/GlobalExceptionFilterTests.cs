using Artskart3.Api.Filters;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Moq;

namespace Artskart3.Tests.Unit;

public class GlobalExceptionFilterTests
{
    private readonly Mock<ILogger<GlobalExceptionFilter>> _loggerMock = new();
    private readonly GlobalExceptionFilter _sut;

    public GlobalExceptionFilterTests()
    {
        _sut = new GlobalExceptionFilter(_loggerMock.Object);
    }

    [Fact]
    public void OnException_WhenApplicationException_Returns500()
    {
        var context = CreateExceptionContext(new ApplicationException("Application error"));

        _sut.OnException(context);

        context.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(500);
    }

    [Fact]
    public void OnException_WhenUnexpectedException_Returns500()
    {
        var context = CreateExceptionContext(new InvalidOperationException("Unexpected"));

        _sut.OnException(context);

        context.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(500);
    }

    [Fact]
    public void OnException_SetsExceptionHandledToTrue()
    {
        var context = CreateExceptionContext(new Exception("Test"));

        _sut.OnException(context);

        context.ExceptionHandled.Should().BeTrue();
    }

    [Fact]
    public void OnException_WhenTheClientHasGone_Returns499WithoutLogging()
    {
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var context = CreateExceptionContext(new InvalidOperationException("Operation cancelled by user"));
        context.HttpContext.RequestAborted = aborted.Token;

        _sut.OnException(context);

        context.Result.Should().BeOfType<StatusCodeResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        context.ExceptionHandled.Should().BeTrue();
        _loggerMock.Invocations.Should().BeEmpty();
    }

    [Fact]
    public void OnException_WhenAlreadyHandled_DoesNotSetResult()
    {
        var context = CreateExceptionContext(new Exception("Test"));
        context.ExceptionHandled = true;

        _sut.OnException(context);

        context.Result.Should().BeNull();
    }

    private static ExceptionContext CreateExceptionContext(Exception exception)
    {
        var actionContext = new ActionContext(
            new DefaultHttpContext(),
            new RouteData(new RouteValueDictionary { { "controller", "Test" }, { "action", "Index" } }),
            new ActionDescriptor()
        );
        return new ExceptionContext(actionContext, new List<IFilterMetadata>())
        {
            Exception = exception
        };
    }
}
