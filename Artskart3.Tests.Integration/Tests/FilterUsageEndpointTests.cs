using System.Net;
using System.Net.Http.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Infrastructure.Data;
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

    private async Task<(int Applied, int Used)> CountsAsync(string filterTypes)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var rows = await context.FilterUsages.AsNoTracking().Where(u => u.FilterTypes == filterTypes).ToListAsync();
        return (rows.Sum(r => r.AppliedCount), rows.Sum(r => r.UsedCount));
    }
}
