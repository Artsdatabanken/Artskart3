using System.Net;
using System.Net.Http.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Statistikken gjennom hele API-et. Hvert funn har en kommune- og en fylkesrad i
/// indekstabellen, så et funn som telles to ganger, viser seg i tallene.
///
///   funn  art  kategori  leverandør  dato
///   1     A    K         I1          2024
///   2     A    K         I1          2024
///   3     A    –         I2          2023
///   4     B    –         I2          –
///   5     –    –         I1          2023   bestemt til slekt
///   6     B    –         I2          2022   skjult, telles ikke
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class StatisticsEndpointTests : IAsyncLifetime
{
    private const int TaxonGroupId = 964100;
    private const int SpeciesA = 964201;
    private const int SpeciesB = 964202;
    private const int CategoryId = 964301;
    private const int InstitutionOne = 964401;
    private const int InstitutionTwo = 964402;

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public StatisticsEndpointTests(DatabaseFixture db)
    {
        _factory = new CustomWebApplicationFactory(db.ConnectionString, useTestAuthentication: true);
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-CSRF", "1");
    }

    public async Task InitializeAsync()
    {
        await RemoveTestDataAsync();

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();

        // Rang, gruppe og navn lånes fra et takson som alt finnes, så fremmednøklene holder.
        var borrowed = await context.Set<Taxon>().OrderBy(t => t.Id).FirstAsync();
        context.Set<Taxon>().AddRange(Species(SpeciesA, borrowed), Species(SpeciesB, borrowed));

        context.Set<ObservationEntityIndex>().AddRange(
            Rows(964501, SpeciesA, CategoryId, InstitutionOne, new DateTime(2024, 5, 1))
                .Concat(Rows(964502, SpeciesA, CategoryId, InstitutionOne, new DateTime(2024, 6, 1)))
                .Concat(Rows(964503, SpeciesA, null, InstitutionTwo, new DateTime(2023, 1, 1)))
                .Concat(Rows(964504, SpeciesB, null, InstitutionTwo, null))
                .Concat(Rows(964505, null, null, InstitutionOne, new DateTime(2023, 2, 1)))
                .Concat(Rows(964506, SpeciesB, null, InstitutionTwo, new DateTime(2022, 1, 1), hidden: true)));

        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await RemoveTestDataAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task GetOverview_CountsEachRegistrationOnce()
    {
        var result = await PostAsync<StatisticsOverviewDto>(
            "/api/Statistics/Overview", new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] });

        result.Years.Select(y => (y.Year, y.Count)).Should().Equal((2024, 2), (2023, 2));
        result.TaxonGroups.Select(g => (g.Id, g.Count)).Should().Equal((TaxonGroupId, 5));
        result.Institutions.Select(i => (i.Id, i.Count, i.SpeciesCount))
            .Should().Equal((InstitutionOne, 3, 1), (InstitutionTwo, 2, 2));
    }

    [Fact]
    public async Task GetOverview_WithAProviderSelected_ShowsOnlyThatProvider()
    {
        var result = await PostAsync<StatisticsOverviewDto>(
            "/api/Statistics/Overview",
            new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId], OrganizationIds = [InstitutionTwo] });

        result.Years.Select(y => (y.Year, y.Count)).Should().Equal((2023, 1));
        result.TaxonGroups.Select(g => (g.Id, g.Count)).Should().Equal((TaxonGroupId, 2));
        result.Institutions.Select(i => (i.Id, i.Count, i.SpeciesCount)).Should().Equal((InstitutionTwo, 2, 2));
    }

    [Fact]
    public async Task GetSpecies_ReturnsTheSpeciesMostRegistrationsFirst()
    {
        var filter = new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] };

        var first = await PostAsync<StatisticsSpeciesPageDto>("/api/Statistics/Species?skip=0&take=1", filter);
        var second = await PostAsync<StatisticsSpeciesPageDto>("/api/Statistics/Species?skip=1&take=1", filter);

        first.Total.Should().Be(2);
        var a = first.Species.Should().ContainSingle().Subject;
        (a.TaxonId, a.Count, a.CategoryId).Should().Be((SpeciesA, 3, CategoryId));
        (a.ScientificName, a.Author, a.PopularName)
            .Should().Be(($"statistikk-art-{SpeciesA}", "Autor, 1758", $"statistikk-navn-{SpeciesA}"));

        var b = second.Species.Should().ContainSingle().Subject;
        (b.TaxonId, b.Count, b.CategoryId).Should().Be((SpeciesB, 1, (int?)null));
    }

    [Theory]
    [InlineData("sortBy=PopularName&descending=false", SpeciesA, SpeciesB)]
    [InlineData("sortBy=ScientificName&descending=true", SpeciesB, SpeciesA)]
    [InlineData("sortBy=Author&descending=true", SpeciesA, SpeciesB)]
    [InlineData("sortBy=Category&descending=true&categoryOrder=964301&categoryOrder=964302", SpeciesA, SpeciesB)]
    [InlineData("sortBy=Count&descending=false", SpeciesB, SpeciesA)]
    public async Task GetSpecies_WithSort_ReturnsTheSpeciesInThatOrder(string sort, params int[] expected)
    {
        var filter = new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] };

        var result = await PostAsync<StatisticsSpeciesPageDto>($"/api/Statistics/Species?{sort}", filter);

        result.Species.Select(s => s.TaxonId).Should().Equal(expected);
    }

    [Fact]
    public async Task GetSpecies_WithNegativeSkip_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/Statistics/Species?skip=-1", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<T> PostAsync<T>(string url, ObservationSearchFilterDto filter)
    {
        var response = await _client.PostAsJsonAsync(url, filter);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Taxon Species(int id, Taxon borrowed) => new()
    {
        Id = id,
        TaxonRankId = borrowed.TaxonRankId,
        ExternalTaxonId = id,
        ParentTaxonId = 0,
        ValidScientificNameId = borrowed.ValidScientificNameId,
        ValidScientificName = $"statistikk-art-{id}",
        ValidScientificNameAuthorship = "Autor, 1758",
        PreferredPopularName = $"statistikk-navn-{id}",
        TaxonGroupId = borrowed.TaxonGroupId,
        ExistsInCountry = true,
        ScientificNameIdHiarchy = id.ToString(),
        TaxonIdHiarchy = id.ToString(),
        IsDeleted = false,
    };

    private static IEnumerable<ObservationEntityIndex> Rows(
        int observationId, int? speciesTaxonId, int? categoryId, int institutionId, DateTime? date,
        bool hidden = false) =>
        new[] { ObservationIndexEntityType.Municipality, ObservationIndexEntityType.County }
            .Select(type => new ObservationEntityIndex
            {
                ObservationId = observationId,
                EntityTypeId = (int)type,
                EntityId = 964600 + (int)type,
                TaxonGroupId = TaxonGroupId,
                SpeciesTaxonId = speciesTaxonId,
                CategoryId = categoryId,
                InstitutionOrgId = institutionId,
                DateTimeCollected = date,
                MonthCollected = date is { } d ? (byte)d.Month : null,
                BasisOfRecordId = 964700,
                RegistrationStatusId = 1,
                HiddenByAnnotation = hidden,
            });

    private async Task RemoveTestDataAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ArtskartDbContext>();
        await context.Set<ObservationEntityIndex>().Where(i => i.TaxonGroupId == TaxonGroupId).ExecuteDeleteAsync();
        await context.Set<Taxon>().Where(t => t.Id == SpeciesA || t.Id == SpeciesB).ExecuteDeleteAsync();
    }
}
