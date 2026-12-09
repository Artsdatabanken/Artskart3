using System.Net;
using System.Net.Http.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Services;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class FilterUsageEndpointTests : IAsyncLifetime
{
    private const string Url = "/api/FilterUsage";

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public FilterUsageEndpointTests(DatabaseFixture db)
    {
        _factory = new CustomWebApplicationFactory(db.ConnectionString, useTestAuthentication: true);
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-CSRF", "1");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task RecordFilterUsage_CountsAppliedAndUsedSeparatelyPerFilterTypes()
    {
        var filter = new ObservationSearchFilterDto { TaxonIds = [31133], Sensitive = true, WithImages = false };
        const string filterTypes = "sensitive,taxon,withImages";
        var before = await CountsAsync(filterTypes);

        (await _client.PostAsJsonAsync(Url, filter)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _client.PostAsJsonAsync(Url, filter)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _client.PostAsJsonAsync($"{Url}?used=true", filter)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = await CountsAsync(filterTypes);
        (after.Applied - before.Applied).Should().Be(2);
        (after.Used - before.Used).Should().Be(1);
    }

    [Fact]
    public async Task RecordFilterUsage_WithAnEmptyFilter_CountsNone()
    {
        var before = await CountsAsync(ObservationFilterTypes.None);

        var response = await _client.PostAsJsonAsync(Url, new ObservationSearchFilterDto());

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountsAsync(ObservationFilterTypes.None)).Applied.Should().Be(before.Applied + 1);
    }

    [Fact]
    public async Task FilterUsageService_AtTheDailyRowLimit_KeepsCountingKnownCombinationsButAddsNoNewOnes()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var day = new DateOnly(2099, 1, 1);
        var service = new FilterUsageService(context, new FixedDay(day), maxRowsPerDay: 2);

        await service.RecordAsync(new ObservationSearchFilterDto { TaxonIds = [1] }, used: false);
        await service.RecordAsync(new ObservationSearchFilterDto { CountyIds = ["50"] }, used: false);
        await service.RecordAsync(new ObservationSearchFilterDto { Sensitive = true }, used: false);
        await service.RecordAsync(new ObservationSearchFilterDto { TaxonIds = [2] }, used: true);

        var rows = await context.FilterUsages.AsNoTracking()
            .Where(u => u.Day == day)
            .OrderBy(u => u.FilterTypes)
            .Select(u => new { u.FilterTypes, u.AppliedCount, u.UsedCount })
            .ToListAsync();
        rows.Should().BeEquivalentTo(
            [
                new { FilterTypes = "county", AppliedCount = 1, UsedCount = 0 },
                new { FilterTypes = "taxon", AppliedCount = 1, UsedCount = 1 },
            ],
            options => options.WithStrictOrdering());
    }

    private sealed class FixedDay(DateOnly day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
    }

    private async Task<(int Applied, int Used)> CountsAsync(string filterTypes)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var rows = await context.FilterUsages.AsNoTracking().Where(u => u.FilterTypes == filterTypes).ToListAsync();
        return (rows.Sum(r => r.AppliedCount), rows.Sum(r => r.UsedCount));
    }
}
