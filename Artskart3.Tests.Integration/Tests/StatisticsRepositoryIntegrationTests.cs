using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Statistikkens tellinger over indekstabellen, der et funn har én rad per område det
/// ligger i. Hvert funn skal telles én gang, også når det ligger i flere valgte områder.
///
///   funn  rader                                   art  år
///   1     kommune A, fylke                        A    2024
///   2     havområde                               A    2024
///   3     Svalbard                                B    2023
///   4     kommune B, fylke, verneområde           B    2023
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class StatisticsRepositoryIntegrationTests : IAsyncLifetime
{
    private const int TaxonGroupId = 965100;
    private const int SpeciesA = 965201;
    private const int SpeciesB = 965202;
    private const int Institution = 965301;
    private const int MunicipalityA = 965010;
    private const int MunicipalityB = 965011;
    private const int County = 965020;

    private readonly DatabaseFixture _db;
    private ArtskartDbContext _context = null!;

    public StatisticsRepositoryIntegrationTests(DatabaseFixture db) => _db = db;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        _context = new ArtskartDbContext(options);

        await RemoveTestDataAsync();
        _context.Set<ObservationEntityIndex>().AddRange(
            Row(965401, ObservationIndexEntityType.Municipality, MunicipalityA, SpeciesA, 2024),
            Row(965401, ObservationIndexEntityType.County, County, SpeciesA, 2024),
            Row(965402, ObservationIndexEntityType.OceanArea, 965030, SpeciesA, 2024),
            Row(965403, ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen, 965040, SpeciesB, 2023),
            Row(965404, ObservationIndexEntityType.Municipality, MunicipalityB, SpeciesB, 2023),
            Row(965404, ObservationIndexEntityType.County, County, SpeciesB, 2023),
            Row(965404, ObservationIndexEntityType.RestrictedArea, 965050, SpeciesB, 2023));
        await _context.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await RemoveTestDataAsync();
        await _context.DisposeAsync();
    }

    [Fact]
    public async Task WithoutAreaFilter_CountsEveryObservationOnce()
    {
        var (years, species, speciesPerInstitution) = await CountAsync(new ObservationSearchFilterDto());

        years.Should().Equal(new Dictionary<int, int> { [2024] = 2, [2023] = 2 });
        species.Select(s => (s.TaxonId, s.Count)).Should().BeEquivalentTo([(SpeciesA, 2), (SpeciesB, 2)]);
        speciesPerInstitution.Should().Equal(new Dictionary<int, int> { [Institution] = 2 });
    }

    [Fact]
    public async Task WithAMunicipalitySelected_CountsItsObservations()
    {
        var (years, species, _) = await CountAsync(
            new ObservationSearchFilterDto { MunicipalityIds = [MunicipalityA.ToString()] });

        years.Should().Equal(new Dictionary<int, int> { [2024] = 1 });
        species.Select(s => (s.TaxonId, s.Count)).Should().BeEquivalentTo([(SpeciesA, 1)]);
    }

    [Fact]
    public async Task WithAMunicipalityAndItsCountySelected_CountsEachObservationOnce()
    {
        var (years, species, _) = await CountAsync(new ObservationSearchFilterDto
        {
            MunicipalityIds = [MunicipalityA.ToString()],
            CountyIds = [County.ToString()],
        });

        years.Should().Equal(new Dictionary<int, int> { [2024] = 1, [2023] = 1 });
        species.Select(s => (s.TaxonId, s.Count)).Should().BeEquivalentTo([(SpeciesA, 1), (SpeciesB, 1)]);
    }

    [Fact]
    public async Task SpeciesAlienCategory_UsesDistinctObservationsWithinTheSelectedAreas()
    {
        var index = _context.Set<ObservationEntityIndex>();
        await index.Where(i => i.ObservationId == 965401)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.AlienSpeciesCategoryId, 8));
        await index.Where(i => i.ObservationId == 965402)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.AlienSpeciesCategoryId, 7));

        var repository = CreateRepository();
        var filter = new ObservationSearchFilterDto { TaxonGroupIds = [TaxonGroupId] };
        var allAreas = await repository.ResolveFacetFilterAsync(filter);
        (await repository.GetSpeciesAlienCategoryIdsAsync(allAreas, [SpeciesA, SpeciesB]))
            .Should().Equal(new Dictionary<int, int> { [SpeciesA] = 7 });

        filter.MunicipalityIds = [MunicipalityA.ToString()];
        var municipality = await repository.ResolveFacetFilterAsync(filter);
        (await repository.GetSpeciesAlienCategoryIdsAsync(municipality, [SpeciesA, SpeciesB]))
            .Should().Equal(new Dictionary<int, int> { [SpeciesA] = 8 });
    }

    private async Task<(Dictionary<int, int> Years, IReadOnlyList<SpeciesCategoryCount> Species, Dictionary<int, int> SpeciesPerInstitution)>
        CountAsync(ObservationSearchFilterDto filter)
    {
        // Artsgruppen skiller testens funn fra resten av databasen.
        filter.TaxonGroupIds = [TaxonGroupId];

        var repository = CreateRepository();
        var resolved = await repository.ResolveFacetFilterAsync(filter);

        return (await repository.AggregateYearCountsAsync(resolved),
            await repository.AggregateSpeciesCountsAsync(resolved),
            await repository.AggregateSpeciesPerInstitutionAsync(resolved));
    }

    private SearchRepository CreateRepository() => new(_context, NullLogger<SearchRepository>.Instance,
        Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(),
        new StubCadastralUnitService(), new StubCustomAreaService());

    private static ObservationEntityIndex Row(
        int observationId, ObservationIndexEntityType type, int entityId, int speciesTaxonId, int year) => new()
        {
            ObservationId = observationId,
            EntityTypeId = (int)type,
            EntityId = entityId,
            TaxonGroupId = TaxonGroupId,
            SpeciesTaxonId = speciesTaxonId,
            InstitutionOrgId = Institution,
            DateTimeCollected = new DateTime(year, 6, 1),
            MonthCollected = 6,
            BasisOfRecordId = 965500,
            RegistrationStatusId = 1,
        };

    private async Task RemoveTestDataAsync() =>
        await _context.Set<ObservationEntityIndex>().Where(i => i.TaxonGroupId == TaxonGroupId).ExecuteDeleteAsync();
}
