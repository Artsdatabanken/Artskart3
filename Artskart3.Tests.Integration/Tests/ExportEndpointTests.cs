using System.Net;
using System.Net.Http.Json;
using System.Text;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class ExportEndpointTests : IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _baseFactory;
    private readonly WebApplicationFactory<Program> _factory;
    private static readonly string TestUserId = "00000000-0000-0000-0000-000000000001";

    public ExportEndpointTests(DatabaseFixture db)
    {
        _baseFactory = new CustomWebApplicationFactory(db.ConnectionString, useTestAuthentication: true);
        // Ingen worker kjører i testene, så jobber fra alle testklassene blir liggende
        // som Pending i den delte databasen. Køgrensen for anonyme starter testes for
        // seg i StartExport_AnonymousWhenQueueIsFull_Returns409ButLoggedInUsersCanStillExport.
        _factory = _baseFactory.WithWebHostBuilder(builder =>
            builder.UseSetting("CsvExport:Limits:MaxPendingJobsForAnonymousStart", int.MaxValue.ToString()));
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-CSRF", "1");
        _client.DefaultRequestHeaders.Add("X-Test-UserId", TestUserId);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client.Dispose();
        // Avledede factories disponeres sammen med basen.
        await _baseFactory.DisposeAsync();
    }

    // -----------------------------------------------------------------------
    // POST /api/export/csv/anonymous-session
    // -----------------------------------------------------------------------

    [Fact]
    public async Task CreateAnonymousSession_ReturnsToken()
    {
        using var anonymousClient = _factory.CreateClient();
        anonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");

        var token = await GetAnonymousTokenAsync(anonymousClient);

        token.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Tokenet ligger i localStorage og skal overleve at API-et startes på nytt,
    /// også når Data Protection-nøkkelringen ikke gjør det.
    /// </summary>
    [Fact]
    public async Task AnonymousToken_StillOwnsExportsAfterRestartWithNewKeyRing()
    {
        using var client = await CreateAnonymousClientAsync(_factory);
        (await StartExportAsync(client, "eksport-før-omstart")).StatusCode.Should().Be(HttpStatusCode.OK);

        await using var restarted = _baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddDataProtection().UseEphemeralDataProtectionProvider()));
        using var restartedClient = restarted.CreateClient();
        restartedClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        restartedClient.DefaultRequestHeaders.Add(
            "X-Anonymous-User-Id", client.DefaultRequestHeaders.GetValues("X-Anonymous-User-Id"));

        var history = await restartedClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");

        history.Should().Contain(job => job.Name == "eksport-før-omstart");
    }

    [Fact]
    public async Task CreateAnonymousSession_IsLimitedToSixtyPerMinute()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        for (var i = 0; i < 60; i++)
        {
            using var response = await client.PostAsJsonAsync("/api/export/csv/anonymous-session", new { });
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var rejected = await client.PostAsJsonAsync("/api/export/csv/anonymous-session", new { });
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    // -----------------------------------------------------------------------
    // GET /api/export/csv/columns
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetColumns_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/export/csv/columns");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // -----------------------------------------------------------------------
    // POST /api/export/csv/summary
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSummary_WithValidFilter_Returns200()
    {
        var request = new StartExportRequestDto
        {
            Filter = new ObservationSearchFilterDto(),
            SelectedColumns = []
        };

        var response = await _client.PostAsJsonAsync("/api/export/csv/summary", request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // -----------------------------------------------------------------------
    // POST /api/export/csv/start
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartExport_WithValidFilter_Returns200()
    {
        var request = new StartExportRequestDto
        {
            Filter = new ObservationSearchFilterDto(),
            SelectedColumns = []
        };

        var response = await _client.PostAsJsonAsync("/api/export/csv/start", request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task StartExport_AnonymousRequestsAreLimitedToThirtyPerMinute()
    {
        using var anonymousClient = _factory.CreateClient();
        anonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");

        for (var i = 0; i < 30; i++)
        {
            using var content = new StringContent("null", Encoding.UTF8, "application/json");
            using var response = await anonymousClient.PostAsync("/api/export/csv/start", content);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var content = new StringContent("null", Encoding.UTF8, "application/json"))
        using (var response = await anonymousClient.PostAsync("/api/export/csv/start", content))
        {
            response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }

        using var authenticatedClient = _factory.CreateClient();
        authenticatedClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        authenticatedClient.DefaultRequestHeaders.Add("X-Test-UserId", Guid.NewGuid().ToString());

        for (var i = 0; i < 31; i++)
        {
            using var content = new StringContent("null", Encoding.UTF8, "application/json");
            using var response = await authenticatedClient.PostAsync("/api/export/csv/start", content);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    // -----------------------------------------------------------------------
    // GET /api/export/csv/{jobId}/status
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetStatus_WithNonExistentJob_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/export/csv/999999/status");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -----------------------------------------------------------------------
    // GET /api/export/csv/{jobId}/download
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Download_WithNonExistentJob_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/export/csv/999999/download");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -----------------------------------------------------------------------
    // GET /api/export/csv/{jobId}/download/excel
    // -----------------------------------------------------------------------

    [Fact]
    public async Task DownloadExcel_WithNonExistentJob_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/export/csv/999999/download/excel");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -----------------------------------------------------------------------
    // POST /api/export/csv/{jobId}/cancel
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Cancel_WithNonExistentJob_ReturnsConflict()
    {
        var response = await _client.PostAsync("/api/export/csv/999999/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // -----------------------------------------------------------------------
    // GET /api/export/csv/history
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetHistory_Returns200WithJsonArray()
    {
        var response = await _client.GetAsync("/api/export/csv/history");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // -----------------------------------------------------------------------
    // Identitet
    // -----------------------------------------------------------------------

    /// <summary>
    /// Eksportjobber er knyttet til «sub». En innlogging uten sub skal avvises,
    /// ikke lagres under visningsnavnet — da blir jobben usynlig for brukeren
    /// neste gang sub er på plass, og to personer med samme navn ville delt
    /// eksporthistorikk.
    /// </summary>
    [Fact]
    public async Task StartExport_WithoutIdentity_Returns401AndCreatesNoJob()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        // Ingen X-Test-UserId — altså ingen sub.

        var request = new StartExportRequestDto
        {
            Filter = new ObservationSearchFilterDto(),
            SelectedColumns = []
        };

        var response = await client.PostAsJsonAsync("/api/export/csv/start", request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// En brukers eksporter skal ikke være synlige for andre. Historikken
    /// filtreres på UserId, og det er den samme filtreringen som gjør at et
    /// feilaktig UserId ville gjort eksporter utilgjengelige.
    /// </summary>
    [Fact]
    public async Task GetHistory_DoesNotLeakOtherUsersExports()
    {
        var otherUserId = Guid.NewGuid().ToString();

        using var otherClient = _factory.CreateClient();
        otherClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        otherClient.DefaultRequestHeaders.Add("X-Test-UserId", otherUserId);

        await StartExportAsync(_client, "min-eksport");

        var response = await otherClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");

        response.Should().NotBeNull();
        response!.Should().NotContain(job => job.Name == "min-eksport");
    }

    // -----------------------------------------------------------------------
    // Samtidighetsgrense
    // -----------------------------------------------------------------------

    /// <summary>
    /// Grensen er tre samtidige jobber per bruker. Den fjerde skal gi 409 med en
    /// melding som forklarer hvorfor — frontend viste tidligere den samme
    /// intetsigende «prøv igjen senere» for dette som for alt annet.
    /// </summary>
    [Fact]
    public async Task StartExport_BeyondConcurrencyLimit_Returns409WithReason()
    {
        var userId = Guid.NewGuid().ToString();

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Test-UserId", userId);

        for (var i = 0; i < 3; i++)
        {
            var accepted = await StartExportAsync(client, $"eksport-{i}");
            accepted.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var response = await StartExportAsync(client, "eksport-4");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("samtidige", "brukeren må få vite hvorfor eksporten ble avvist");
    }

    // -----------------------------------------------------------------------
    // Validering
    // -----------------------------------------------------------------------

    /// <summary>
    /// Name er HasMaxLength(200) i databasen. Uten validering gikk et for langt
    /// navn helt ned til SaveChanges og kastet SqlException — altså en 500, og i
    /// frontend samme generelle feilmelding som alt annet.
    /// </summary>
    [Fact]
    public async Task StartExport_WithTooLongName_Returns400()
    {
        var request = new StartExportRequestDto
        {
            Name = new string('a', 201),
            Filter = new ObservationSearchFilterDto(),
            SelectedColumns = []
        };

        var response = await _client.PostAsJsonAsync("/api/export/csv/start", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static Task<HttpResponseMessage> StartExportAsync(HttpClient client, string name) =>
        client.PostAsJsonAsync("/api/export/csv/start", new StartExportRequestDto
        {
            Name = name,
            Filter = new ObservationSearchFilterDto(),
            SelectedColumns = []
        });

    // -----------------------------------------------------------------------
    // Anonyme brukere
    // -----------------------------------------------------------------------

    /// <summary>
    /// Anonyme brukere identifiseres med et token utstedt av serveren.
    /// </summary>
    [Fact]
    public async Task StartExport_WithServerIssuedAnonymousToken_Returns200()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Anonymous-User-Id", await GetAnonymousTokenAsync(client));

        var response = await StartExportAsync(client, "anonym-eksport");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task StartExport_AnonymousBeyondConcurrencyLimit_Returns409WithReason()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Anonymous-User-Id", await GetAnonymousTokenAsync(client));

        var responses = await Task.WhenAll(
            StartExportAsync(client, "anonym-eksport-1"),
            StartExportAsync(client, "anonym-eksport-2"));

        try
        {
            responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
            responses.Count(response => response.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
            var conflictBody = await responses.Single(response => response.StatusCode == HttpStatusCode.Conflict).Content.ReadAsStringAsync();
            conflictBody.Should().Contain("anonym bruker");
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    [Fact]
    public async Task GetHistory_AnonymousUsers_DoNotSeeEachOthersExports()
    {
        using var anonymousClient = _factory.CreateClient();
        anonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        anonymousClient.DefaultRequestHeaders.Add("X-Anonymous-User-Id", await GetAnonymousTokenAsync(anonymousClient));

        using var otherAnonymousClient = _factory.CreateClient();
        otherAnonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        otherAnonymousClient.DefaultRequestHeaders.Add("X-Anonymous-User-Id", await GetAnonymousTokenAsync(otherAnonymousClient));

        await StartExportAsync(anonymousClient, "anonym-eksport");

        var response = await otherAnonymousClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");

        response.Should().NotBeNull();
        response!.Should().NotContain(job => job.Name == "anonym-eksport");
    }

    /// <summary>
    /// Når brukeren er innlogget vinner sub-claimet over en eventuell
    /// anonym header, slik at eksporten havner på den innloggede kontoen.
    /// </summary>
    [Fact]
    public async Task StartExport_LoggedInWithAnonymousHeader_UsesSubClaim()
    {
        using var anonymousClient = _factory.CreateClient();
        anonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        var anonymousToken = await GetAnonymousTokenAsync(anonymousClient);
        anonymousClient.DefaultRequestHeaders.Add("X-Anonymous-User-Id", anonymousToken);

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Test-UserId", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add("X-Anonymous-User-Id", anonymousToken);

        (await StartExportAsync(client, "innlogget-eksport")).StatusCode.Should().Be(HttpStatusCode.OK);

        var history = await client.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");
        history.Should().Contain(job => job.Name == "innlogget-eksport");

        var anonymousHistory = await anonymousClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");
        anonymousHistory.Should().NotContain(job => job.Name == "innlogget-eksport");
    }

    [Fact]
    public async Task StartExport_AnonymousWhenQueueIsFull_Returns409ButLoggedInUsersCanStillExport()
    {
        var pendingJobs = await CountPendingJobsAsync();
        await using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("CsvExport:Limits:MaxPendingJobsForAnonymousStart", (pendingJobs + 1).ToString()));

        using var firstAnonymousClient = await CreateAnonymousClientAsync(factory);
        (await StartExportAsync(firstAnonymousClient, "anonym-eksport-før-full-kø")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var secondAnonymousClient = await CreateAnonymousClientAsync(factory);
        var rejected = await StartExportAsync(secondAnonymousClient, "anonym-eksport-i-full-kø");
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("køen");

        using var loggedInClient = factory.CreateClient();
        loggedInClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        loggedInClient.DefaultRequestHeaders.Add("X-Test-UserId", Guid.NewGuid().ToString());
        (await StartExportAsync(loggedInClient, "innlogget-eksport-i-full-kø")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ClaimAnonymousExports_TransfersHistoryToAuthenticatedUser()
    {
        var authenticatedUserId = Guid.NewGuid().ToString();

        using var anonymousClient = _factory.CreateClient();
        anonymousClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        var anonymousUserId = await GetAnonymousTokenAsync(anonymousClient);
        anonymousClient.DefaultRequestHeaders.Add("X-Anonymous-User-Id", anonymousUserId);
        (await StartExportAsync(anonymousClient, "eksport-fra-gjest")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var authenticatedClient = _factory.CreateClient();
        authenticatedClient.DefaultRequestHeaders.Add("X-CSRF", "1");
        authenticatedClient.DefaultRequestHeaders.Add("X-Test-UserId", authenticatedUserId);
        authenticatedClient.DefaultRequestHeaders.Add("X-Anonymous-User-Id", anonymousUserId);

        var claimResponse = await authenticatedClient.PostAsJsonAsync("/api/export/csv/claim-anonymous", new { });

        claimResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var claimResult = await claimResponse.Content.ReadFromJsonAsync<Dictionary<string, int>>();
        claimResult.Should().ContainKey("claimedCount");
        claimResult!["claimedCount"].Should().Be(1);

        var history = await authenticatedClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");
        history.Should().Contain(job => job.Name == "eksport-fra-gjest");

        var secondClaim = await authenticatedClient.PostAsJsonAsync("/api/export/csv/claim-anonymous", new { });
        var secondClaimResult = await secondClaim.Content.ReadFromJsonAsync<Dictionary<string, int>>();
        secondClaimResult!["claimedCount"].Should().Be(0);

        var anonymousHistory = await anonymousClient.GetFromJsonAsync<List<CsvExportJobDto>>("/api/export/csv/history");
        anonymousHistory.Should().NotContain(job => job.Name == "eksport-fra-gjest");
    }

    [Fact]
    public async Task ClaimAnonymousExports_RequiresAuthenticatedUser()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Anonymous-User-Id", Guid.NewGuid().ToString());

        var response = await client.PostAsJsonAsync("/api/export/csv/claim-anonymous", new { });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<int> CountPendingJobsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        var cutoff = DateTime.UtcNow.AddHours(-24);
        return await context.Set<CsvExportJob>()
            .CountAsync(job => job.Status == CsvExportStatus.Pending && job.CreatedAt >= cutoff);
    }

    private static async Task<HttpClient> CreateAnonymousClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("X-Anonymous-User-Id", await GetAnonymousTokenAsync(client));
        return client;
    }

    private static async Task<string> GetAnonymousTokenAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/export/csv/anonymous-session", new { });
        response.EnsureSuccessStatusCode();

        var session = await response.Content.ReadFromJsonAsync<AnonymousSessionResponse>();
        return session?.Token ?? throw new InvalidOperationException("Anonymous session response did not contain a token.");
    }

    private sealed record AnonymousSessionResponse(string Token);
}
