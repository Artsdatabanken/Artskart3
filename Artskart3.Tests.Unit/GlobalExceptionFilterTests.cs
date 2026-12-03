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

    [Theory]
    [InlineData("cancelled")]
    [InlineData("task cancelled")]
    [InlineData("wrapped")]
    public void OnException_WhenTheClientAborted_Returns499AndLogsTheAbortAtDebug(string abort)
    {
        Exception exception = abort switch
        {
            "cancelled" => new OperationCanceledException(),
            "task cancelled" => new TaskCanceledException(),
            _ => new InvalidOperationException("Wrapped", new OperationCanceledException()),
        };
        var context = CreateAbortedContext(exception);

        _sut.OnException(context);

        context.Result.Should().BeOfType<StatusCodeResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        context.ExceptionHandled.Should().BeTrue();
        VerifyLogged(LogLevel.Debug, exception);
    }

    [Fact]
    public void OnException_WhenAnotherErrorCoincidesWithTheAbort_Returns499AndLogsAWarning()
    {
        var exception = new InvalidOperationException("Transaction was deadlocked");
        var context = CreateAbortedContext(exception);

        _sut.OnException(context);

        context.Result.Should().BeOfType<StatusCodeResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        VerifyLogged(LogLevel.Warning, exception);
    }

    private void VerifyLogged(LogLevel level, Exception exception)
    {
        _loggerMock.Verify(l => l.Log(level, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            exception, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        _loggerMock.Verify(l => l.Log(It.Is<LogLevel>(other => other != level), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    private static ExceptionContext CreateAbortedContext(Exception exception)
    {
        var context = CreateExceptionContext(exception);
        context.HttpContext.RequestAborted = new CancellationToken(canceled: true);
        return context;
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
