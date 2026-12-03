using System.Reflection;
using Artskart3.Api.Controllers;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Constants;
using FluentAssertions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Unit;

public class FacetQueryLimiterTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private static FacetQueryLimiter Limiter(int slots, int timeoutSeconds = 30) =>
        new(Options.Create(new FacetCountOptions { MaxTotalConcurrency = slots, QueryTimeoutSeconds = timeoutSeconds }));

    [Fact]
    public async Task Taket_deles_av_alle_kallerne()
    {
        var limiter = Limiter(slots: 2);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bothRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var highest = 0;
        var gate = new Lock();

        async Task<int> Query(CancellationToken token)
        {
            lock (gate)
            {
                running++;
                highest = Math.Max(highest, running);
                if (running == 2) bothRunning.TrySetResult();
            }

            await release.Task.WaitAsync(token);

            lock (gate) running--;
            return 1;
        }

        var queries = Enumerable.Range(0, 6).Select(_ => limiter.RunAsync(Query, CancellationToken.None)).ToArray();
        await bothRunning.Task.WaitAsync(TestTimeout);

        queries.Should().OnlyContain(q => !q.IsCompleted);
        release.SetResult();
        (await Task.WhenAll(queries).WaitAsync(TestTimeout)).Should().HaveCount(6);
        highest.Should().Be(2);
    }

    [Fact]
    public async Task For_lang_tid_gir_TimeoutException_og_frigir_plassen()
    {
        var limiter = Limiter(slots: 1, timeoutSeconds: 1);

        var slow = () => limiter.RunAsync(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 1;
        }, CancellationToken.None);

        await slow.Should().ThrowAsync<TimeoutException>();
        (await limiter.RunAsync(_ => Task.FromResult(2), CancellationToken.None).WaitAsync(TestTimeout)).Should().Be(2);
    }

    [Fact]
    public async Task Avbrudd_fra_klienten_er_ikke_en_tidsfeil_og_frigir_plassen()
    {
        var limiter = Limiter(slots: 1);
        using var client = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var query = limiter.RunAsync(async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return 1;
        }, client.Token);
        await started.Task.WaitAsync(TestTimeout);
        await client.CancelAsync();

        await FluentActions.Awaiting(() => query).Should().ThrowAsync<OperationCanceledException>();
        (await limiter.RunAsync(_ => Task.FromResult(2), CancellationToken.None).WaitAsync(TestTimeout)).Should().Be(2);
    }

    [Fact]
    public async Task Avbrudd_i_koen_starter_ikke_tellingen_og_bruker_ingen_plass()
    {
        var limiter = Limiter(slots: 1);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = limiter.RunAsync(_ => release.Task, CancellationToken.None);
        using var client = new CancellationTokenSource();
        var wasStarted = false;

        var queued = limiter.RunAsync(_ =>
        {
            wasStarted = true;
            return Task.FromResult(1);
        }, client.Token);
        await client.CancelAsync();

        await FluentActions.Awaiting(() => queued).Should().ThrowAsync<OperationCanceledException>();
        wasStarted.Should().BeFalse();

        release.SetResult(1);
        await first.WaitAsync(TestTimeout);
        (await limiter.RunAsync(_ => Task.FromResult(2), CancellationToken.None).WaitAsync(TestTimeout)).Should().Be(2);
    }

    [Fact]
    public async Task Feil_i_tellingen_beholdes_og_frigir_plassen()
    {
        var limiter = Limiter(slots: 1);

        var failing = () => limiter.RunAsync<int>(_ => throw new InvalidOperationException("feil"), CancellationToken.None);

        await failing.Should().ThrowAsync<InvalidOperationException>();
        (await limiter.RunAsync(_ => Task.FromResult(2), CancellationToken.None).WaitAsync(TestTimeout)).Should().Be(2);
    }

    /// <summary>Uten en egen policy tar tallene plass fra kart- og listesøkene.</summary>
    [Fact]
    public void Endepunktet_har_sin_egen_koe() =>
        typeof(SearchController).GetMethod(nameof(SearchController.GetFacetCounts))!
            .GetCustomAttribute<EnableRateLimitingAttribute>()!
            .PolicyName.Should().Be(SearchConstants.FacetCountRateLimitPolicy);
}
