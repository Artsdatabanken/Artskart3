using Artskart3.Infrastructure.Persistence.Services;
using Artskart3.Core.Application.Services.Implementations;
using System.Data.Common;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Data.Interceptors;
using Artskart3.Infrastructure.Import.Writing;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using HiddenObservationFilter = Artskart3.Core.Domain.Enums.HiddenObservationFilter;
using ObservationIndexEntityType = Artskart3.Core.Domain.Enums.ObservationIndexEntityType;
using RegistrationStatus = Artskart3.Core.Domain.Enums.RegistrationStatus;
using TagEnum = Artskart3.Core.Domain.Enums.Tag;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class SearchRepositoryIntegrationTests : IAsyncLifetime
{
    private const int TestAreaTypeMunicipalityId = 910001;

    // Datasett-id som garantert ikke er knyttet til noen observasjon.
    private const int UnusedDatasetOrgId = 987654321;
    private const int TestAreaTypeCountyId = 910002;
    private const int TestBasisOfRecordOneId = 920001;
    private const int TestBasisOfRecordTwoId = 920002;
    private const int TestCategoryTypeId = 930001;
    private const int TestCategoryOneId = 930002;
    private const int TestCategoryTwoId = 930003;
    private int _testAlienCategoryId;
    private const int TestTaxonGroupId = 940001;
    private const int TestTaxonRankId = 940002;
    private const int TestTaxonExactId = 950001;
    private const int TestTaxonStartsId = 950002;
    private const int TestTaxonContainsId = 950003;
    private const int TestTaxonDeletedId = 950004;
    private const int TestTaxonMissingObservationId = 950005;
    private const int TestTaxonNameExactId = 960001;
    private const int TestTaxonNameStartsId = 960002;
    private const int TestTaxonNameContainsId = 960003;
    private const int TestTaxonNameDeletedId = 960004;
    private const int TestTaxonNameMissingObservationId = 960005;
    private const int TestObservationTaxonGroupOneId = 970001;
    private const int TestObservationTaxonGroupTwoId = 970002;

    /// <summary>
    /// Områdeid for indeksradene til grunnoppsettets observasjoner. Ligger bevisst
    /// utenfor 981xxx-rekkevidden CompleteFilter-testene bruker, og ingen Area i
    /// grunnoppsettet har numerisk Fid, så radene påvirker ikke områdetellingene.
    /// </summary>
    private const int TestLocationsAreaEntityId = 970010;
    // CompleteFilter: samling er en Organization-ID, ikke lenger en kode-streng.
    private const int CollectionOne = 1;
    private const int CollectionTwo = 2;
    private const string CadastralUnitId = "1101-1/2";

    private readonly DatabaseFixture _db;
    private ArtskartDbContext _context = null!;
    private SearchRepository _repository = null!;
    private Location _locationOne = null!;
    private Location _locationTwo = null!;
    private Location _locationThree = null!;

    public SearchRepositoryIntegrationTests(DatabaseFixture db)
    {
        _db = db;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        _context = new ArtskartDbContext(options);
        _repository = new SearchRepository(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        await SeedTestDataAsync();
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
    }

    [Fact]
    public async Task GetLocationsAsync_GroupsObservationsByLocation()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId }
        });

        result.Should().HaveCount(3);
        result.Should().Contain(model => model.Id == _locationOne.Id && model.ObservationCount == 3);
        result.Should().Contain(model => model.Id == _locationTwo.Id && model.ObservationCount == 2);
        result.Should().Contain(model => model.Id == _locationThree.Id && model.ObservationCount == 1);
    }

    [Fact]
    public async Task GetLocationsAsync_SetsRegistrationStatusFromAllObservationsAtLocation()
    {
        var filter = new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId }
        };
        var observationIds = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationTwo.Id)
            .OrderBy(o => o.Id).Select(o => o.Id).ToListAsync();
        observationIds.Should().HaveCount(2);

        async Task<RegistrationStatus> StatusOf(Location location) =>
            (await _repository.GetLocationsAsync(filter)).Single(l => l.Id == location.Id).RegistrationStatus;

        try
        {
            await AddTagRowAsync(observationIds[0], TagEnum.Absent);
            (await StatusOf(_locationTwo)).Should().Be(RegistrationStatus.Found);

            await AddTagRowAsync(observationIds[1], TagEnum.Absent);
            await AddTagRowAsync(observationIds[1], TagEnum.NotRecovered);
            (await StatusOf(_locationTwo)).Should().Be(RegistrationStatus.NotRecovered);

            await RemoveSyntheticTagRowAsync(observationIds[1], (int)TagEnum.NotRecovered);
            (await StatusOf(_locationTwo)).Should().Be(RegistrationStatus.Absent);
            (await StatusOf(_locationOne)).Should().Be(RegistrationStatus.Found);
        }
        finally
        {
            foreach (var observationId in observationIds)
            {
                await RemoveSyntheticTagRowAsync(observationId, (int)TagEnum.Absent);
                await RemoveSyntheticTagRowAsync(observationId, (int)TagEnum.NotRecovered);
            }
        }
    }

    [Fact]
    public async Task GetLocationsAsync_OrdersByObservationCountDescending()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId }
        });

        result.Select(x => x.ObservationCount).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByTaxonGroupId()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId }
        });

        // Should return only locations that have observations with TestObservationTaxonGroupOneId
        result.Should().NotBeEmpty();
        result.Count().Should().BeGreaterThanOrEqualTo(2); // At least location 1 and 3
        result.Select(x => x.Id).Should().Contain(_locationOne.Id);
        result.Select(x => x.Id).Should().Contain(_locationThree.Id);
        // Should NOT contain location 2 which only has TaxonGroupTwoId
        result.Select(x => x.Id).Should().NotContain(_locationTwo.Id);
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByTaxonGroupIdOnly()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId }
        });

        result.Should().NotBeEmpty();
        result.Select(x => x.Id).Should().Contain(_locationOne.Id);
        result.Select(x => x.Id).Should().Contain(_locationThree.Id);
        result.Select(x => x.Id).Should().NotContain(_locationTwo.Id);
    }

    /// <summary>
    /// Uten underliggende taksa matches observasjonens eget TaxonId, ikke hierarkitabellen.
    /// Alle testobservasjonene er bestemt til TestTaxonExactId.
    /// </summary>
    [Fact]
    public async Task GetLocationsAsync_WithoutDescendantTaxa_MatchesObservationTaxonId()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonIds = [TestTaxonExactId],
            IncludeDescendantTaxa = false,
        });

        result.Should().Contain(model => model.Id == _locationOne.Id && model.ObservationCount == 3);
        result.Should().Contain(model => model.Id == _locationTwo.Id && model.ObservationCount == 2);
        result.Should().Contain(model => model.Id == _locationThree.Id && model.ObservationCount == 1);
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByCategory()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            CategoryIds = new[] { TestCategoryOneId }
        });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(_locationOne.Id);
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByEffectiveAlienSpeciesAssessment()
    {
        var filter = new LocationSearchFilterDto
        {
            CategoryIds = [_testAlienCategoryId],
            TaxonIds = [TestTaxonExactId],
            IncludeDescendantTaxa = false
        };
        var result = await _repository.GetLocationsAsync(filter);

        result.Select(location => location.Id)
            .Should().BeEquivalentTo([_locationOne.Id, _locationTwo.Id, _locationThree.Id]);

        var observations = await _repository.GetObservationsAsync(new ObservationSearchFilterDto
        {
            CategoryIds = [_testAlienCategoryId],
            TaxonIds = [TestTaxonExactId],
            IncludeDescendantTaxa = false
        });
        observations.Should().HaveCount(6)
            .And.OnlyContain(observation =>
                observation.AlienSpeciesCategoryId == _testAlienCategoryId &&
                (observation.CategoryId == TestCategoryOneId || observation.CategoryId == TestCategoryTwoId));
    }

    [Fact]
    public async Task CategoryFacet_CountsBothAssessmentsWithoutCountingTheObservationTwiceInTotals()
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        var legacyAlienId = await _context.Categories
            .Where(c => c.CategoryType.Name == "Fremmedart" && c.Code == "LO")
            .Select(c => c.Id)
            .SingleAsync();
        SeedIndexRow(985001, 981956, TestCategoryOneId, _testAlienCategoryId);
        SeedIndexRow(985001, 981957, TestCategoryOneId, _testAlienCategoryId);
        SeedIndexRow(985002, 981956, legacyAlienId, _testAlienCategoryId);
        SeedIndexRow(985003, 981956, TestCategoryTwoId);
        await _context.SaveChangesAsync();
        var filter = new ObservationSearchFilterDto { ObservationIds = [985001, 985002, 985003] };
        var resolved = await _repository.ResolveFacetFilterAsync(filter);
        var facet = FacetCountCacheDimensions.FindDimension("category")!;
        var mask = FilterMask.Select(filter);
        var counts = await _repository.AggregateFacetCountsAsync(resolved, facet, mask);
        counts.Should().BeEquivalentTo(new Dictionary<int, int>
        {
            [TestCategoryOneId] = 1,
            [TestCategoryTwoId] = 1,
            [_testAlienCategoryId] = 2
        });

        var combinations = await _repository.AggregateFacetCombinationsAsync(resolved, [facet], 0, mask);
        FacetAggregationPlan.SumDimension(0, combinations, includeAlienSpeciesCategory: true).Should().BeEquivalentTo(counts);
        combinations.Sum(combination => combination.Count).Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportIndexRebuild_WritesTheEffectiveRegionalAlienCategory(bool svalbard)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        var area = CreateArea("Repo importområde", svalbard ? 2 : TestAreaTypeMunicipalityId, 0, 2);
        area.Fid = svalbard ? "21" : "981956";
        _locationOne.Areas.Add(area);
        var observation = await _context.Observations
            .Where(o => o.LocationId == _locationOne.Id && o.CategoryId == TestCategoryOneId)
            .OrderBy(o => o.Id).FirstAsync();
        observation.ProxyId = "test/import/alien-category";

        var regionalCategoryId = await _context.Categories
            .Where(c => c.CategoryType.Name == "Fremmedart" && c.Code == "LO")
            .Select(c => c.Id)
            .SingleAsync();
        _context.TaxonAssessments.Add(new TaxonAssessment
        {
            ScientificNameId = TestTaxonNameExactId,
            TaxonId = TestTaxonExactId,
            CategoryTypeId = 2,
            CategoryId = regionalCategoryId,
            Area = "S",
            ExternalAssessmentId = "repo-regional-assessment",
            IsEffective = true,
            Source = Artskart3.Core.Domain.Enums.TaxonAssessmentSource.Current
        });
        await _context.SaveChangesAsync();

        await _context.Database.ExecuteSqlRawAsync("CREATE TABLE #stg_Observation (ProxyId nvarchar(255));");
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO #stg_Observation (ProxyId) VALUES ({observation.ProxyId});");
        await _context.Database.ExecuteSqlRawAsync(DerivedTableSql.TaxonomySteps[^1].Sql);

        var rows = await _context.Set<ObservationEntityIndex>().AsNoTracking()
            .Where(idx => idx.ObservationId == observation.Id).ToListAsync();
        rows.Should().NotBeEmpty().And.OnlyContain(idx =>
            idx.CategoryId == TestCategoryOneId &&
            idx.AlienSpeciesCategoryId == (svalbard ? regionalCategoryId : _testAlienCategoryId));
    }

    [Fact]
    public async Task AlienCategoryWithoutAreaIndex_UsesTheRegionalAssessmentForSearchAndPaging()
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        var svalbardCategoryId = await _context.Categories
            .Where(c => c.CategoryType.Name == "Fremmedart" && c.Code == "LO")
            .Select(c => c.Id)
            .SingleAsync();
        _context.TaxonAssessments.Add(new TaxonAssessment
        {
            ScientificNameId = TestTaxonNameExactId,
            TaxonId = TestTaxonExactId,
            CategoryTypeId = 2,
            CategoryId = svalbardCategoryId,
            Area = "S",
            ExternalAssessmentId = "repo-unindexed-assessment",
            Source = Artskart3.Core.Domain.Enums.TaxonAssessmentSource.Current,
            IsEffective = true
        });
        var area = CreateArea("Repo Svalbard uten indeks", 2, 0, 2);
        area.Fid = "21";
        _locationOne.Areas.Add(area);
        await _context.SaveChangesAsync();

        var observations = await _context.Observations.Where(o => o.LocationId == _locationOne.Id)
            .OrderBy(o => o.Id).Take(2).AsNoTracking().ToListAsync();
        var unindexed = observations[0];
        var zero = observations[1];
        var index = _context.Set<ObservationEntityIndex>();
        await index.Where(i => i.ObservationId == unindexed.Id).ExecuteDeleteAsync();
        await index.Where(i => i.ObservationId == zero.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.AlienSpeciesCategoryId, 0));

        var filter = new ObservationSearchFilterDto { ObservationIds = [unindexed.Id, zero.Id], CategoryIds = [svalbardCategoryId] };
        var result = (await _repository.GetObservationsAsync(filter)).Should().ContainSingle().Which;
        result.Id.Should().Be(unindexed.Id);
        result.AlienSpeciesCategoryId.Should().Be(svalbardCategoryId);
        filter.CategoryIds = [_testAlienCategoryId];
        (await _repository.GetObservationsAsync(filter)).Should().BeEmpty();

        filter.CategoryIds = null;
        var rows = await _repository.GetObservationSummaryAsync(new() { LocationIds = [_locationOne.Id], Filter = filter });
        rows.Should().Contain(r => r.ObservationId == unindexed.Id && r.AlienSpeciesCategoryId == svalbardCategoryId);
        rows.Should().Contain(r => r.ObservationId == zero.Id && r.AlienSpeciesCategoryId == null);

        var page = new ObservationSummaryPageRequestDto
        {
            Filter = filter, LocationIds = [_locationOne.Id], TaxonId = unindexed.TaxonId,
            RegistrationStatusId = unindexed.RegistrationStatusId, CategoryIds = [svalbardCategoryId], Take = 25
        };
        (await _repository.GetObservationSummaryPageAsync(page)).Should().ContainSingle().Which.Id.Should().Be(unindexed.Id);
        page.CategoryIds = [svalbardCategoryId, TestCategoryOneId];
        (await _repository.GetObservationSummaryPageAsync(page)).Select(o => o.Id).Should().BeEquivalentTo([unindexed.Id, zero.Id]);
        page.AlienSpeciesCategoryIds = [null];
        (await _repository.GetObservationSummaryPageAsync(page)).Should().ContainSingle().Which.Id.Should().Be(zero.Id);
    }

    [Fact]
    public async Task GetObservationsAsync_IgnoresLegacyAlienCategoryWithOrWithoutAnAreaFilter()
    {
        var oldCategoryId = await _context.Categories
            .Where(c => c.CategoryType.Name == "Fremmedart" && c.Code == "LO")
            .Select(c => c.Id)
            .SingleAsync();
        var observation = await _context.Observations.AsNoTracking()
            .Where(o => o.LocationId == _locationOne.Id)
            .OrderBy(o => o.Id)
            .FirstAsync();
        var observationRow = _context.Observations.Where(o => o.Id == observation.Id);
        const int areaId = 981955;
        try
        {
            await observationRow.ExecuteUpdateAsync(update => update.SetProperty(o => o.CategoryId, oldCategoryId));
            _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
            {
                ObservationId = observation.Id,
                EntityTypeId = (int)ObservationIndexEntityType.Municipality,
                EntityId = areaId,
                CategoryId = oldCategoryId,
                LocationId = observation.LocationId,
                AlienSpeciesCategoryId = _testAlienCategoryId
            });
            await _context.SaveChangesAsync();

            var filter = new ObservationSearchFilterDto { ObservationIds = [observation.Id], CategoryIds = [oldCategoryId] };
            (await _repository.GetObservationsAsync(filter)).Should().BeEmpty();
            filter.MunicipalityIds = [areaId.ToString()];
            (await _repository.GetObservationsAsync(filter)).Should().BeEmpty();

            filter.CategoryIds = [_testAlienCategoryId];
            var inArea = (await _repository.GetObservationsAsync(filter)).Should().ContainSingle().Which;
            inArea.Id.Should().Be(observation.Id);
            inArea.CategoryId.Should().BeNull();
            inArea.AlienSpeciesCategoryId.Should().Be(_testAlienCategoryId);

            filter.MunicipalityIds = null;
            var withoutArea = (await _repository.GetObservationsAsync(filter)).Should().ContainSingle().Which;
            withoutArea.Id.Should().Be(observation.Id);
            withoutArea.CategoryId.Should().BeNull();
            withoutArea.AlienSpeciesCategoryId.Should().Be(_testAlienCategoryId);

            var summary = (await _repository.GetObservationSummaryAsync(new ObservationSummaryRequestDto
            {
                LocationIds = [_locationOne.Id],
                Filter = filter
            })).Should().ContainSingle().Which;
            summary.ObservationId.Should().Be(observation.Id);
            summary.CategoryId.Should().BeNull();
            summary.CategoryCode.Should().BeNull();
            summary.CategoryTypeId.Should().BeNull();
            summary.AlienSpeciesCategoryId.Should().Be(_testAlienCategoryId);
            summary.AlienSpeciesCategoryCode.Should().Be("HI");

            var page = new ObservationSummaryPageRequestDto
            {
                LocationIds = [_locationOne.Id],
                Filter = filter,
                TaxonId = observation.TaxonId,
                RegistrationStatusId = observation.RegistrationStatusId,
                CategoryIds = [null],
                AlienSpeciesCategoryIds = [_testAlienCategoryId],
                Take = 25
            };
            (await _repository.GetObservationSummaryPageAsync(page)).Should().ContainSingle().Which.Id.Should().Be(observation.Id);
            page.AlienSpeciesCategoryIds = [null];
            (await _repository.GetObservationSummaryPageAsync(page)).Should().BeEmpty();
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(idx => idx.ObservationId == observation.Id && idx.EntityId == areaId)
                .ExecuteDeleteAsync();
            await observationRow.ExecuteUpdateAsync(update => update.SetProperty(o => o.CategoryId, observation.CategoryId));
        }
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByBasisOfRecord()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            BasisOfRecordIds = new[] { TestBasisOfRecordOneId }
        });

        result.Select(location => location.Id).Should().BeEquivalentTo([_locationOne.Id, _locationThree.Id]);
    }

    // CollectionId-filtrering er erstattet av OrganizationIds via ObservationEntityIndex.
    // OrganizationIds-filtrering krever seeding av ObservationEntityIndex-tabellen.

    [Fact]
    public async Task GetLocationsAsync_FiltersByCoordinatePrecisionFrom()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId },
            CoordinatePrecision = new CoordinatePrecisionDto { From = 100 }
        });

        result.Select(location => location.Id).Should().BeEquivalentTo([_locationTwo.Id, _locationThree.Id]);
    }

    [Fact]
    public async Task GetLocationsAsync_FiltersByCoordinatePrecisionTo()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId },
            CoordinatePrecision = new CoordinatePrecisionDto { To = 50 }
        });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(_locationOne.Id);
    }

    [Fact]
    public async Task GetLocationsAsync_LimitsToMaxResults()
    {
        var result = await _repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId },
            MaxResults = 2
        });

        result.Should().HaveCount(2);
        result.Select(location => location.Id).Should().ContainInOrder(_locationOne.Id, _locationTwo.Id);
    }

    /// <summary>
    /// Antallet teller fra samme kilde som lokasjonssøket, så de to må gi samme tall
    /// for samme filter. Går denne i stå, har de to kodestiene glidd fra hverandre.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetLocationCountAsync_StemmerMedGetLocationsAsync(bool filtrert)
    {
        var filter = filtrert
            ? new LocationSearchFilterDto { TaxonGroupIds = new[] { TestObservationTaxonGroupOneId } }
            : new LocationSearchFilterDto
            {
                TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId }
            };

        var lokasjoner = await _repository.GetLocationsAsync(filter);
        var antall = await _repository.GetLocationCountAsync(filter);

        antall.Count.Should().Be(lokasjoner.Count);
        antall.Truncated.Should().BeFalse();
    }

    /// <summary>
    /// MaxResults gjelder lokasjonssøket, ikke antallet. Antallet har sitt eget tak
    /// (MaxLocationResults) og skal fortsette å telle alle treff selv om kalleren
    /// ber om få lokasjoner.
    /// </summary>
    [Fact]
    public async Task GetLocationCountAsync_IgnorererMaxResults()
    {
        var filter = new LocationSearchFilterDto
        {
            TaxonGroupIds = new[] { TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId },
            MaxResults = 2
        };

        var antall = await _repository.GetLocationCountAsync(filter);

        antall.Count.Should().Be(3);
        antall.Truncated.Should().BeFalse();
    }

    [Fact]
    public async Task GetTaxonsAsync_ExactMatch_ReturnsTaxon()
    {
        var result = (await _repository.GetTaxonsAsync("repo-eksakt-art", 20)).ToList();

        result.Should().ContainSingle();
        result[0].Id.Should().Be(TestTaxonExactId);
    }

    [Fact]
    public async Task GetTaxonsAsync_StartsWithMatch_ReturnsTaxon()
    {
        var result = (await _repository.GetTaxonsAsync("repo-start", 20)).ToList();

        result.Select(taxon => taxon.Id).Should().Contain(TestTaxonStartsId);
    }

    [Fact]
    public async Task GetTaxonsAsync_ContainsMatch_ReturnsTaxon()
    {
        var result = (await _repository.GetTaxonsAsync("inni", 20)).ToList();

        result.Select(taxon => taxon.Id).Should().Contain(TestTaxonContainsId);
    }

    [Fact]
    public async Task GetTaxonsAsync_ExcludesDeletedTaxons()
    {
        var result = await _repository.GetTaxonsAsync("repo-slettet-art", 20);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTaxonsAsync_ExcludesTaxaWithNoObservationsAndNotExistsInCountry()
    {
        var result = await _repository.GetTaxonsAsync("repo-uten-observasjon", 20);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTaxonsAsync_RespectsMaxCount()
    {
        var result = (await _repository.GetTaxonsAsync("repo", 2)).ToList();

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAreaCountsAsync_MixedRankTaxonIds_ExecutesTranslatedQuery()
    {
        // Regresjon: blanding av orden-rang (direkte kolonnefilter) og et taxon som
        // faller tilbake til ObservationTaxonHierarchy ga en OR-lambda med null-sjekk
        // på en captured IQueryable, som EF ikke kunne oversette til SQL.
        const int orderTaxonId = 980001;
        const int phylumTaxonId = 980002;

        var hierarchy = new ConfigurableTaxonHierarchyService(new Dictionary<int, int>
        {
            [orderTaxonId] = 11,  // Orden
            [phylumTaxonId] = 3,  // Rekke (Phylum)
        });
        var repository = new SearchRepository(
            _context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), hierarchy, new StubCadastralUnitService(), new StubCustomAreaService());

        var act = () => repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            TaxonIds = [orderTaxonId, phylumTaxonId]
        });

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task GetAreaCountsAsync_TaxonAboveOrder_CountsObservationWithoutOrder()
    {
        // En observasjon som bare er bestemt til rekke, har ingen orden. Fylleskriptet gir
        // den rekken som OrderTaxonId, og filteret på rekken skal da treffe den — ikke gi
        // et stille tomt resultat.
        const int phylumTaxonId = 980002;
        const int areaEntityId = 980010;
        var areaFid = $"980010";

        var hierarchy = new ConfigurableTaxonHierarchyService(new Dictionary<int, int>
        {
            [phylumTaxonId] = 3,  // Rekke (Phylum)
        });
        var repository = new SearchRepository(
            _context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), hierarchy, new StubCadastralUnitService(), new StubCustomAreaService());

        // Seed: område på zoomnivå 2 + indeks- og hierarkirad. AreaCounts-spørringen
        // berører kun indeks- og hierarkitabellen, så ingen Observation-rad trengs —
        // og vi unngår å forurense de delte lokasjonsantallene.
        const int syntheticObservationId = 980500;
        await RemoveSyntheticRowsAsync(syntheticObservationId, areaFid);

        _context.Set<Area>().Add(new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = areaFid,
            Name = "Ancestry test kommune",
            AreaTypeId = TestAreaTypeMunicipalityId,
            ZoomLevel = 2,
            ParentFid = "repo-parent",
            SyncDateTime = DateTime.UtcNow,
            ObservationCount = 0,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
        });
        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = syntheticObservationId,
            EntityTypeId = TestAreaTypeMunicipalityId,
            EntityId = areaEntityId,
            TaxonGroupId = TestObservationTaxonGroupOneId,
            BasisOfRecordId = TestBasisOfRecordOneId,
            RegistrationStatusId = 0,
        });
        _context.Set<ObservationTaxonHierarchy>().Add(new ObservationTaxonHierarchy
        {
            ObservationId = syntheticObservationId,
            PhylumTaxonId = phylumTaxonId,
        });
        await _context.SaveChangesAsync();

        await _context.Database.ExecuteSqlRawAsync(ReadInfrastructureScript("FillOrderTaxonIdWithHigherTaxa.sql"));

        (await _context.Set<ObservationEntityIndex>().AsNoTracking()
                .Where(i => i.ObservationId == syntheticObservationId)
                .Select(i => i.OrderTaxonId)
                .SingleAsync())
            .Should().Be(phylumTaxonId, "observasjonen mangler orden, og rekken er nærmeste høyere takson");

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            TaxonIds = [phylumTaxonId]
        });

        var area = result.SingleOrDefault(a => a.Fid == areaFid);
        area.Should().NotBeNull("observasjonen ligger under rekken selv om den mangler orden");
        area!.ObservationCount.Should().Be(1);
    }

    /// <summary>
    /// Mellomnivåer har ingen egen kolonne i ObservationEntityIndex (kun eksakt rang
    /// 11/15/19/22 — se DerivedTableSql). De skal derfor matches via
    /// ObservationTaxonHierarchy, som har en kolonne per rangnivå.
    /// </summary>
    [Theory]
    [InlineData(12, nameof(ObservationTaxonHierarchy.SuborderTaxonId))]
    [InlineData(16, nameof(ObservationTaxonHierarchy.SubfamilyTaxonId))]
    [InlineData(20, nameof(ObservationTaxonHierarchy.SubgenusTaxonId))]
    [InlineData(23, nameof(ObservationTaxonHierarchy.SubspeciesTaxonId))]
    [InlineData(26, nameof(ObservationTaxonHierarchy.NotSetTaxonId))]
    public async Task GetAreaCountsAsync_OffRankTaxon_UsesHierarchyFallback(int rankId, string hierarchyColumn)
    {
        var taxonId = 980100 + rankId;
        var areaEntityId = 980200 + rankId;
        var areaFid = areaEntityId.ToString();

        var hierarchy = new ConfigurableTaxonHierarchyService(new Dictionary<int, int>
        {
            [taxonId] = rankId,
        });
        var repository = new SearchRepository(
            _context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), hierarchy, new StubCadastralUnitService(), new StubCustomAreaService());

        _context.Set<Area>().Add(new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = areaFid,
            Name = $"OffRank {rankId} test kommune",
            AreaTypeId = TestAreaTypeMunicipalityId,
            ZoomLevel = 2,
            ParentFid = "repo-parent",
            SyncDateTime = DateTime.UtcNow,
            ObservationCount = 0,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
        });
        // Kun indeks- og hierarkirad — AreaCounts berører ikke Observation-tabellen,
        // og vi unngår å forurense de delte lokasjonsantallene.
        var syntheticObservationId = 980500 + rankId;
        await RemoveSyntheticRowsAsync(syntheticObservationId, areaFid);

        // Indeksraden har ingen denormalisert rangverdi; hierarkiraden bærer mellomnivået
        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = syntheticObservationId,
            EntityTypeId = TestAreaTypeMunicipalityId,
            EntityId = areaEntityId,
            TaxonGroupId = TestObservationTaxonGroupOneId,
            BasisOfRecordId = TestBasisOfRecordOneId,
            RegistrationStatusId = 0,
        });
        var hierarchyRow = new ObservationTaxonHierarchy { ObservationId = syntheticObservationId };
        typeof(ObservationTaxonHierarchy).GetProperty(hierarchyColumn)!.SetValue(hierarchyRow, taxonId);
        _context.Set<ObservationTaxonHierarchy>().Add(hierarchyRow);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            TaxonIds = [taxonId]
        });

        var area = result.SingleOrDefault(a => a.Fid == areaFid);
        area.Should().NotBeNull($"rang {rankId} matcher via hierarkitabellen");
        area!.ObservationCount.Should().Be(1);
    }

    /// <summary>
    /// Gjør seedingen av syntetiske rader idempotent på tvers av testkjøringer
    /// (databasen deles og tilbakestilles ikke mellom kjøringer).
    /// </summary>
    // -----------------------------------------------------------------------
    // CompleteFilter: filtre som besvares direkte fra ObservationEntityIndex
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetAreaCountsAsync_BehaviorFilter_CountsOnlyMatchingBehavior()
    {
        const int observationId = 981000;
        const string areaFid = "981010";
        const int areaEntityId = 981010;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        SeedArea(areaFid, "Atferd test kommune");
        SeedIndexRow(observationId, areaEntityId, behaviorId: 2);
        await _context.SaveChangesAsync();

        var treff = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { BehaviorIds = [2] });
        var bom = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { BehaviorIds = [3] });

        treff.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        bom.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0);
    }

    [Fact]
    public async Task GetAreaCountsAsync_AlienSpeciesFilter_CountsMaterializedRows()
    {
        const int observationId = 981001;
        const string areaFid = "981011";
        const int areaEntityId = 981011;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        SeedArea(areaFid, "Fremmedart test kommune");
        SeedIndexRow(observationId, areaEntityId, alienSpeciesCategoryId: _testAlienCategoryId);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(
            2,
            new LocationSearchFilterDto { CategoryIds = [_testAlienCategoryId] });

        result.Where(area => area.Fid == areaFid).Sum(area => area.ObservationCount).Should().Be(1);
    }

    [Fact]
    public async Task GetAreaCountsAsync_MixedCategoryFilter_CountsOverlappingRowOnce()
    {
        const int observationId = 981002;
        const int secondObservationId = 981003;
        const string areaFid = "981012";
        const int areaEntityId = 981012;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        await RemoveSyntheticRowsAsync(secondObservationId, areaFid);
        SeedArea(areaFid, "Blandet kategori test kommune");
        SeedIndexRow(
            observationId,
            areaEntityId,
            categoryId: TestCategoryOneId,
            alienSpeciesCategoryId: _testAlienCategoryId);
        SeedIndexRow(
            secondObservationId,
            areaEntityId,
            alienSpeciesCategoryId: _testAlienCategoryId);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(
            2,
            new LocationSearchFilterDto
            {
                CategoryIds = [TestCategoryOneId, _testAlienCategoryId]
            });

        result.Where(area => area.Fid == areaFid).Sum(area => area.ObservationCount).Should().Be(2);
    }

    /// <summary>
    /// BehaviorId er tinyint. C# caster unchecked, så (byte)257 blir 1: en
    /// forespørsel med behaviorIds=[257] ville talt atferd 1 på kartet, mens
    /// listevisningen - som sammenligner rå int - korrekt ikke fant noe. Ikke
    /// ufiltrert, men stille forskjovet, som er verre å oppdage.
    /// </summary>
    [Theory]
    [InlineData(257)]
    [InlineData(-1)]
    [InlineData(256)]
    public async Task GetAreaCountsAsync_BehaviorIdOutsideByteRange_ReturnsNoCounts(int behaviorId)
    {
        const string areaFid = "981110";
        const int areaEntityId = 981110;

        var repository = CreateCompleteFilterRepository();

        // En rad per verdi de tre inndataene ville kollapset til med unchecked cast:
        // (byte)257 = 1, (byte)-1 = 255, (byte)256 = 0. Uten en rad å treffe ville
        // testen bestått også med vakten fjernet - den ville målt ingenting.
        foreach (var (observationId, seededBehaviorId) in new[] { (981100, 1), (981101, 255), (981102, 0) })
        {
            await RemoveSyntheticRowsAsync(observationId, areaFid);
            SeedIndexRow(observationId, areaEntityId, behaviorId: (byte)seededBehaviorId);
        }

        SeedArea(areaFid, "Atferd overflow kommune");
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            BehaviorIds = [behaviorId]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0,
            "en atferds-id utenfor tinyint-omraadet har ingen treff og skal aldri kollapse til en gyldig verdi");
    }

    [Fact]
    public async Task GetAreaCountsAsync_CollectionFilter_CountsOnlyMatchingCollection()
    {
        const int observationId = 981200;
        const string areaFid = "981210";
        const int areaEntityId = 981210;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        SeedArea(areaFid, "Samling test kommune");
        SeedIndexRow(observationId, areaEntityId, datasetOrgId: 26435);
        await _context.SaveChangesAsync();

        var treff = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { DatasetOrgIds = [26435] });
        var bom = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { DatasetOrgIds = [26436] });

        treff.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        bom.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0);
    }

    /// <summary>
    /// Institusjonsfilteret gikk tidligere via self-join mot EntityTypeId=101-radene.
    /// Kolonnen erstattet både joinen og radene.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_InstitutionFilter_CountsOnlyMatchingInstitution()
    {
        const int observationId = 981300;
        const string areaFid = "981310";
        const int areaEntityId = 981310;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        SeedArea(areaFid, "Institusjon test kommune");
        SeedIndexRow(observationId, areaEntityId, institutionOrgId: 2046);
        await _context.SaveChangesAsync();

        var treff = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { OrganizationIds = [2046] });
        var bom = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { OrganizationIds = [2047] });

        treff.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        bom.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0);
    }

    /// <summary>
    /// Flere valgte institusjoner er ETT filter med OR internt: velger man to, skal
    /// begge telle med.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_MultipleInstitutions_CountsAllOfThem()
    {
        const int firstObservationId = 981400;
        const int secondObservationId = 981401;
        const string areaFid = "981410";
        const int areaEntityId = 981410;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(firstObservationId, areaFid);
        await RemoveSyntheticRowsAsync(secondObservationId, areaFid);
        SeedArea(areaFid, "Institusjon OR kommune");
        SeedIndexRow(firstObservationId, areaEntityId, institutionOrgId: 2046);
        SeedIndexRow(secondObservationId, areaEntityId, institutionOrgId: 2047);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            OrganizationIds = [2046, 2047]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(2);
    }

    /// <summary>
    /// Katalognummer er allerede løst opp til ObservationId-er av typeaheaden, så
    /// filteret er et seek på klyngeindeksen.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_ObservationIdsFilter_CountsOnlyThoseObservations()
    {
        const int matchingObservationId = 981500;
        const int otherObservationId = 981501;
        const string areaFid = "981510";
        const int areaEntityId = 981510;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(matchingObservationId, areaFid);
        await RemoveSyntheticRowsAsync(otherObservationId, areaFid);
        SeedArea(areaFid, "Katalognummer test kommune");
        SeedIndexRow(matchingObservationId, areaEntityId);
        SeedIndexRow(otherObservationId, areaEntityId);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            ObservationIds = [matchingObservationId]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
    }

    /// <summary>
    /// Uten underliggende taksa slås observasjonens eget takson opp i Observation,
    /// siden indekstabellen ikke har en kolonne for det.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithoutDescendantTaxa_CountsOnlyObservationsOfThatTaxon()
    {
        const int indexOnlyObservationId = 981800;
        const string areaFid = "981810";
        const int areaEntityId = 981810;

        var observationId = await _context.Set<Observation>()
            .Where(o => o.TaxonId == TestTaxonExactId)
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        var repository = CreateCompleteFilterRepository();

        // observationId er en EKTE seedet observasjon — den er valgt fordi filteret
        // krever en Observation-rad med dette taksonet. Da kan opprydningen bare
        // fjerne radene denne testen selv legger til: RemoveSyntheticRowsAsync ville
        // slettet ALLE indeks- og hierarkiradene dens, og den har rader på
        // _locationOne som lokasjonstestene teller.
        await RemoveSyntheticAreaRowsAsync(observationId, areaEntityId, areaFid);
        await RemoveSyntheticRowsAsync(indexOnlyObservationId, areaFid);
        SeedArea(areaFid, "Uten underliggende taksa kommune");
        SeedIndexRow(observationId, areaEntityId);
        SeedIndexRow(indexOnlyObservationId, areaEntityId);
        await _context.SaveChangesAsync();

        var treff = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            TaxonIds = [TestTaxonExactId],
            IncludeDescendantTaxa = false,
        });
        var bom = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            TaxonIds = [TestTaxonStartsId],
            IncludeDescendantTaxa = false,
        });

        treff.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        bom.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0);
    }

    [Fact]
    public async Task GetAreaCountsAsync_DatasetFilter_CountsObservationsInThatDataset()
    {
        const string areaFid = "981610";
        const int areaEntityId = 981610;

        // ObservationProject har fremmednokler til BADE Observation og Organization,
        // så raden må henge på noe som finnes. Vi låner en observasjon fra
        // testdataene i stedet for å lage en ny - en ny observasjon ville endret
        // lokasjonstellingene som de andre testene i samlingen bygger på.
        var observationId = await _context.Set<Observation>()
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        await RemoveSyntheticDatasetRowsAsync(observationId);
        var projectOrgId = (await CreateDatasetOrganizationsAsync(1))[0];
        SeedArea(areaFid, "Prosjekt test kommune");
        SeedIndexRow(observationId, areaEntityId);
        _context.Set<ObservationProject>().Add(new ObservationProject
        {
            ObservationId = observationId,
            ProjectOrgId = projectOrgId,
        });
        await _context.SaveChangesAsync();

        var treff = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { ProjectOrgIds = [projectOrgId] });
        var bom = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto { ProjectOrgIds = [UnusedDatasetOrgId] });

        treff.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        bom.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(0);
    }

    /// <summary>
    /// 745 066 observasjoner tilhorer mellom to og fem datasett. Derfor er koblingen
    /// en egen tabell, og derfor må filteret være et semi-join: et join ville talt
    /// observasjonen en gang per datasett og blåst opp områdetellingen.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_ObservationInSeveralDatasets_IsCountedOnce()
    {
        const string areaFid = "981710";
        const int areaEntityId = 981710;

        var observationId = await _context.Set<Observation>()
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        await RemoveSyntheticDatasetRowsAsync(observationId);
        var datasetOrgIds = await CreateDatasetOrganizationsAsync(3);
        var projectOrgId = datasetOrgIds[0];
        SeedArea(areaFid, "Flere datasett kommune");
        SeedIndexRow(observationId, areaEntityId);
        _context.Set<ObservationProject>().AddRange(
            datasetOrgIds.Select(id => new ObservationProject
            {
                ObservationId = observationId,
                ProjectOrgId = id,
            }));
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            ProjectOrgIds = [projectOrgId]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
    }

    /// <summary>
    /// Flere valgte datasett er ETT filter med OR internt, som institusjoner.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_MultipleDatasets_CountsAllOfThem()
    {
        const int firstObservationId = 981800;
        const int secondObservationId = 981801;
        const int otherObservationId = 981802;
        const string areaFid = "981810";
        const int areaEntityId = 981810;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(firstObservationId, areaFid);
        await RemoveSyntheticRowsAsync(secondObservationId, areaFid);
        await RemoveSyntheticRowsAsync(otherObservationId, areaFid);
        SeedArea(areaFid, "Datasett OR kommune");
        SeedIndexRow(firstObservationId, areaEntityId, datasetOrgId: 26435);
        SeedIndexRow(secondObservationId, areaEntityId, datasetOrgId: 26436);
        SeedIndexRow(otherObservationId, areaEntityId, datasetOrgId: 26437);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            DatasetOrgIds = [26435, 26436]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(2);
    }

    [Fact]
    public async Task GetAreaCountsAsync_ExcludedDatasets_CountsTheOthersAndThoseWithoutDataset()
    {
        const int excludedObservationId = 981820;
        const int otherObservationId = 981821;
        const int noDatasetObservationId = 981822;
        const string areaFid = "981830";
        const int areaEntityId = 981830;

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(excludedObservationId, areaFid);
        await RemoveSyntheticRowsAsync(otherObservationId, areaFid);
        await RemoveSyntheticRowsAsync(noDatasetObservationId, areaFid);
        SeedArea(areaFid, "Utelatt datasett kommune");
        SeedIndexRow(excludedObservationId, areaEntityId, datasetOrgId: 26435);
        SeedIndexRow(otherObservationId, areaEntityId, datasetOrgId: 26436);
        SeedIndexRow(noDatasetObservationId, areaEntityId);
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            DatasetOrgIds = [26435],
            ExcludeDatasets = true,
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(2);
    }

    /// <summary>
    /// En observasjon i to av de valgte prosjektene skal fortsatt telles én gang.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_ObservationInSeveralSelectedProjects_IsCountedOnce()
    {
        const string areaFid = "981910";
        const int areaEntityId = 981910;

        var observationId = await _context.Set<Observation>()
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(observationId, areaFid);
        await RemoveSyntheticDatasetRowsAsync(observationId);
        var projectOrgIds = await CreateDatasetOrganizationsAsync(3);
        SeedArea(areaFid, "Flere valgte prosjekter kommune");
        SeedIndexRow(observationId, areaEntityId);
        _context.Set<ObservationProject>().AddRange(
            projectOrgIds.Select(id => new ObservationProject
            {
                ObservationId = observationId,
                ProjectOrgId = id,
            }));
        await _context.SaveChangesAsync();

        var result = await repository.GetAreaCountsAsync(2, new LocationSearchFilterDto
        {
            ProjectOrgIds = [projectOrgIds[0], projectOrgIds[1]]
        });

        result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
    }

    // Tagfiltrene leser denormaliserte kolonner på ObservationEntityIndex, ikke
    // koblingstabellen. Testene setter BEGGE: taggen beskriver kilden, kolonnen er
    // det spørringen faktisk filtrerer på. Går de fra hverandre i
    // produksjonskoden — en backfill som ikke dekker alt — er det det disse skal
    // avsløre. Samme mønster som bildetesten i ObservationQueryBuilderTests.

    [Fact]
    public Task GetAreaCountsAsync_ChangedByAnnotationFilter_SplitsOnAnnotatedChangesTag() =>
        AssertAreaCountsSplitOnTagAsync(988000, TagEnum.AnnotatedChanges,
            hasTag => new LocationSearchFilterDto { ChangedByAnnotation = hasTag });

    // Taksongruppen holder kallet på tellingen. Standardvalget alene leser ellers de
    // forhåndsberegnede tallene på Area.
    [Fact]
    public Task GetAreaCountsAsync_HiddenObservationsFilter_SplitsOnBlockedTag() =>
        AssertAreaCountsSplitOnTagAsync(986000, TagEnum.Blocked,
            hasTag => new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId],
                HiddenObservations = hasTag ? HiddenObservationFilter.Only : HiddenObservationFilter.Exclude,
            });

    [Fact]
    public Task GetAreaCountsAsync_SensitiveFilter_SplitsOnSensitiveTag() =>
        AssertAreaCountsSplitOnTagAsync(983000, TagEnum.Sensitive,
            hasTag => new LocationSearchFilterDto { Sensitive = hasTag });

    [Fact]
    public Task GetAreaCountsAsync_UncertainIdentificationFilter_SplitsOnUnsureIdentificationTag() =>
        AssertAreaCountsSplitOnTagAsync(984000, TagEnum.UnsureIdentification,
            hasTag => new LocationSearchFilterDto { UncertainIdentification = hasTag });

    [Fact]
    public Task GetAreaCountsAsync_IntroducedFilter_SplitsOnUnspontaneusTag() =>
        AssertAreaCountsSplitOnTagAsync(985000, TagEnum.Unspontaneus,
            hasTag => new LocationSearchFilterDto { Introduced = hasTag });

    private async Task AssertAreaCountsSplitOnTagAsync(
        int untaggedObservationId, TagEnum tag, Func<bool, LocationSearchFilterDto> filterOnTag)
    {
        var areaEntityId = untaggedObservationId + 10;
        var areaFid = areaEntityId.ToString();
        var tagId = (int)tag;

        // ObservationTags har fremmednøkkel til Observation, så den taggede
        // observasjonen lånes fra testdataene, som i datasettestene over.
        var taggedObservationId = await _context.Set<Observation>()
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        var repository = CreateCompleteFilterRepository();
        await RemoveSyntheticRowsAsync(taggedObservationId, areaFid);
        await RemoveSyntheticRowsAsync(untaggedObservationId, areaFid);
        await RemoveSyntheticTagRowAsync(taggedObservationId, tagId);
        SeedArea(areaFid, $"{tag} test kommune");
        SeedIndexRow(taggedObservationId, areaEntityId,
            changedByAnnotation: tag == TagEnum.AnnotatedChanges,
            hiddenByAnnotation: tag == TagEnum.Blocked,
            sensitive: tag == TagEnum.Sensitive,
            uncertainIdentification: tag == TagEnum.UnsureIdentification,
            introduced: tag == TagEnum.Unspontaneus);
        SeedIndexRow(untaggedObservationId, areaEntityId);
        await AddTagRowAsync(taggedObservationId, tag);

        var withTag = await repository.GetAreaCountsAsync(2, filterOnTag(true));
        var withoutTag = await repository.GetAreaCountsAsync(2, filterOnTag(false));

        withTag.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
        withoutTag.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithCadastralUnit_ReturnsOnlyLocationsInsideIt()
    {
        var repository = CreateRepositoryWithCadastralUnit(_locationTwo.Id);

        var result = await repository.GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
            CadastralUnitIds = [CadastralUnitId],
        });

        result.Should().ContainSingle().Which.Id.Should().Be(_locationTwo.Id);
    }

    [Fact]
    public async Task GetLocationsAsync_WithCadastralUnitAndMunicipality_ReturnsLocationsInEither()
    {
        const int municipalityEntityId = 981910;
        var indexRow = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);

        try
        {
            var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetLocationsAsync(new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                MunicipalityIds = [municipalityEntityId.ToString()],
                CadastralUnitIds = [CadastralUnitId],
            });

            result.Select(l => l.Id).Should().BeEquivalentTo([_locationOne.Id, _locationTwo.Id]);
        }
        finally
        {
            _context.Remove(indexRow);
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Områdene og matrikkelenhetene slås sammen med UNION ALL, så en observasjon i
    /// begge kommer fra begge sider. Den skal likevel telles én gang.
    /// </summary>
    [Fact]
    public async Task GetLocationsAsync_WithObservationInBothCadastralUnitAndMunicipality_CountsItOnce()
    {
        const int municipalityEntityId = 981950;
        var indexRow = await SeedMunicipalityRowAsync(municipalityEntityId, _locationTwo);

        try
        {
            var filter = new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                MunicipalityIds = [municipalityEntityId.ToString()],
                CadastralUnitIds = [CadastralUnitId],
            };
            var repository = CreateRepositoryWithCadastralUnit(_locationTwo.Id);
            var atLocationTwo = await repository.GetLocationsAsync(new LocationSearchFilterDto
            {
                TaxonGroupIds = filter.TaxonGroupIds,
                CadastralUnitIds = [CadastralUnitId],
            });

            var result = await repository.GetLocationsAsync(filter);
            var count = await repository.GetLocationCountAsync(filter);

            result.Should().ContainSingle().Which.ObservationCount.Should().Be(atLocationTwo.Single().ObservationCount);
            count.Count.Should().Be(1);
        }
        finally
        {
            _context.Remove(indexRow);
            await _context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetLocationCountAsync_WithCadastralUnit_CountsOnlyItsLocations()
    {
        var antall = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetLocationCountAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
            CadastralUnitIds = [CadastralUnitId],
        });

        antall.Count.Should().Be(1);
    }

    [Fact]
    public async Task GetObservationsAsync_ExcludedDataset_ReturnsOnlyTheOthers()
    {
        var seeded = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id)
            .Select(o => new { o.Id, o.DatasetOrgId })
            .ToListAsync();

        var result = await CreateCompleteFilterRepository().GetObservationsAsync(new ObservationSearchFilterDto
        {
            ObservationIds = seeded.Select(o => o.Id).ToArray(),
            DatasetOrgIds = [CollectionOne],
            ExcludeDatasets = true,
        });

        var expected = seeded.Where(o => o.DatasetOrgId != CollectionOne).Select(o => o.Id).ToList();
        expected.Should().NotBeEmpty().And.HaveCountLessThan(seeded.Count);
        result.Select(o => o.Id).Should().BeEquivalentTo(expected);
    }

    /// <summary>
    /// Områdestien leser indekstabellen og går utenom Observation-filtrene.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_ExcludedDatasetInArea_ReturnsTheOthersAndThoseWithoutDataset()
    {
        const int areaEntityId = 986120;
        var ids = await _context.Set<Observation>().OrderBy(o => o.Id).Select(o => o.Id).Take(3).ToListAsync();

        _context.Set<ObservationEntityIndex>().AddRange(ids.Zip(new int?[] { 26435, 26436, null }, (id, datasetOrgId) =>
            new ObservationEntityIndex
            {
                ObservationId = id,
                EntityTypeId = (int)ObservationIndexEntityType.Municipality,
                EntityId = areaEntityId,
                TaxonGroupId = TestObservationTaxonGroupOneId,
                BasisOfRecordId = TestBasisOfRecordOneId,
                DatasetOrgId = datasetOrgId,
            }));
        await _context.SaveChangesAsync();
        try
        {
            var result = await CreateCompleteFilterRepository().GetObservationsAsync(new ObservationSearchFilterDto
            {
                MunicipalityIds = [areaEntityId.ToString()],
                DatasetOrgIds = [26435],
                ExcludeDatasets = true,
            });

            result.Select(o => o.Id).Should().BeEquivalentTo([ids[1], ids[2]]);
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityId == areaEntityId)
                .ExecuteDeleteAsync();
        }
    }

    [Theory]
    [InlineData(HiddenObservationFilter.Exclude, false)]
    [InlineData(HiddenObservationFilter.Only, true)]
    [InlineData(HiddenObservationFilter.Include, true)]
    public async Task GetObservationsAsync_HiddenObservation_FollowsFilter(HiddenObservationFilter filter, bool expected)
    {
        var hiddenId = await _context.Set<Observation>().OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();

        await SetHiddenAsync(hiddenId, true);
        try
        {
            var result = await CreateCompleteFilterRepository().GetObservationsAsync(new ObservationSearchFilterDto
            {
                ObservationIds = [hiddenId],
                HiddenObservations = filter,
            });

            result.Any(o => o.Id == hiddenId).Should().Be(expected);
        }
        finally
        {
            await SetHiddenAsync(hiddenId, false);
        }
    }

    /// <summary>
    /// Områdestien leser indekstabellen og går utenom Observation-filtrene. «Kun skjulte»
    /// går motsatt vei, fra Observation, så funnet er merket i begge tabellene, som i ekte data.
    /// </summary>
    [Theory]
    [InlineData(HiddenObservationFilter.Exclude, false)]
    [InlineData(HiddenObservationFilter.Only, true)]
    [InlineData(HiddenObservationFilter.Include, true)]
    public async Task GetObservationsAsync_HiddenObservationInArea_FollowsFilter(HiddenObservationFilter filter, bool expected)
    {
        const int areaEntityId = 986110;
        var hiddenId = await _context.Set<Observation>().OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();
        await SetHiddenAsync(hiddenId, true);

        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = hiddenId,
            EntityTypeId = (int)ObservationIndexEntityType.Municipality,
            EntityId = areaEntityId,
            TaxonGroupId = TestObservationTaxonGroupOneId,
            BasisOfRecordId = TestBasisOfRecordOneId,
            HiddenByAnnotation = true,
        });
        await _context.SaveChangesAsync();
        try
        {
            var result = await CreateCompleteFilterRepository().GetObservationsAsync(new ObservationSearchFilterDto
            {
                MunicipalityIds = [areaEntityId.ToString()],
                HiddenObservations = filter,
            });

            result.Any(o => o.Id == hiddenId).Should().Be(expected);
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityId == areaEntityId)
                .ExecuteDeleteAsync();
            await SetHiddenAsync(hiddenId, false);
        }
    }

    /// <summary>
    /// «Kun skjulte» går utenom grenene per område. Siden skal likevel bare ha skjulte funn
    /// i området, nyeste først.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_OnlyHiddenInSeveralAreas_ReturnsTheHiddenObservationsInThem()
    {
        const int areaOne = 986111;
        const int areaTwo = 986112;
        var ids = await _context.Set<Observation>().OrderBy(o => o.Id).Select(o => o.Id).Take(3).ToListAsync();
        foreach (var id in ids) await SetHiddenAsync(id, true);
        _context.Set<ObservationEntityIndex>().AddRange(
            new ObservationEntityIndex { ObservationId = ids[0], EntityTypeId = (int)ObservationIndexEntityType.Municipality, EntityId = areaOne, HiddenByAnnotation = true },
            new ObservationEntityIndex { ObservationId = ids[1], EntityTypeId = (int)ObservationIndexEntityType.Municipality, EntityId = areaTwo, HiddenByAnnotation = true });
        await _context.SaveChangesAsync();
        try
        {
            var expected = await _context.Set<Observation>()
                .Where(o => o.Id == ids[0] || o.Id == ids[1])
                .OrderByDescending(o => o.DateTimeCollected).ThenByDescending(o => o.Id)
                .Select(o => o.Id)
                .ToListAsync();

            var result = await CreateCompleteFilterRepository().GetObservationsAsync(new ObservationSearchFilterDto
            {
                MunicipalityIds = [areaOne.ToString(), areaTwo.ToString()],
                HiddenObservations = HiddenObservationFilter.Only,
            });

            result.Select(o => o.Id).Should().Equal(expected);
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityId == areaOne || i.EntityId == areaTwo)
                .ExecuteDeleteAsync();
            foreach (var id in ids) await SetHiddenAsync(id, false);
        }
    }

    private Task SetHiddenAsync(int observationId, bool hidden) =>
        _context.Set<Observation>()
            .Where(o => o.Id == observationId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.HiddenByAnnotation, hidden));

    [Fact]
    public async Task GetObservationsAsync_WithCadastralUnit_ReturnsOnlyObservationsAtItsLocations()
    {
        var expected = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationTwo.Id)
            .Select(o => o.Id)
            .ToListAsync();

        var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetObservationsAsync(new ObservationSearchFilterDto
        {
            CadastralUnitIds = [CadastralUnitId],
        });

        result.Select(o => o.Id).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetObservationsAsync_ReturnsEachObservationsPoint()
    {
        var result = await _repository.GetObservationsAsync(new ObservationSearchFilterDto());

        var ids = result.Select(o => o.Id).ToList();
        var expected = await _context.Set<Observation>()
            .AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .Select(o => new { o.Id, Point = new ObservationPointDto(o.Latitude, o.Longitude, o.East, o.North) })
            .ToDictionaryAsync(o => o.Id, o => o.Point);
        result.Should().NotBeEmpty().And.OnlyContain(o => o.Point == expected[o.Id]);
    }

    /// <summary>
    /// Områdestien har ingen gren for matrikkelenheter, så med begge i filteret skal
    /// grenstien (to taksongrupper) ta over og OR-e dem.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_WithCadastralUnitAndMunicipality_ReturnsObservationsInEither()
    {
        const int municipalityEntityId = 981940;
        int[] taxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId];
        var indexRow = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);

        try
        {
            var atLocationTwo = await _context.Set<Observation>()
                .Where(o => o.LocationId == _locationTwo.Id && taxonGroupIds.Contains(o.TaxonGroupId))
                .Select(o => o.Id)
                .ToListAsync();

            var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetObservationsAsync(new ObservationSearchFilterDto
            {
                TaxonGroupIds = taxonGroupIds,
                MunicipalityIds = [municipalityEntityId.ToString()],
                CadastralUnitIds = [CadastralUnitId],
            });

            result.Select(o => o.Id).Should().BeEquivalentTo([indexRow.ObservationId, .. atLocationTwo]);
        }
        finally
        {
            _context.Remove(indexRow);
            await _context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetAreaCountsAsync_WithCadastralUnit_CountsOnlyObservationsAtItsLocations()
    {
        const string areaFid = "981920";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);

        try
        {
            var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetAreaCountsAsync(2, new LocationSearchFilterDto
            {
                CadastralUnitIds = [CadastralUnitId],
            });

            result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(2);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    /// <summary>
    /// Den valgte kommunen telles som uten matrikkelenhet, her det forhåndstalte antallet.
    /// Cellen eiendommen ligger i teller eiendommens observasjoner utenfor kommunen, og
    /// den ene som også er i kommunen telles ikke på nytt.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithCadastralUnitAndMunicipality_AddsCadastralObservationsOutsideTheMunicipality()
    {
        const string municipalityFid = "981930";
        const string propertyAreaFid = "981935";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(propertyAreaFid);
        await RemoveAreaAsync(municipalityFid);
        SeedArea(municipalityFid, "Matrikkelenhet test valgt kommune", observationCount: 7);
        await _context.SaveChangesAsync();
        var inMunicipality = await SeedMunicipalityRowAsync(int.Parse(municipalityFid), _locationTwo);

        try
        {
            var atLocationTwo = await _context.Set<Observation>().CountAsync(o => o.LocationId == _locationTwo.Id);

            var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetAreaCountsAsync(2, new LocationSearchFilterDto
            {
                MunicipalityIds = [municipalityFid],
                CadastralUnitIds = [CadastralUnitId],
            });

            result.Single(a => a.Fid == municipalityFid).ObservationCount.Should().Be(7);
            result.Single(a => a.Fid == propertyAreaFid).ObservationCount.Should().Be(atLocationTwo - 1);
        }
        finally
        {
            _context.Remove(inMunicipality);
            await RemoveAreaAsync(municipalityFid);
            await RemoveAreaAsync(propertyAreaFid);
        }
    }

    [Fact]
    public async Task GetLocationsAsync_WithHistoricalArea_ReturnsOnlyLocationsLinkedToIt()
    {
        var historicalAreaId = await SeedHistoricalAreaAsync("981960", _locationTwo.Id);

        try
        {
            var result = await CreateRepositoryWithCadastralUnit().GetLocationsAsync(new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                HistoricalAreaIds = [historicalAreaId],
            });

            result.Should().ContainSingle().Which.Id.Should().Be(_locationTwo.Id);
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    [Fact]
    public async Task GetLocationsAsync_WithHistoricalAreaAndMunicipality_ReturnsLocationsInEither()
    {
        const int municipalityEntityId = 981962;
        var historicalAreaId = await SeedHistoricalAreaAsync("981961", _locationTwo.Id);
        var indexRow = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);

        try
        {
            var filter = new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                MunicipalityIds = [municipalityEntityId.ToString()],
                HistoricalAreaIds = [historicalAreaId],
            };
            var repository = CreateRepositoryWithCadastralUnit();

            var result = await repository.GetLocationsAsync(filter);
            var count = await repository.GetLocationCountAsync(filter);

            result.Select(l => l.Id).Should().BeEquivalentTo([_locationOne.Id, _locationTwo.Id]);
            count.Count.Should().Be(2);
        }
        finally
        {
            _context.Remove(indexRow);
            await _context.SaveChangesAsync();
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    [Fact]
    public async Task GetObservationsAsync_WithHistoricalArea_ReturnsOnlyObservationsAtItsLocations()
    {
        var historicalAreaId = await SeedHistoricalAreaAsync("981963", _locationTwo.Id);

        try
        {
            var expected = await _context.Set<Observation>()
                .Where(o => o.LocationId == _locationTwo.Id)
                .Select(o => o.Id)
                .ToListAsync();

            var result = await CreateRepositoryWithCadastralUnit().GetObservationsAsync(new ObservationSearchFilterDto
            {
                HistoricalAreaIds = [historicalAreaId],
            });

            result.Select(o => o.Id).Should().BeEquivalentTo(expected);
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    /// <summary>
    /// Sidens ID-er hentes i en egen spørring før projeksjonen, så sortering, filtre og
    /// paginering må gi samme side som uten det historiske området.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_WithHistoricalAreaAndPagination_ReturnsTheSortedPage()
    {
        var historicalAreaId = await SeedHistoricalAreaAsync("981970", _locationOne.Id, _locationTwo.Id);

        try
        {
            const int resultsPerPage = 1;
            var expected = await _context.Set<Observation>()
                .Where(o => (o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id)
                            && o.TaxonGroupId == TestObservationTaxonGroupOneId)
                .OrderByDescending(o => o.DateTimeCollected)
                .ThenByDescending(o => o.Id)
                .Skip(resultsPerPage)
                .Take(resultsPerPage * new PaginationOptions().LookaheadMultiplier)
                .Select(o => o.Id)
                .ToListAsync();

            var result = await CreateRepositoryWithCadastralUnit().GetObservationsAsync(new ObservationSearchFilterDto
            {
                HistoricalAreaIds = [historicalAreaId],
                TaxonGroupIds = [TestObservationTaxonGroupOneId],
                PageNumber = 2,
                ResultsPerPage = resultsPerPage,
            });

            expected.Should().HaveCount(2);
            result.Select(o => o.Id).Should().Equal(expected);
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    /// <summary>
    /// Matrikkelenheten og det historiske området OR-es i samme predikat, og SQL Server
    /// skal kunne oversette begge delene sammen.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_WithHistoricalAreaAndCadastralUnit_ReturnsObservationsInEither()
    {
        var historicalAreaId = await SeedHistoricalAreaAsync("981964", _locationOne.Id);

        try
        {
            var expected = await _context.Set<Observation>()
                .Where(o => o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id)
                .Select(o => o.Id)
                .ToListAsync();

            var result = await CreateRepositoryWithCadastralUnit(_locationTwo.Id).GetObservationsAsync(new ObservationSearchFilterDto
            {
                HistoricalAreaIds = [historicalAreaId],
                CadastralUnitIds = [CadastralUnitId],
            });

            result.Select(o => o.Id).Should().BeEquivalentTo(expected);
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    /// <summary>
    /// Som for matrikkelenheter: den valgte kommunen telles som uten det historiske
    /// området, og det historiske områdets observasjoner utenfor kommunen legges til.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithHistoricalAreaAndMunicipality_AddsHistoricalObservationsOutsideTheMunicipality()
    {
        const string municipalityFid = "981966";
        const string historicalCellFid = "981967";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(historicalCellFid);
        await RemoveAreaAsync(municipalityFid);
        SeedArea(municipalityFid, "Historisk område test valgt kommune", observationCount: 7);
        await _context.SaveChangesAsync();
        var inMunicipality = await SeedMunicipalityRowAsync(int.Parse(municipalityFid), _locationTwo);
        var historicalAreaId = await SeedHistoricalAreaAsync("981965", _locationTwo.Id);

        try
        {
            var atLocationTwo = await _context.Set<Observation>().CountAsync(o => o.LocationId == _locationTwo.Id);

            var result = await CreateRepositoryWithCadastralUnit().GetAreaCountsAsync(2, new LocationSearchFilterDto
            {
                MunicipalityIds = [municipalityFid],
                HistoricalAreaIds = [historicalAreaId],
            });

            result.Single(a => a.Fid == municipalityFid).ObservationCount.Should().Be(7);
            result.Single(a => a.Fid == historicalCellFid).ObservationCount.Should().Be(atLocationTwo - 1);
        }
        finally
        {
            _context.Remove(inMunicipality);
            await RemoveAreaAsync(municipalityFid);
            await RemoveAreaAsync(historicalCellFid);
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    /// <summary>
    /// Det historiske området og eiendommen deler lokasjon 1. Mot indekstabellen slås de
    /// sammen på observasjons-ID, så observasjonene der skal bare telles én gang.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithOverlappingHistoricalAreaAndCadastralUnit_CountsEachObservationOnce()
    {
        const string areaFid = "981969";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);
        var historicalAreaId = await SeedHistoricalAreaAsync("981968", _locationOne.Id);

        try
        {
            var atBoth = await _context.Set<Observation>()
                .CountAsync(o => o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id);
            var filter = new LocationSearchFilterDto
            {
                HistoricalAreaIds = [historicalAreaId],
                CadastralUnitIds = [CadastralUnitId],
            };
            var repository = CreateRepositoryWithCadastralUnit(_locationOne.Id, _locationTwo.Id);

            var counts = await repository.GetAreaCountsAsync(2, filter);
            var locations = await repository.GetLocationCountAsync(filter);

            counts.Single(a => a.Fid == areaFid).ObservationCount.Should().Be(atBoth);
            locations.Count.Should().Be(2);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    private Task<int> SeedHistoricalAreaAsync(string areaFid, params int[] locationIds) =>
        HistoricalAreaSeed.AddAsync(_context, areaFid, locationIds);

    private Task RemoveHistoricalAreaAsync(int areaId) => HistoricalAreaSeed.RemoveAsync(_context, areaId);

    [Fact]
    public async Task GetLocationsAsync_WithCustomArea_ReturnsOnlyLocationsInsideIt()
    {
        var result = await CreateRepositoryWithCustomArea(_locationTwo.Id).GetLocationsAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
            CustomAreaWkt = CustomAreaWkt,
        });

        result.Should().ContainSingle().Which.Id.Should().Be(_locationTwo.Id);
    }

    /// <summary>
    /// Det egendefinerte området AND-es med kommunen: lokasjon 1 er i kommunen, men ikke
    /// i området.
    /// </summary>
    [Fact]
    public async Task GetLocationsAsync_WithCustomAreaAndMunicipality_ReturnsLocationsInBoth()
    {
        const int municipalityEntityId = 981960;
        var rowAtOne = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);
        var rowAtTwo = await SeedMunicipalityRowAsync(municipalityEntityId, _locationTwo);

        try
        {
            var filter = new LocationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                MunicipalityIds = [municipalityEntityId.ToString()],
                CustomAreaWkt = CustomAreaWkt,
            };
            var repository = CreateRepositoryWithCustomArea(_locationTwo.Id);

            var result = await repository.GetLocationsAsync(filter);
            var count = await repository.GetLocationCountAsync(filter);

            result.Should().ContainSingle().Which.Id.Should().Be(_locationTwo.Id);
            count.Count.Should().Be(1);
        }
        finally
        {
            _context.RemoveRange(rowAtOne, rowAtTwo);
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Matrikkelenheten OR-es med kommunen, og det egendefinerte området AND-es med begge.
    /// Uten området ville lokasjon 1 (kommunen) og 2 (eiendommen) kommet med.
    /// </summary>
    [Fact]
    public async Task GetLocationsAsync_WithCustomAreaCadastralUnitAndMunicipality_ReturnsOnlyLocationsInTheCustomArea()
    {
        const int municipalityEntityId = 981965;
        var indexRow = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);

        try
        {
            var result = await CreateRepository(cadastralLocationIds: [_locationTwo.Id], customAreaLocationIds: [_locationTwo.Id])
                .GetLocationsAsync(new LocationSearchFilterDto
                {
                    TaxonGroupIds = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId],
                    MunicipalityIds = [municipalityEntityId.ToString()],
                    CadastralUnitIds = [CadastralUnitId],
                    CustomAreaWkt = CustomAreaWkt,
                });

            result.Should().ContainSingle().Which.Id.Should().Be(_locationTwo.Id);
        }
        finally
        {
            _context.Remove(indexRow);
            await _context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetLocationsAsync_WithCustomAreaWithoutLocations_ReturnsNothing()
    {
        var result = await CreateRepositoryWithCustomArea().GetLocationsAsync(new LocationSearchFilterDto
        {
            CustomAreaWkt = CustomAreaWkt,
        });

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetObservationsAsync_WithCustomArea_ReturnsOnlyObservationsAtItsLocations()
    {
        var expected = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationTwo.Id)
            .Select(o => o.Id)
            .ToListAsync();

        var result = await CreateRepositoryWithCustomArea(_locationTwo.Id).GetObservationsAsync(new ObservationSearchFilterDto
        {
            CustomAreaWkt = CustomAreaWkt,
        });

        result.Select(o => o.Id).Should().BeEquivalentTo(expected);
    }

    /// <summary>
    /// Med en kommune i filteret går listevisningen via områdestien, én gren per område.
    /// Området må AND-es inn i grenen.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_WithCustomAreaAndMunicipality_ReturnsObservationsInBoth()
    {
        const int municipalityEntityId = 981970;
        var rowAtOne = await SeedMunicipalityRowAsync(municipalityEntityId, _locationOne);
        var rowAtTwo = await SeedMunicipalityRowAsync(municipalityEntityId, _locationTwo);

        try
        {
            var result = await CreateRepositoryWithCustomArea(_locationTwo.Id).GetObservationsAsync(new ObservationSearchFilterDto
            {
                MunicipalityIds = [municipalityEntityId.ToString()],
                CustomAreaWkt = CustomAreaWkt,
            });

            result.Select(o => o.Id).Should().BeEquivalentTo([rowAtTwo.ObservationId]);
        }
        finally
        {
            _context.RemoveRange(rowAtOne, rowAtTwo);
            await _context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetAreaCountsAsync_WithCustomArea_CountsOnlyObservationsAtItsLocations()
    {
        const string areaFid = "981975";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);

        try
        {
            var atLocationTwo = await _context.Set<Observation>().CountAsync(o => o.LocationId == _locationTwo.Id);

            var result = await CreateRepositoryWithCustomArea(_locationTwo.Id).GetAreaCountsAsync(2, new LocationSearchFilterDto
            {
                CustomAreaWkt = CustomAreaWkt,
            });

            result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(atLocationTwo);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    /// <summary>
    /// Matrikkelenheten dekker begge lokasjonene, området bare den ene. Uten AND ville
    /// cellen telt observasjonene på begge.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithCustomAreaAndCadastralUnit_CountsOnlyObservationsInBoth()
    {
        const string areaFid = "981980";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);

        try
        {
            var atLocationTwo = await _context.Set<Observation>().CountAsync(o => o.LocationId == _locationTwo.Id);

            var result = await CreateRepository(cadastralLocationIds: [_locationOne.Id, _locationTwo.Id], customAreaLocationIds: [_locationTwo.Id])
                .GetAreaCountsAsync(2, new LocationSearchFilterDto
                {
                    CadastralUnitIds = [CadastralUnitId],
                    CustomAreaWkt = CustomAreaWkt,
                });

            result.Where(a => a.Fid == areaFid).Sum(a => a.ObservationCount).Should().Be(atLocationTwo);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    /// <summary>
    /// Listevisningen leser et egendefinert område fra indekstabellen, og bare lokasjonene uten
    /// områderader fra Observation. Siden skal bli nøyaktig den samme som når alle lokasjonene
    /// hentes fra Observation.
    /// </summary>
    [Theory]
    [InlineData(1, 50, false)]
    [InlineData(1, 2, false)]
    [InlineData(2, 2, false)]
    [InlineData(1, 50, true)]
    public async Task GetObservationsAsync_WithCustomAreaReadFromTheIndex_ReturnsTheSamePage(int pageNumber, int resultsPerPage, bool withTaxonGroup)
    {
        const int areaEntityId = 981990;
        await SeedMunicipalityRowsAsync(areaEntityId, _locationOne);
        await SeedMunicipalityRowsAsync(areaEntityId, _locationTwo);

        try
        {
            int[] locationIds = [_locationOne.Id, _locationTwo.Id, _locationThree.Id];
            var filter = new ObservationSearchFilterDto
            {
                CustomAreaWkt = CustomAreaWkt,
                PageNumber = pageNumber,
                ResultsPerPage = resultsPerPage,
                TaxonGroupIds = withTaxonGroup ? [TestObservationTaxonGroupOneId] : null,
            };

            var fromObservation = await CreateRepository(cadastralLocationIds: null, customAreaLocationIds: locationIds).GetObservationsAsync(filter);
            var fromIndex = await new SearchRepository(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                    new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
                    new StubCustomAreaService(new() { [CustomAreaWkt] = locationIds }, locationIdsWithAreas: [_locationOne.Id, _locationTwo.Id]))
                .GetObservationsAsync(filter);

            fromObservation.Should().NotBeEmpty();
            fromIndex.Select(o => o.Id).Should().Equal(fromObservation.Select(o => o.Id));
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityTypeId == (int)ObservationIndexEntityType.Municipality && i.EntityId == areaEntityId)
                .ExecuteDeleteAsync();
        }
    }

    /// <summary>
    /// Et egendefinert område delt i en kommune helt innenfor og en kant skal gi samme
    /// lokasjoner, antall og side som når alle polygonets lokasjoner sendes som liste. Kanten
    /// leses fra indekstabellen, bortsett fra lokasjonen uten områderader.
    /// </summary>
    [Fact]
    public async Task GetLocationsAsync_WithCustomAreaSplitIntoAreasAndEdge_ReturnsTheSameAsTheLocationList()
    {
        const int insideMunicipality = 981995;
        const int straddlingMunicipality = 981996;
        await SeedMunicipalityRowsAsync(insideMunicipality, _locationOne);
        await SeedMunicipalityRowsAsync(straddlingMunicipality, _locationTwo);

        try
        {
            int[] locationIds = [_locationOne.Id, _locationTwo.Id, _locationThree.Id];
            var municipality = (int)Artskart3.Core.Domain.Enums.AreaType.Municipality;
            var split = new CustomAreaSplit([(municipality, insideMunicipality.ToString())], [_locationTwo.Id, _locationThree.Id]);
            var plain = CreateRepository(cadastralLocationIds: null, customAreaLocationIds: locationIds);
            var splitRepository = new SearchRepository(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
                new StubCustomAreaService(
                    new() { [CustomAreaWkt] = locationIds },
                    splitsByWkt: new() { [CustomAreaWkt] = split },
                    locationIdsWithAreas: [_locationOne.Id, _locationTwo.Id]));
            var locationFilter = new LocationSearchFilterDto { CustomAreaWkt = CustomAreaWkt };

            var expectedLocations = await plain.GetLocationsAsync(locationFilter);
            var expectedCount = await plain.GetLocationCountAsync(locationFilter);

            expectedLocations.Should().NotBeEmpty();
            (await splitRepository.GetLocationsAsync(locationFilter))
                .Select(l => (l.Id, l.ObservationCount)).Should().BeEquivalentTo(expectedLocations.Select(l => (l.Id, l.ObservationCount)));
            (await splitRepository.GetLocationCountAsync(locationFilter)).Count.Should().Be(expectedCount.Count);
            foreach (var (page, size) in new[] { (1, 50), (1, 2), (2, 2) })
            {
                var listFilter = new ObservationSearchFilterDto { CustomAreaWkt = CustomAreaWkt, PageNumber = page, ResultsPerPage = size };
                (await splitRepository.GetObservationsAsync(listFilter)).Select(o => o.Id)
                    .Should().Equal((await plain.GetObservationsAsync(listFilter)).Select(o => o.Id), $"side {page} med {size} per side");
            }
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityTypeId == (int)ObservationIndexEntityType.Municipality
                            && (i.EntityId == insideMunicipality || i.EntityId == straddlingMunicipality))
                .ExecuteDeleteAsync();
        }
    }

    /// <summary>
    /// Over taket for grenene leser listen alt i én spørring mot indekstabellen. Kantlokasjonen uten
    /// områderader har ingen rader der, og skal komme med likevel, som i grenformen.
    /// </summary>
    [Fact]
    public async Task GetObservationsAsync_WithSplitCustomAreaOverTheBranchCap_IncludesEdgeLocationsWithoutAreas()
    {
        const int insideMunicipality = 981997;
        await SeedMunicipalityRowsAsync(insideMunicipality, _locationOne);
        // Lokasjon 3 skal være uten områder, og da har den ingen rader i indekstabellen.
        var rowsAtThree = await _context.Set<ObservationEntityIndex>().AsNoTracking()
            .Where(i => i.LocationId == _locationThree.Id).ToListAsync();
        await _context.Set<ObservationEntityIndex>().Where(i => i.LocationId == _locationThree.Id).ExecuteDeleteAsync();

        try
        {
            int[] locationIds = [_locationOne.Id, _locationTwo.Id, _locationThree.Id];
            var municipality = (int)Artskart3.Core.Domain.Enums.AreaType.Municipality;
            // 64 kommuner uten rader i tillegg, så grenene blir flere enn taket.
            var inside = Enumerable.Range(982600, 64).Select(id => (municipality, id.ToString()))
                .Prepend((municipality, insideMunicipality.ToString()))
                .ToList();
            var split = new CustomAreaSplit(inside, [_locationTwo.Id, _locationThree.Id]);
            var plain = CreateRepository(cadastralLocationIds: null, customAreaLocationIds: locationIds);
            var splitRepository = new SearchRepository(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
                new StubCustomAreaService(
                    new() { [CustomAreaWkt] = locationIds },
                    splitsByWkt: new() { [CustomAreaWkt] = split },
                    locationIdsWithAreas: [_locationOne.Id, _locationTwo.Id]));
            var filter = new ObservationSearchFilterDto { CustomAreaWkt = CustomAreaWkt, PageNumber = 1, ResultsPerPage = 50 };

            var expected = (await plain.GetObservationsAsync(filter)).Select(o => o.Id).ToList();

            expected.Should().Contain(await _context.Set<Observation>().Where(o => o.LocationId == _locationThree.Id).Select(o => o.Id).ToListAsync());
            (await splitRepository.GetObservationsAsync(filter)).Select(o => o.Id).Should().Equal(expected);
        }
        finally
        {
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.EntityTypeId == (int)ObservationIndexEntityType.Municipality && i.EntityId == insideMunicipality)
                .ExecuteDeleteAsync();
            _context.ChangeTracker.Clear();
            _context.Set<ObservationEntityIndex>().AddRange(rowsAtThree);
            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// IX_OEI_Columnstore kan mangle eller være deaktivert, f.eks. under vedlikehold.
    /// Tellingen som ellers tvinges til columnstore,
    /// skal da gå uten hintet i stedet for å feile.
    /// </summary>
    [Fact]
    public async Task GetAreaCountsAsync_WithPeriodWithoutTheColumnstore_CountsWithoutTheHint()
    {
        const string areaFid = "981986";
        const string otherAreaFid = "981987";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);
        // Med to områder snevrer valget inn listen, og bare da brukes hintet.
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(otherAreaFid);
        var filter = new LocationSearchFilterDto { MunicipalityIds = [areaFid], Period = new PeriodDto { From = 1900, To = 2100 } };
        var hasIndex = await _context.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.indexes WHERE name = 'IX_OEI_Columnstore'")
            .SingleAsync() > 0;

        try
        {
            if (hasIndex)
                await _context.Database.ExecuteSqlRawAsync("ALTER INDEX IX_OEI_Columnstore ON dbo.ObservationEntityIndex DISABLE");

            // Hintet legges på av QueryHintInterceptor, som API-et registrerer og testkonteksten ikke har.
            await using var withHints = new ArtskartDbContext(new DbContextOptionsBuilder<ArtskartDbContext>()
                .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .AddInterceptors(new QueryHintInterceptor())
                .Options);
            var repository = new SearchRepository(withHints, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());
            var counting = () => repository.GetAreaCountsAsync(2, filter);

            await counting.Should().NotThrowAsync();
        }
        finally
        {
            if (hasIndex)
                await _context.Database.ExecuteSqlRawAsync("ALTER INDEX IX_OEI_Columnstore ON dbo.ObservationEntityIndex REBUILD");
            await RemoveAreaAsync(areaFid);
            await RemoveAreaAsync(otherAreaFid);
        }
    }

    /// <summary>
    /// Fasett-tallene skal bare telle funn i det egendefinerte området, både når polygonets
    /// lokasjoner sendes som liste og når det er delt i en kommune og en kant.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AggregateFacetCountsAsync_WithCustomArea_CountsOnlyObservationsInsideIt(bool isSplit)
    {
        const int insideMunicipality = 961990;
        const int outsideMunicipality = 961991;
        await RemoveIndexRowsAsync(insideMunicipality, outsideMunicipality);
        await SeedMunicipalityRowsAsync(insideMunicipality, _locationOne);
        await SeedMunicipalityRowsAsync(outsideMunicipality, _locationTwo);
        await SeedMunicipalityRowsAsync(outsideMunicipality, _locationThree);

        try
        {
            // Lokasjon 3 ligger utenfor polygonet.
            int[] locationIds = [_locationOne.Id, _locationTwo.Id];
            var split = new CustomAreaSplit(
                [((int)Artskart3.Core.Domain.Enums.AreaType.Municipality, insideMunicipality.ToString())], [_locationTwo.Id]);
            var repository = CreateRepositoryWithSplit(locationIds, isSplit ? split : null);
            var filter = new ObservationSearchFilterDto { CustomAreaWkt = CustomAreaWkt };
            var expected = await CountByTaxonGroupAsync(o => locationIds.Contains(o.LocationId!.Value));

            var resolved = await repository.ResolveFacetFilterAsync(filter);
            var mask = FilterMask.Select(filter);
            var counts = await repository.AggregateFacetCountsAsync(
                resolved, FacetCountCacheDimensions.FindDimension("taxonGroup")!, mask);
            var total = await repository.AggregateFacetTotalAsync(resolved, mask);

            expected.Should().NotBeEmpty();
            (resolved.CustomAreaLocationIds == null).Should().Be(isSplit);
            counts.Should().Equal(expected);
            total.Should().Be(expected.Values.Sum());
        }
        finally
        {
            await RemoveIndexRowsAsync(insideMunicipality, outsideMunicipality);
        }
    }

    [Fact]
    public async Task AggregateFacetCountsAsync_WithHistoricalArea_CountsOnlyObservationsAtItsLocations()
    {
        const int municipality = 961993;
        await RemoveIndexRowsAsync(municipality);
        await SeedMunicipalityRowsAsync(municipality, _locationOne);
        await SeedMunicipalityRowsAsync(municipality, _locationTwo);
        var historicalAreaId = await SeedHistoricalAreaAsync("961992", _locationTwo.Id);

        try
        {
            var filter = new ObservationSearchFilterDto { HistoricalAreaIds = [historicalAreaId] };
            var expected = await CountByTaxonGroupAsync(o => o.LocationId == _locationTwo.Id);

            var counts = await _repository.AggregateFacetCountsAsync(
                await _repository.ResolveFacetFilterAsync(filter),
                FacetCountCacheDimensions.FindDimension("taxonGroup")!,
                FilterMask.Select(filter));

            expected.Should().NotBeEmpty();
            counts.Should().Equal(expected);
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
            await RemoveIndexRowsAsync(municipality);
        }
    }

    [Fact]
    public async Task GetAreaFacetCountsAsync_WithCustomArea_IgnoresSelectedAreasButNotThePolygon()
    {
        const string areaFid = "961994";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);

        try
        {
            var atLocationTwo = await _context.Set<Observation>().CountAsync(o => o.LocationId == _locationTwo.Id);

            var counts = await CreateRepositoryWithCustomArea(_locationTwo.Id).GetAreaFacetCountsAsync(
                new ObservationSearchFilterDto { CustomAreaWkt = CustomAreaWkt, MunicipalityIds = ["961995"] });

            counts.GetValueOrDefault(areaFid).Should().Be(atLocationTwo);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    /// <summary>
    /// Eiendommen er et områdevalg og skal ikke begrense områdetallene, men skal fortsatt
    /// begrense de andre gruppene.
    /// </summary>
    [Fact]
    public async Task GetAreaFacetCountsAsync_WithCadastralUnit_IgnoresIt()
    {
        const string areaFid = "962020";
        await SeedAreaWithObservationsAtLocationsOneAndTwoAsync(areaFid);

        try
        {
            int[] groups = [TestObservationTaxonGroupOneId, TestObservationTaxonGroupTwoId];
            var atBoth = await _context.Set<Observation>().CountAsync(o =>
                (o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id) && groups.Contains(o.TaxonGroupId));
            var expectedGroups = await CountByTaxonGroupAsync(o => o.LocationId == _locationTwo.Id);
            var repository = CreateRepositoryWithCadastralUnit(_locationTwo.Id);
            var filter = new ObservationSearchFilterDto { TaxonGroupIds = groups, CadastralUnitIds = [CadastralUnitId] };

            var areas = await repository.GetAreaFacetCountsAsync(filter);
            var taxonGroups = await repository.AggregateFacetCountsAsync(
                await repository.ResolveFacetFilterAsync(filter),
                FacetCountCacheDimensions.FindDimension("taxonGroup")!,
                FilterMask.Select(filter));

            atBoth.Should().BeGreaterThan(expectedGroups.Values.Sum());
            areas.GetValueOrDefault(areaFid).Should().Be(atBoth);
            taxonGroups.Should().Equal(expectedGroups);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    [Theory]
    [InlineData(HiddenObservationFilter.Exclude, 1)]
    [InlineData(HiddenObservationFilter.Only, 2)]
    [InlineData(HiddenObservationFilter.Include, 3)]
    public async Task GetAreaFacetCountsAsync_FollowsTheHiddenObservationFilter(
        HiddenObservationFilter hiddenObservations, int expected)
    {
        const string areaFid = "962010";
        const int areaEntityId = 962010;
        await RemoveAreaAsync(areaFid);

        try
        {
            SeedArea(areaFid, "Fasett skjulte funn");
            SeedIndexRow(962000, areaEntityId);
            SeedIndexRow(962001, areaEntityId, hiddenByAnnotation: true);
            SeedIndexRow(962002, areaEntityId, hiddenByAnnotation: true);
            await _context.SaveChangesAsync();

            var counts = await _repository.GetAreaFacetCountsAsync(new ObservationSearchFilterDto
            {
                TaxonGroupIds = [TestObservationTaxonGroupOneId],
                HiddenObservations = hiddenObservations,
            });

            counts.GetValueOrDefault(areaFid).Should().Be(expected);
        }
        finally
        {
            await RemoveAreaAsync(areaFid);
        }
    }

    /// <summary>
    /// Polygonet dekker én hel kommune og kanten av en annen i samme fylke. Fylket skal få
    /// kommunen pluss kanten, ikke totalen for hele fylket. Det gjelder også når totalene
    /// kommer fra områdebufferen.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAreaFacetCountsAsync_WithSplitCustomArea_DoesNotCountTheWholeCounty(bool withAreaCache)
    {
        const string countyFid = "96";
        const string insideFid = "961996";
        const string straddlingFid = "961997";
        const string unrelatedFid = "951998";
        string[] fids = [countyFid, insideFid, straddlingFid, unrelatedFid];

        async Task CleanUpAsync()
        {
            _context.ChangeTracker.Clear();
            await RemoveIndexRowsAsync([.. fids.Select(int.Parse)]);
            await _context.Set<Area>().Where(a => fids.Contains(a.Fid)).ExecuteDeleteAsync();
        }

        await CleanUpAsync();

        try
        {
            SeedArea(insideFid, "Fasett kommune innenfor", observationCount: 7);
            SeedArea(straddlingFid, "Fasett kommune på kanten", observationCount: 500);
            SeedArea(unrelatedFid, "Fasett kommune utenfor", observationCount: 300);
            foreach (var municipality in _context.Set<Area>().Local.Where(a => a.Fid is insideFid or straddlingFid))
                municipality.ParentFid = countyFid;

            var county = CreateArea("Fasett fylke", TestAreaTypeCountyId, observationCount: 1000, zoomLevel: 1);
            county.Fid = countyFid;
            _context.Set<Area>().Add(county);

            var edgeObservations = await _context.Set<Observation>()
                .Where(o => o.LocationId == _locationTwo.Id).ToListAsync();
            foreach (var (areaType, fid) in new[] { (TestAreaTypeCountyId, countyFid), (TestAreaTypeMunicipalityId, straddlingFid) })
            {
                _context.Set<ObservationEntityIndex>().AddRange(edgeObservations.Select(o => new ObservationEntityIndex
                {
                    ObservationId = o.Id,
                    EntityTypeId = areaType,
                    EntityId = int.Parse(fid),
                    TaxonGroupId = o.TaxonGroupId,
                    BasisOfRecordId = o.BasisOfRecordId,
                    RegistrationStatusId = o.RegistrationStatusId,
                    LocationId = o.LocationId,
                }));
            }
            await _context.SaveChangesAsync();

            var split = new CustomAreaSplit(
                [((int)Artskart3.Core.Domain.Enums.AreaType.Municipality, insideFid)], [_locationTwo.Id]);

            // Andre tall enn på områdene, så testen viser at de kommer fra bufferen.
            var areaCache = withAreaCache
                ? new FixedAreaCountCache(new()
                {
                    [(TestAreaTypeCountyId, int.Parse(countyFid))] = 900,
                    [(TestAreaTypeMunicipalityId, int.Parse(insideFid))] = 5,
                })
                : null;
            var insideCount = withAreaCache ? 5 : 7;

            var counts = await CreateRepositoryWithSplit([_locationTwo.Id], split, areaCache)
                .GetAreaFacetCountsAsync(new ObservationSearchFilterDto { CustomAreaWkt = CustomAreaWkt });

            edgeObservations.Should().NotBeEmpty();
            counts.GetValueOrDefault(countyFid).Should().Be(insideCount + edgeObservations.Count);
            counts.GetValueOrDefault(insideFid).Should().Be(insideCount);
            counts.GetValueOrDefault(straddlingFid).Should().Be(edgeObservations.Count);
            counts.Should().NotContainKey(unrelatedFid);
        }
        finally
        {
            await CleanUpAsync();
        }
    }

    /// <summary>
    /// Polygonet dekker et helt fylke, et havområde og én kommune i et annet fylke, pluss en
    /// kant. Med et attributtfilter telles funnene. Uten brukes totalene på områdene.
    /// Havområdet er med på begge zoomnivåene og skal bare telles én gang.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAreaFacetCountsAsync_WithSplitCustomArea_CountsCountiesAndOceanAreasOnce(bool withAttributeFilter)
    {
        const int municipalityType = (int)ObservationIndexEntityType.Municipality;
        const int countyType = (int)ObservationIndexEntityType.County;
        const int oceanType = (int)ObservationIndexEntityType.OceanArea;
        const string partCounty = "94";
        const string insideMunicipality = "941001";
        const string edgeMunicipality = "941002";
        const string wholeCounty = "93";
        const string wholeCountyMunicipality = "931001";
        const string oceanArea = "940011";
        const int taxonGroup = 964100;
        const int otherTaxonGroup = 964101;
        const int edgeLocation = 964501;
        const int otherLocation = 964502;
        string[] fids = [partCounty, insideMunicipality, edgeMunicipality, wholeCounty, wholeCountyMunicipality, oceanArea];

        async Task CleanUpAsync()
        {
            _context.ChangeTracker.Clear();
            await _context.Set<ObservationEntityIndex>()
                .Where(i => i.TaxonGroupId == taxonGroup || i.TaxonGroupId == otherTaxonGroup).ExecuteDeleteAsync();
            await _context.Set<Area>().Where(a => fids.Contains(a.Fid)).ExecuteDeleteAsync();
        }

        void AddArea(int areaType, string fid, int observationCount, string parentFid = "repo-parent")
        {
            var area = CreateArea($"Fasett oppdelt {fid}", areaType, observationCount, zoomLevel: areaType == municipalityType ? 2 : 1);
            area.Fid = fid;
            area.ParentFid = parentFid;
            _context.Set<Area>().Add(area);
        }

        void AddObservation(int id, int group, int locationId, params (int AreaType, string Fid)[] areas) =>
            _context.Set<ObservationEntityIndex>().AddRange(areas.Select(a => new ObservationEntityIndex
            {
                ObservationId = id,
                EntityTypeId = a.AreaType,
                EntityId = int.Parse(a.Fid),
                TaxonGroupId = group,
                BasisOfRecordId = TestBasisOfRecordOneId,
                RegistrationStatusId = (byte)RegistrationStatus.Found,
                LocationId = locationId,
            }));

        await CleanUpAsync();

        try
        {
            AddArea(countyType, partCounty, 1000);
            AddArea(municipalityType, insideMunicipality, 7, partCounty);
            AddArea(municipalityType, edgeMunicipality, 500, partCounty);
            AddArea(countyType, wholeCounty, 30);
            AddArea(municipalityType, wholeCountyMunicipality, 25, wholeCounty);
            AddArea(oceanType, oceanArea, 20);

            AddObservation(964401, taxonGroup, otherLocation, (countyType, partCounty), (municipalityType, insideMunicipality));
            AddObservation(964402, taxonGroup, edgeLocation, (countyType, partCounty), (municipalityType, edgeMunicipality));
            // Samme kommune som kanten, men utenfor polygonet.
            AddObservation(964403, taxonGroup, otherLocation, (countyType, partCounty), (municipalityType, edgeMunicipality));
            AddObservation(964404, taxonGroup, otherLocation, (oceanType, oceanArea));
            AddObservation(964405, taxonGroup, otherLocation, (countyType, wholeCounty), (municipalityType, wholeCountyMunicipality));
            // Innenfor polygonet, men fjernes av attributtfilteret.
            AddObservation(964406, otherTaxonGroup, otherLocation, (countyType, partCounty), (municipalityType, insideMunicipality));
            await _context.SaveChangesAsync();

            var split = new CustomAreaSplit(
                [(municipalityType, insideMunicipality), (countyType, wholeCounty), (oceanType, oceanArea)], [edgeLocation]);

            var counts = await CreateRepositoryWithSplit([edgeLocation], split).GetAreaFacetCountsAsync(new ObservationSearchFilterDto
            {
                CustomAreaWkt = CustomAreaWkt,
                TaxonGroupIds = withAttributeFilter ? [taxonGroup] : null,
            });

            var expected = withAttributeFilter
                ? new Dictionary<string, int>
                {
                    [partCounty] = 2,
                    [insideMunicipality] = 1,
                    [edgeMunicipality] = 1,
                    [wholeCounty] = 1,
                    [wholeCountyMunicipality] = 1,
                    [oceanArea] = 1,
                }
                : new Dictionary<string, int>
                {
                    [partCounty] = 7 + 1,
                    [insideMunicipality] = 7,
                    [edgeMunicipality] = 1,
                    [wholeCounty] = 30,
                    [wholeCountyMunicipality] = 25,
                    [oceanArea] = 20,
                };
            counts.Where(c => fids.Contains(c.Key)).Should().BeEquivalentTo(expected);
        }
        finally
        {
            await CleanUpAsync();
        }
    }

    /// <summary>
    /// Hintet legges på av QueryHintInterceptor, som testkonteksten ellers ikke har. Testen
    /// viser at SQL Server godtar spørringene med RECOMPILE.
    /// </summary>
    [Fact]
    public async Task AggregateFacetCountsAsync_WithCustomAreaAndAttributeFilter_RunsWithRecompile()
    {
        var recorder = new CommandRecorder();
        await using var withHints = new ArtskartDbContext(new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .AddInterceptors(new QueryHintInterceptor(), recorder)
            .Options);
        var repository = new SearchRepository(withHints, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
            new StubCustomAreaService(new() { [CustomAreaWkt] = [_locationOne.Id] }));
        var filter = new ObservationSearchFilterDto
        {
            CustomAreaWkt = CustomAreaWkt,
            TaxonGroupIds = [TestObservationTaxonGroupOneId],
        };
        var resolved = await repository.ResolveFacetFilterAsync(filter);
        var mask = FilterMask.Select(filter);
        recorder.Commands.Clear();

        await repository.AggregateFacetCountsAsync(resolved, FacetCountCacheDimensions.FindDimension("category")!, mask);
        await repository.AggregateFacetTotalAsync(resolved, mask);

        recorder.Commands.Should().HaveCount(2).And.OnlyContain(sql => sql.Contains("OPTION (RECOMPILE)"));
    }

    /// <summary>
    /// Den samlede tellingen skal gi nøyaktig de samme tallene som én spørring per tall,
    /// med den ekte kjøreren og hintene på.
    /// </summary>
    [Fact]
    public async Task FacetAggregationRunner_GivesTheSameCountsAsSeparateQueries()
    {
        const int firstMunicipality = 961994;
        const int secondMunicipality = 961995;
        await RemoveIndexRowsAsync(firstMunicipality, secondMunicipality);

        // Lokasjon 1 har to områderader, så funnene der må ikke telles to ganger.
        await SeedMunicipalityRowsAsync(firstMunicipality, _locationOne);
        await SeedMunicipalityRowsAsync(secondMunicipality, _locationOne);
        await SeedMunicipalityRowsAsync(secondMunicipality, _locationTwo);

        try
        {
            // Hver observasjon får sine egne verdier, men de samme i alle radene sine. Filteret
            // under velger bare disse radene: de andre deles med resten av testene.
            int[] municipalities = [firstMunicipality, secondMunicipality];
            string[] municipalityIds = [firstMunicipality.ToString(), secondMunicipality.ToString()];
            var rows = _context.Set<ObservationEntityIndex>().Where(x =>
                x.EntityTypeId == (int)ObservationIndexEntityType.Municipality && municipalities.Contains(x.EntityId));
            await rows.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.CategoryId, x => x.ObservationId % 5 == 0 ? null : (int?)(x.ObservationId % 2 + 1))
                .SetProperty(x => x.BehaviorId, x => x.ObservationId % 3 == 0 ? null : (byte?)(x.ObservationId % 2 + 1))
                .SetProperty(x => x.InstitutionOrgId, x => x.ObservationId % 4 == 0 ? null : (int?)(x.ObservationId % 2 + 1))
                .SetProperty(x => x.HasMediaFiles, x => x.ObservationId % 2 == 0)
                .SetProperty(x => x.Sensitive, x => x.ObservationId % 3 == 0)
                .SetProperty(x => x.ChangedByAnnotation, x => x.ObservationId % 4 == 1));

            var observations = await rows.Select(x => x.ObservationId).Distinct().CountAsync();
            var variants = await rows
                .Select(x => new
                {
                    x.ObservationId, x.TaxonGroupId, x.CategoryId, x.BehaviorId, x.BasisOfRecordId, x.InstitutionOrgId,
                    x.RegistrationStatusId, x.HasMediaFiles, x.Sensitive, x.ChangedByAnnotation,
                    x.UncertainIdentification, x.Introduced, x.HiddenByAnnotation,
                })
                .Distinct()
                .CountAsync();
            (await rows.CountAsync()).Should().BeGreaterThan(observations, "noen funn må ha flere rader");
            variants.Should().Be(observations, "den samlede tellingen forutsetter like verdier i alle radene til et funn");

            var recorder = new CommandRecorder();
            var options = new DbContextOptionsBuilder<ArtskartDbContext>()
                .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .AddInterceptors(new QueryHintInterceptor(), recorder)
                .Options;
            var facetOptions = Options.Create(new FacetCountOptions());
            var runner = new FacetAggregationRunner(
                options, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
                new StubCustomAreaService([]), new FacetQueryLimiter(facetOptions), facetOptions);

            // Antall spørringer: den samlede, pluss én for hver telling med et annet filter.
            (ObservationSearchFilterDto Filter, int Queries)[] cases =
            [
                (new() { MunicipalityIds = municipalityIds }, 1),
                (new() { MunicipalityIds = municipalityIds, TaxonGroupIds = [TestObservationTaxonGroupOneId] }, 2),
                (new() { MunicipalityIds = municipalityIds, BehaviorIds = [1], WithImages = true }, 3),
                (new() { MunicipalityIds = municipalityIds, HiddenObservations = HiddenObservationFilter.Include }, 2),
            ];

            foreach (var (filter, queries) in cases)
            {
                var mask = FilterMask.Select(filter);
                var resolved = await _repository.ResolveFacetFilterAsync(filter);
                var totals = FacetCountCacheDimensions.MaskFacets
                    .SelectMany(f => f.CountsFalse ? new[] { (f, true), (f, false) } : [(f, true)])
                    .Select(x => FacetCountCacheDimensions.SelectMask(x.f, x.Item2, filter))
                    .ToList();
                recorder.Commands.Clear();

                var actual = await runner.AggregateAsync(resolved, FacetCountCacheDimensions.All, totals, mask);

                recorder.Commands.Should().HaveCount(queries);
                recorder.Commands.Should().ContainSingle(sql => sql.Contains("OPTION (RECOMPILE, MAX_GRANT_PERCENT = 50)"));

                for (var n = 0; n < FacetCountCacheDimensions.All.Count; n++)
                {
                    var facet = FacetCountCacheDimensions.All[n];
                    actual.Dimensions[n].Should().BeEquivalentTo(
                        await _repository.AggregateFacetCountsAsync(resolved, facet, mask), facet.Key);
                }

                for (var n = 0; n < totals.Count; n++)
                    actual.Totals[n].Should().Be(await _repository.AggregateFacetTotalAsync(resolved, totals[n]));

                actual.Dimensions[0].Should().NotBeEmpty();
            }

            // Bare feltene som trengs, skal være med i spørringen.
            var simple = new ObservationSearchFilterDto { MunicipalityIds = municipalityIds };
            recorder.Commands.Clear();
            await runner.AggregateAsync(
                await _repository.ResolveFacetFilterAsync(simple),
                [FacetCountCacheDimensions.FindDimension("behavior")!, FacetCountCacheDimensions.FindDimension("institution")!],
                [], FilterMask.Select(simple));
            recorder.Commands.Should().ContainSingle()
                .Which.Should().Contain("BehaviorId").And.Contain("InstitutionOrgId")
                .And.NotContain("CategoryId").And.NotContain("HasMediaFiles");
        }
        finally
        {
            await RemoveIndexRowsAsync(firstMunicipality, secondMunicipality);
        }
    }

    /// <summary>
    /// Med historiske områder og egendefinerte områder blir grunnspørringen en lokasjonsliste,
    /// og den samlede grupperingen legges oppå den. Lokasjonslisten er så liten at det
    /// egendefinerte området går som JSON, ikke via den lagrede listen.
    /// </summary>
    [Fact]
    public async Task FacetAggregationRunner_WithLocationList_GivesTheSameCountsAsSeparateQueries()
    {
        int[] locationIds = [_locationOne.Id, _locationTwo.Id];
        var historicalAreaId = await SeedHistoricalAreaAsync("981994", locationIds);

        try
        {
            // Radene lokasjonslisten leser, av alle områdetyper.
            var rows = _context.Set<ObservationEntityIndex>().Where(x =>
                x.LocationId != null && locationIds.Contains(x.LocationId.Value));
            var observations = await rows.Select(x => x.ObservationId).Distinct().CountAsync();
            var variants = await rows
                .Select(x => new
                {
                    x.ObservationId, x.TaxonGroupId, x.CategoryId, x.BehaviorId, x.BasisOfRecordId, x.InstitutionOrgId,
                    x.RegistrationStatusId, x.HasMediaFiles, x.Sensitive, x.ChangedByAnnotation,
                    x.UncertainIdentification, x.Introduced, x.HiddenByAnnotation,
                })
                .Distinct()
                .CountAsync();
            observations.Should().BeGreaterThan(0);
            variants.Should().Be(observations, "den samlede tellingen forutsetter like verdier i alle radene til et funn");

            var recorder = new CommandRecorder();
            var options = new DbContextOptionsBuilder<ArtskartDbContext>()
                .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .AddInterceptors(new QueryHintInterceptor(), recorder)
                .Options;
            var facetOptions = Options.Create(new FacetCountOptions());
            var runner = new FacetAggregationRunner(
                options, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
                new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
                new StubCustomAreaService([]), new FacetQueryLimiter(facetOptions), facetOptions);
            var repository = CreateRepositoryWithSplit(locationIds, split: null);

            ObservationSearchFilterDto[] filters =
            [
                new() { HistoricalAreaIds = [historicalAreaId] },
                new() { CustomAreaWkt = CustomAreaWkt },
            ];

            foreach (var filter in filters)
            {
                var mask = FilterMask.Select(filter);
                var resolved = await repository.ResolveFacetFilterAsync(filter);
                var totals = FacetCountCacheDimensions.MaskFacets
                    .SelectMany(f => f.CountsFalse ? new[] { (f, true), (f, false) } : [(f, true)])
                    .Select(x => FacetCountCacheDimensions.SelectMask(x.f, x.Item2, filter))
                    .ToList();
                recorder.Commands.Clear();

                var actual = await runner.AggregateAsync(resolved, FacetCountCacheDimensions.All, totals, mask);

                recorder.Commands.Should().ContainSingle(sql => sql.Contains("MAX_GRANT_PERCENT = 50"));

                for (var n = 0; n < FacetCountCacheDimensions.All.Count; n++)
                {
                    var facet = FacetCountCacheDimensions.All[n];
                    actual.Dimensions[n].Should().BeEquivalentTo(
                        await repository.AggregateFacetCountsAsync(resolved, facet, mask), facet.Key);
                }

                for (var n = 0; n < totals.Count; n++)
                    actual.Totals[n].Should().Be(await repository.AggregateFacetTotalAsync(resolved, totals[n]));

                actual.Dimensions[0].Should().NotBeEmpty();
            }
        }
        finally
        {
            await RemoveHistoricalAreaAsync(historicalAreaId);
        }
    }

    private SearchRepository CreateRepositoryWithSplit(
        int[] locationIds, CustomAreaSplit? split, IAreaCountCacheService? areaCache = null) =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
            new StubCustomAreaService(
                new() { [CustomAreaWkt] = locationIds },
                splitsByWkt: split == null ? null : new() { [CustomAreaWkt] = split }),
            areaCache);

    /// <summary>
    /// Tar vare på SQL-en som sendes. Registreres etter QueryHintInterceptor, så hintene er med.
    /// </summary>
    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Områdebuffer som alltid svarer med de samme totalene.</summary>
    private sealed class FixedAreaCountCache(Dictionary<(int EntityTypeId, int EntityId), int> counts) : IAreaCountCacheService
    {
        public Task<Dictionary<(int EntityTypeId, int EntityId), int>?> TryGetCountsAsync(
            LocationSearchFilterDto filter, List<Area> areas, bool areasAreNarrowed, CancellationToken cancellationToken = default) =>
            Task.FromResult<Dictionary<(int EntityTypeId, int EntityId), int>?>(counts);
    }

    private Task<Dictionary<int, int>> CountByTaxonGroupAsync(
        System.Linq.Expressions.Expression<Func<Observation, bool>> predicate) =>
        _context.Set<Observation>()
            .Where(predicate)
            .Where(o => !o.HiddenByAnnotation)
            .GroupBy(o => o.TaxonGroupId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

    private async Task RemoveIndexRowsAsync(params int[] entityIds) =>
        await _context.Set<ObservationEntityIndex>()
            .Where(i => entityIds.Contains(i.EntityId)
                        && (i.EntityTypeId == (int)ObservationIndexEntityType.Municipality
                            || i.EntityTypeId == TestAreaTypeMunicipalityId
                            || i.EntityTypeId == TestAreaTypeCountyId))
            .ExecuteDeleteAsync();

    /// <summary>
    /// En kommunerad for hver observasjon på lokasjonen, med kolonnene listevisningen sorterer og filtrerer på.
    /// </summary>
    private async Task SeedMunicipalityRowsAsync(int municipalityEntityId, Location location)
    {
        var observations = await _context.Set<Observation>().Where(o => o.LocationId == location.Id).ToListAsync();
        _context.Set<ObservationEntityIndex>().AddRange(observations.Select(o => new ObservationEntityIndex
        {
            ObservationId = o.Id,
            EntityTypeId = (int)ObservationIndexEntityType.Municipality,
            EntityId = municipalityEntityId,
            TaxonGroupId = o.TaxonGroupId,
            BasisOfRecordId = o.BasisOfRecordId,
            RegistrationStatusId = o.RegistrationStatusId,
            LocationId = o.LocationId,
            DateTimeCollected = o.DateTimeCollected,
        }));
        await _context.SaveChangesAsync();
    }

    private const string CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))";

    private SearchRepository CreateRepositoryWithCustomArea(params int[] locationIds) =>
        CreateRepository(cadastralLocationIds: null, customAreaLocationIds: locationIds);

    private SearchRepository CreateRepository(int[]? cadastralLocationIds, int[]? customAreaLocationIds) =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(),
            new StubCadastralUnitService(cadastralLocationIds == null ? null : new() { [CadastralUnitId] = cadastralLocationIds }),
            new StubCustomAreaService(customAreaLocationIds == null ? null : new() { [CustomAreaWkt] = customAreaLocationIds }));

    private SearchRepository CreateRepositoryWithCadastralUnit(params int[] locationIds) =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(),
            new StubCadastralUnitService(new() { [CadastralUnitId] = locationIds }), new StubCustomAreaService());

    /// <summary>
    /// Et eget område med en indeksrad for hver observasjon på lokasjon 1 og 2. De seedede
    /// indeksradene til observasjonene røres ikke, siden lokasjonstestene leser dem.
    /// </summary>
    private async Task SeedAreaWithObservationsAtLocationsOneAndTwoAsync(string areaFid)
    {
        await RemoveAreaAsync(areaFid);

        var observations = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationOne.Id || o.LocationId == _locationTwo.Id)
            .ToListAsync();

        SeedArea(areaFid, $"Matrikkelenhet test kommune {areaFid}");
        _context.Set<ObservationEntityIndex>().AddRange(observations.Select(o => new ObservationEntityIndex
        {
            ObservationId = o.Id,
            EntityTypeId = TestAreaTypeMunicipalityId,
            EntityId = int.Parse(areaFid),
            TaxonGroupId = o.TaxonGroupId,
            BasisOfRecordId = o.BasisOfRecordId,
            RegistrationStatusId = o.RegistrationStatusId,
            LocationId = o.LocationId,
        }));
        await _context.SaveChangesAsync();
    }

    private async Task RemoveAreaAsync(string areaFid)
    {
        var areaEntityId = int.Parse(areaFid);
        _context.Set<ObservationEntityIndex>().RemoveRange(_context.Set<ObservationEntityIndex>()
            .Where(i => i.EntityTypeId == TestAreaTypeMunicipalityId && i.EntityId == areaEntityId));
        _context.Set<Area>().RemoveRange(_context.Set<Area>().Where(a => a.Fid == areaFid));
        await _context.SaveChangesAsync();
    }

    private async Task<ObservationEntityIndex> SeedMunicipalityRowAsync(int municipalityEntityId, Location location)
    {
        var observationId = await _context.Set<Observation>()
            .Where(o => o.LocationId == location.Id)
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .FirstAsync();

        var indexRow = new ObservationEntityIndex
        {
            ObservationId = observationId,
            EntityTypeId = (int)ObservationIndexEntityType.Municipality,
            EntityId = municipalityEntityId,
            TaxonGroupId = TestObservationTaxonGroupOneId,
            BasisOfRecordId = TestBasisOfRecordOneId,
            RegistrationStatusId = (byte)RegistrationStatus.Found,
            LocationId = location.Id,
        };
        _context.Set<ObservationEntityIndex>().Add(indexRow);
        await _context.SaveChangesAsync();
        return indexRow;
    }

    private DbSet<Dictionary<string, object>> ObservationTags() =>
        _context.Set<Dictionary<string, object>>("ObservationTag");

    private async Task AddTagRowAsync(int observationId, TagEnum tag)
    {
        var tagId = (int)tag;
        if (!await _context.Set<Tag>().AnyAsync(t => t.Id == tagId))
            _context.Set<Tag>().Add(new Tag { Id = tagId, Name = tag.ToString() });
        ObservationTags().Add(new Dictionary<string, object>
        {
            ["ObservationId"] = observationId,
            ["TagId"] = tagId,
        });
        await _context.SaveChangesAsync();
        await OppdaterRegistreringsstatusAsync(observationId);
    }

    private async Task RemoveSyntheticTagRowAsync(int observationId, int tagId)
    {
        ObservationTags().RemoveRange(ObservationTags()
            .Where(ot => (int)ot["ObservationId"] == observationId && (int)ot["TagId"] == tagId));
        await _context.SaveChangesAsync();
        await OppdaterRegistreringsstatusAsync(observationId);
    }

    /// <summary>
    /// Holder den denormaliserte kolonnen i takt med taggene, slik importen gjør
    /// (DerivedTableSql): ikke gjenfunnet slår ikke funnet, og uten
    /// noen av dem er svaret funnet.
    ///
    /// Lokasjonssøket leser RegistrationStatusId fra indekstabellen og ikke fra
    /// ObservationTag — kolonnen finnes nettopp for å slippe joinen — så en test
    /// som bare legger på en tagg ville ellers ikke sett noen endring.
    ///
    /// Bare indeksraden oppdateres, som i seksjon C. Observation.RegistrationStatusId
    /// vedlikeholdes ikke derfra.
    /// </summary>
    private async Task OppdaterRegistreringsstatusAsync(int observationId)
    {
        var tagIds = await ObservationTags()
            .Where(ot => (int)ot["ObservationId"] == observationId)
            .Select(ot => (int)ot["TagId"])
            .ToListAsync();

        var status = tagIds.Contains((int)TagEnum.NotRecovered) ? (byte)RegistrationStatus.NotRecovered
            : tagIds.Contains((int)TagEnum.Absent) ? (byte)RegistrationStatus.Absent
            : (byte)RegistrationStatus.Found;

        var indexRows = await _context.Set<ObservationEntityIndex>()
            .Where(idx => idx.ObservationId == observationId)
            .ToListAsync();

        foreach (var row in indexRows)
            row.RegistrationStatusId = status;

        await _context.SaveChangesAsync();
    }

    private SearchRepository CreateCompleteFilterRepository() =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

    private void SeedArea(string areaFid, string name, int observationCount = 0) =>
        _context.Set<Area>().Add(new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = areaFid,
            Name = name,
            AreaTypeId = TestAreaTypeMunicipalityId,
            ZoomLevel = 2,
            ParentFid = "repo-parent",
            SyncDateTime = DateTime.UtcNow,
            ObservationCount = observationCount,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
        });

    private void SeedIndexRow(
        int observationId,
        int areaEntityId,
        int? categoryId = null,
        int? alienSpeciesCategoryId = null,
        int? institutionOrgId = null,
        int? datasetOrgId = null,
        byte? behaviorId = null,
        bool changedByAnnotation = false,
        bool hiddenByAnnotation = false,
        bool sensitive = false,
        bool uncertainIdentification = false,
        bool introduced = false) =>
        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = observationId,
            EntityTypeId = TestAreaTypeMunicipalityId,
            EntityId = areaEntityId,
            TaxonGroupId = TestObservationTaxonGroupOneId,
            CategoryId = categoryId,
            AlienSpeciesCategoryId = alienSpeciesCategoryId,
            BasisOfRecordId = TestBasisOfRecordOneId,
            RegistrationStatusId = 0,
            InstitutionOrgId = institutionOrgId,
            DatasetOrgId = datasetOrgId,
            BehaviorId = behaviorId,
            ChangedByAnnotation = changedByAnnotation,
            HiddenByAnnotation = hiddenByAnnotation,
            Sensitive = sensitive,
            UncertainIdentification = uncertainIdentification,
            Introduced = introduced,
        });

    /// <summary>
    /// ProjectOrgId peker på Organization, som igjen peker på OrganizationType.
    /// Testdataene inneholder ingen av delene, så begge må opprettes.
    ///
    /// Id-ene settes IKKE eksplisitt: Organization.Id er en identity-kolonne, og et
    /// eksplisitt id-innslag avvises med IDENTITY_INSERT OFF. Vi lar databasen
    /// tildele dem og leser dem tilbake.
    /// </summary>
    private async Task<List<int>> CreateDatasetOrganizationsAsync(int count)
    {
        const string testTypeName = "Datasett (integrasjonstest)";

        var organizationType = await _context.Set<OrganizationType>()
            .FirstOrDefaultAsync(t => t.Name == testTypeName);

        if (organizationType is null)
        {
            organizationType = new OrganizationType
            {
                Name = testTypeName,
                Description = "Syntetisk organisasjonstype for integrasjonstester",
            };
            _context.Set<OrganizationType>().Add(organizationType);
            await _context.SaveChangesAsync();
        }

        var organizations = Enumerable.Range(0, count)
            .Select(i => new Organization
            {
                Name = $"Datasett integrasjonstest {i}",
                OrganizationTypeId = organizationType.Id,
                DateCreated = DateTime.UtcNow,
                DateModified = DateTime.UtcNow,
            })
            .ToList();

        _context.Set<Organization>().AddRange(organizations);
        await _context.SaveChangesAsync();

        return organizations.Select(o => o.Id).ToList();
    }
    private async Task RemoveSyntheticDatasetRowsAsync(int observationId)
    {
        _context.Set<ObservationProject>()
            .RemoveRange(_context.Set<ObservationProject>().Where(d => d.ObservationId == observationId));
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Fjerner bare radene en test selv la på ett syntetisk område, og lar
    /// observasjonens øvrige rader stå.
    ///
    /// Brukes når testen trenger en EKTE seedet observasjon — typisk fordi
    /// filteret krever en Observation-rad med en bestemt egenskap.
    /// <see cref="RemoveSyntheticRowsAsync"/> sletter da for mye: alle
    /// indeksradene OG taksonhierarkiet til en observasjon som resten av klassen
    /// regner med. Seedet bygges én gang og deles av alle testene her, så det
    /// kommer ikke tilbake — lokasjonstellingene faller stille med én.
    /// </summary>
    private async Task RemoveSyntheticAreaRowsAsync(int observationId, int areaEntityId, string areaFid)
    {
        _context.Set<ObservationEntityIndex>()
            .RemoveRange(_context.Set<ObservationEntityIndex>()
                .Where(i => i.ObservationId == observationId && i.EntityId == areaEntityId));
        _context.Set<Area>()
            .RemoveRange(_context.Set<Area>().Where(a => a.Fid == areaFid));
        await _context.SaveChangesAsync();
    }

    private async Task RemoveSyntheticRowsAsync(int observationId, string areaFid)
    {
        _context.Set<ObservationTaxonHierarchy>()
            .RemoveRange(_context.Set<ObservationTaxonHierarchy>().Where(h => h.ObservationId == observationId));
        _context.Set<ObservationEntityIndex>()
            .RemoveRange(_context.Set<ObservationEntityIndex>().Where(i => i.ObservationId == observationId));
        _context.Set<Area>()
            .RemoveRange(_context.Set<Area>().Where(a => a.Fid == areaFid));
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// ITaxonHierarchyService med konfigurerbare rangnivåer. Taxa uten oppføring
    /// håndteres som ukjente. Ingen taxa har etterkommere, så et takson over orden
    /// løses bare til seg selv.
    /// </summary>
    private static string ReadInfrastructureScript(string fileName)
    {
        var ressurs = $"Artskart3.Infrastructure.Scripts.{fileName}";
        using var stream = typeof(SearchRepository).Assembly.GetManifestResourceStream(ressurs)
            ?? throw new InvalidOperationException($"Fant ikke {ressurs}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class ConfigurableTaxonHierarchyService(Dictionary<int, int> ranks)
        : Artskart3.Core.Application.Services.Interfaces.ITaxonHierarchyService
    {
        public int? GetTaxonRankId(int taxonId) => ranks.TryGetValue(taxonId, out var rank) ? rank : null;

        public List<TaxonTreeNodeDto> GetChildren(int? parentTaxonId) => [];

        public List<TaxonAncestryDto> GetAncestries(IEnumerable<int> taxonIds) =>
            taxonIds.Select(id => new TaxonAncestryDto { Id = id, ParentIds = [] }).ToList();

        public List<int> GetDescendantSpeciesIds(int taxonId) => [];

        public List<int> GetTaxonIdsDownToRank(int taxonId, int lowestRankId) =>
            ranks.TryGetValue(taxonId, out var rank) && rank <= lowestRankId ? [taxonId] : [];
    }

    [Fact]
    public async Task GetObservationSummaryAsync_CountsPerLocationTaxonCategoryAndStatus()
    {
        var absentId = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationOne.Id).OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();
        var singleId = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationThree.Id).Select(o => o.Id).SingleAsync();

        await SetRegistrationStatusAsync(absentId, RegistrationStatus.Absent);
        try
        {
            var rows = await _repository.GetObservationSummaryAsync(new ObservationSummaryRequestDto
            {
                LocationIds = [_locationOne.Id, _locationTwo.Id, _locationThree.Id],
            });

            rows.Select(r => (r.LocationId, r.TaxonGroupId, r.CategoryCode, r.RegistrationStatusId, r.Count, r.ObservationId))
                .Should().BeEquivalentTo(new[]
                {
                    (_locationOne.Id, TestObservationTaxonGroupOneId, "NT", (int)RegistrationStatus.Found, 2, (int?)null),
                    (_locationOne.Id, TestObservationTaxonGroupOneId, "NT", (int)RegistrationStatus.Absent, 1, (int?)absentId),
                    (_locationTwo.Id, TestObservationTaxonGroupTwoId, "CR", (int)RegistrationStatus.Found, 2, (int?)null),
                    (_locationThree.Id, TestObservationTaxonGroupOneId, "CR", (int)RegistrationStatus.Found, 1, (int?)singleId),
                });
            rows.Should().AllSatisfy(r =>
            {
                r.TaxonId.Should().Be(TestTaxonExactId);
                r.PreferredPopularName.Should().Be("repo-eksakt-art");
                r.ScientificName.Should().Be("repo-eksakt-art");
                r.CategoryTypeId.Should().Be(TestCategoryTypeId);
            });
            var locationTwoRow = rows.First(r => r.LocationId == _locationTwo.Id);
            locationTwoRow.Locality.Should().Be("Repo lokalitet 2");
            locationTwoRow.CoordinatePrecision.Should().Be(100);
        }
        finally
        {
            await SetRegistrationStatusAsync(absentId, RegistrationStatus.Found);
        }
    }

    [Fact]
    public async Task GetObservationSummaryPageAsync_ReturnsNewestFirst()
    {
        var ids = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationOne.Id).OrderBy(o => o.Id).Select(o => o.Id).ToListAsync();
        await SetDateCollectedAsync(ids[0], new DateTime(2021, 5, 1));
        await SetDateCollectedAsync(ids[2], new DateTime(2023, 1, 1));
        try
        {
            Task<List<ObservationSummaryItemDto>> Page(int skip, int take) =>
                _repository.GetObservationSummaryPageAsync(new ObservationSummaryPageRequestDto
                {
                    LocationIds = [_locationOne.Id],
                    TaxonId = TestTaxonExactId,
                    RegistrationStatusId = (int)RegistrationStatus.Found,
                    Skip = skip,
                    Take = take,
                });

            var firstPage = await Page(0, 25);
            firstPage.Select(o => o.Id).Should().Equal(ids[2], ids[0], ids[1]);
            firstPage[0].DateTimeCollected.Should().Be(new DateTime(2023, 1, 1));
            firstPage[0].LocationId.Should().Be(_locationOne.Id);
            (await Page(1, 1)).Select(o => o.Id).Should().Equal(ids[0]);
        }
        finally
        {
            await SetDateCollectedAsync(ids[0], null);
            await SetDateCollectedAsync(ids[2], null);
        }
    }

    [Fact]
    public async Task GetObservationSummaryPageAsync_KeepsToStatusTaxonGroupAndCategories()
    {
        var uncategorizedId = await _context.Set<Observation>()
            .Where(o => o.LocationId == _locationTwo.Id).OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();
        await SetCategoryAsync(uncategorizedId, null);
        try
        {
            async Task<int> Count(
                RegistrationStatus status = RegistrationStatus.Found, int? taxonGroupId = null, int?[]? categoryIds = null) =>
                (await _repository.GetObservationSummaryPageAsync(new ObservationSummaryPageRequestDto
                {
                    LocationIds = [_locationOne.Id, _locationTwo.Id, _locationThree.Id],
                    TaxonId = TestTaxonExactId,
                    RegistrationStatusId = (int)status,
                    TaxonGroupId = taxonGroupId,
                    CategoryIds = categoryIds,
                    Take = 25,
                })).Count;

            (await Count()).Should().Be(6);
            (await Count(status: RegistrationStatus.Absent)).Should().Be(0);
            (await Count(taxonGroupId: TestObservationTaxonGroupTwoId)).Should().Be(2);
            (await Count(categoryIds: [TestCategoryTwoId])).Should().Be(2);
            (await Count(categoryIds: [null])).Should().Be(1);
            (await Count(categoryIds: [null, TestCategoryTwoId])).Should().Be(3);
        }
        finally
        {
            await SetCategoryAsync(uncategorizedId, TestCategoryTwoId);
        }
    }

    private Task SetRegistrationStatusAsync(int observationId, RegistrationStatus status) =>
        _context.Set<Observation>()
            .Where(o => o.Id == observationId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.RegistrationStatusId, (byte)status));

    private Task SetDateCollectedAsync(int observationId, DateTime? dateTimeCollected) =>
        _context.Set<Observation>()
            .Where(o => o.Id == observationId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.DateTimeCollected, dateTimeCollected));

    private Task SetCategoryAsync(int observationId, int? categoryId) =>
        _context.Set<Observation>()
            .Where(o => o.Id == observationId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CategoryId, categoryId));

    private async Task SeedTestDataAsync()
    {
        if (await _context.Set<TaxonGroup>().AnyAsync(group => group.Id == TestTaxonGroupId))
        {
            _testAlienCategoryId = await _context.Set<Category>()
                .Where(category => category.CategoryType.Name == "Fremmedart" && category.Code == "HI")
                .Select(category => category.Id)
                .SingleAsync();
            _locationOne = await _context.Set<Location>().SingleAsync(location => location.Locality == "Repo lokalitet 1");
            _locationTwo = await _context.Set<Location>().SingleAsync(location => location.Locality == "Repo lokalitet 2");
            _locationThree = await _context.Set<Location>().SingleAsync(location => location.Locality == "Repo lokalitet 3");
            return;
        }

        _context.Set<AreaType>().AddRange(
            new AreaType { Id = TestAreaTypeMunicipalityId, Name = "Kommune", CategoryName = "kommune", IsRequired = false },
            new AreaType { Id = TestAreaTypeCountyId, Name = "Fylke", CategoryName = "fylke", IsRequired = false });

        _context.Set<BasisOfRecord>().AddRange(
            new BasisOfRecord { Id = TestBasisOfRecordOneId, Name = "HumanObservation", Variants = "HumanObservation" },
            new BasisOfRecord { Id = TestBasisOfRecordTwoId, Name = "MachineObservation", Variants = "MachineObservation" });

        _context.Set<CategoryType>().Add(new CategoryType { Id = TestCategoryTypeId, Name = "Rødliste" });
        _context.Set<Category>().AddRange(
            new Category { Id = TestCategoryOneId, Code = "NT", Name = "Nær truet", CategoryTypeId = TestCategoryTypeId },
            new Category { Id = TestCategoryTwoId, Code = "CR", Name = "Kritisk truet", CategoryTypeId = TestCategoryTypeId });
        var alienCategoryType = await _context.Set<CategoryType>()
            .SingleAsync(type => type.Name == "Fremmedart");
        _testAlienCategoryId = await _context.Set<Category>()
            .Where(category => category.CategoryTypeId == alienCategoryType.Id && category.Code == "HI")
            .Select(category => category.Id)
            .SingleAsync();

        _context.Set<TaxonGroup>().Add(new TaxonGroup { Id = TestTaxonGroupId, Name = "Fugl" });
        _context.Set<TaxonRank>().Add(new TaxonRank { Id = TestTaxonRankId, Name = "Art" });

        _context.Set<Taxon>().AddRange(
            CreateTaxon(TestTaxonExactId, TestTaxonNameExactId, "repo-eksakt-art", false, 10, true),
            CreateTaxon(TestTaxonStartsId, TestTaxonNameStartsId, "repo-start-art", false, 10, true),
            CreateTaxon(TestTaxonContainsId, TestTaxonNameContainsId, "art-med-inni-navn", false, 10, true),
            CreateTaxon(TestTaxonDeletedId, TestTaxonNameDeletedId, "repo-slettet-art", true, 10, true),
            CreateTaxon(TestTaxonMissingObservationId, TestTaxonNameMissingObservationId, "repo-uten-observasjon", false, 0, false));

        _context.Set<TaxonName>().AddRange(
            new TaxonName { Id = TestTaxonNameExactId, Accepted = true, ScientificName = "repo-eksakt-art", TaxonId = TestTaxonExactId },
            new TaxonName { Id = TestTaxonNameStartsId, Accepted = true, ScientificName = "repo-start-art", TaxonId = TestTaxonStartsId },
            new TaxonName { Id = TestTaxonNameContainsId, Accepted = true, ScientificName = "art-med-inni-navn", TaxonId = TestTaxonContainsId },
            new TaxonName { Id = TestTaxonNameDeletedId, Accepted = true, ScientificName = "repo-slettet-art", TaxonId = TestTaxonDeletedId },
            new TaxonName { Id = TestTaxonNameMissingObservationId, Accepted = true, ScientificName = "repo-uten-observasjon", TaxonId = TestTaxonMissingObservationId });

        _context.Set<TaxonPopularName>().AddRange(
            new TaxonPopularName { SourceId = 1, Language = "nb", Name = "repo-eksakt-fugl", Preferred = true, TaxonId = TestTaxonExactId },
            new TaxonPopularName { SourceId = 1, Language = "nb", Name = "repo-start-fugl", Preferred = true, TaxonId = TestTaxonStartsId },
            new TaxonPopularName { SourceId = 1, Language = "nb", Name = "fugl-med-inni-navn", Preferred = true, TaxonId = TestTaxonContainsId },
            new TaxonPopularName { SourceId = 1, Language = "nb", Name = "repo-slettet-fugl", Preferred = true, TaxonId = TestTaxonDeletedId },
            new TaxonPopularName { SourceId = 1, Language = "nb", Name = "repo-uten-observasjon-fugl", Preferred = true, TaxonId = TestTaxonMissingObservationId });

        await _context.SaveChangesAsync();

        _context.TaxonAssessments.Add(new TaxonAssessment
        {
            ScientificNameId = TestTaxonNameExactId,
            TaxonId = TestTaxonExactId,
            CategoryTypeId = alienCategoryType.Id,
            CategoryId = _testAlienCategoryId,
            Area = "N",
            ExternalAssessmentId = "repo-alien-assessment",
            Source = Artskart3.Core.Domain.Enums.TaxonAssessmentSource.Current,
            IsEffective = true
        });
        await _context.SaveChangesAsync();

        _locationOne = new Location
        {
            LookupId = "repo-loc-1",
            Latitude = 59.91,
            Longitude = 10.75,
            CoordinatePrecision = 25,
            East = 1000,
            North = 2000,
            Locality = "Repo lokalitet 1",
            TimeStamp = DateTime.UtcNow,
            NodeId = 1,
            Geometry = null
        };
        _locationTwo = new Location
        {
            LookupId = "repo-loc-2",
            Latitude = 60.39,
            Longitude = 5.32,
            CoordinatePrecision = 100,
            East = 1100,
            North = 2100,
            Locality = "Repo lokalitet 2",
            TimeStamp = DateTime.UtcNow,
            NodeId = 1,
            Geometry = null
        };
        _locationThree = new Location
        {
            LookupId = "repo-loc-3",
            Latitude = 63.43,
            Longitude = 10.39,
            CoordinatePrecision = 500,
            East = 1200,
            North = 2200,
            Locality = "Repo lokalitet 3",
            TimeStamp = DateTime.UtcNow,
            NodeId = 1,
            Geometry = null
        };

        _context.Set<Location>().AddRange(_locationOne, _locationTwo, _locationThree);
        await _context.SaveChangesAsync();

        var observations = new[]
        {
            CreateObservation(_locationOne.Id, TestObservationTaxonGroupOneId, TestCategoryOneId, TestBasisOfRecordOneId, CollectionOne, 25, 1),
            CreateObservation(_locationOne.Id, TestObservationTaxonGroupOneId, TestCategoryOneId, TestBasisOfRecordOneId, CollectionOne, 25, 2),
            CreateObservation(_locationOne.Id, TestObservationTaxonGroupOneId, TestCategoryOneId, TestBasisOfRecordOneId, CollectionOne, 25, 3),
            CreateObservation(_locationTwo.Id, TestObservationTaxonGroupTwoId, TestCategoryTwoId, TestBasisOfRecordTwoId, CollectionTwo, 100, 4),
            CreateObservation(_locationTwo.Id, TestObservationTaxonGroupTwoId, TestCategoryTwoId, TestBasisOfRecordTwoId, CollectionTwo, 100, 5),
            CreateObservation(_locationThree.Id, TestObservationTaxonGroupOneId, TestCategoryTwoId, TestBasisOfRecordOneId, CollectionOne, 500, 6),
        };
        _context.Set<Observation>().AddRange(observations);

        _context.Set<Area>().AddRange(
            CreateArea("Repo kommune A", TestAreaTypeMunicipalityId, 10, 10),
            CreateArea("Repo gruppert kommune", TestAreaTypeMunicipalityId, 10, 10),
            CreateArea("Repo gruppert kommune", TestAreaTypeMunicipalityId, 15, 10),
            CreateArea("Repo fylke A", TestAreaTypeCountyId, 20, 7),
            CreateArea("Repo felles område", TestAreaTypeMunicipalityId, 30, 10),
            CreateArea("Repo felles område", TestAreaTypeCountyId, 40, 7));

        await _context.SaveChangesAsync();

        // ObservationEntityIndex fylles som i DerivedTableSql: én rad per
        // observasjon per område, med filterkolonnene kopiert fra observasjonen.
        //
        // Lokasjonssøket grupperer på ObservationEntityIndex.LocationId og rører ikke
        // Observation i det hele tatt — uten radene her returnerer GetLocationsAsync
        // tomt uansett hva som står i Observation. Filterkolonnene må være de samme,
        // ellers filtrerer testene på noe annet enn det de seeder.
        //
        // Legges til etter lagringen fordi Observation.Id er identity-generert.
        _context.Set<ObservationEntityIndex>().AddRange(observations.Select(o => new ObservationEntityIndex
        {
            ObservationId = o.Id,
            EntityTypeId = TestAreaTypeMunicipalityId,
            EntityId = TestLocationsAreaEntityId,
            TaxonGroupId = o.TaxonGroupId,
            CategoryId = o.CategoryId,
            AlienSpeciesCategoryId = _testAlienCategoryId,
            BasisOfRecordId = o.BasisOfRecordId,
            CoordinatePrecisionInMeters = o.CoordinatePrecisionInMeters,
            DateTimeCollected = o.DateTimeCollected,
            // MonthCollected MÅ følge DateTimeCollected. I produksjon er den
            // backfillet og verifisert av migrasjon 20260920125459, og
            // byggeskriptene for tellebufferne nekter å bygge hvis de to spriker:
            // periodedimensjonen bøttes på MONTH(DateTimeCollected), mens
            // filterstiene leser MonthCollected. Et seed som bare satte datoen
            // ville derfor stoppe CountCacheScriptIntegrationTests.
            MonthCollected = (byte?)o.DateTimeCollected?.Month,
            RegistrationStatusId = o.RegistrationStatusId,
            HasMediaFiles = o.HasMediaFiles,
            BehaviorId = o.BehaviorId,
            DatasetOrgId = o.DatasetOrgId,
            LocationId = o.LocationId,
        }));

        await _context.SaveChangesAsync();
    }

    private static Taxon CreateTaxon(int id, int validScientificNameId, string validScientificName, bool isDeleted, int cumulativeObservationCount, bool existsInCountry)
        => new()
        {
            Id = id,
            TaxonRankId = TestTaxonRankId,
            ExternalTaxonId = id,
            ParentTaxonId = 0,
            ValidScientificNameId = validScientificNameId,
            ValidScientificName = validScientificName,
            PreferredPopularName = validScientificName,
            TaxonGroupId = TestTaxonGroupId,
            ExistsInCountry = existsInCountry,
            ScientificNameIdHiarchy = id.ToString(),
            TaxonIdHiarchy = id.ToString(),
            CumulativeObservationCount = cumulativeObservationCount,
            IsDeleted = isDeleted
        };

    private static Observation CreateObservation(int locationId, int taxonGroupId, int categoryId, int basisOfRecordId, int datasetOrgId, int coordinatePrecision, int hashCode)
        => new()
        {
            DateLastModified = DateTime.UtcNow,
            DateTimeRecordImported = DateTime.UtcNow,
            DateTimeRecordProcessed = DateTime.UtcNow,
            NodeId = 1,
            DatasetOrgId = datasetOrgId,
            BasisOfRecordId = basisOfRecordId,
            TaxonId = TestTaxonExactId,
            MatchedScientificNameId = TestTaxonNameExactId,
            TaxonGroupId = taxonGroupId,
            CategoryId = categoryId,
            Latitude = 59.91,
            Longitude = 10.75,
            CoordinatePrecisionInMeters = coordinatePrecision,
            East = 1000,
            North = 2000,
            LocationId = locationId,
            HashCode = hashCode,
            ProcessEngineId = 1,
            HasErrors = false,
            HasAnnotations = false
        };

    private static Area CreateArea(string name, int areaTypeId, int observationCount, int zoomLevel)
        => new()
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = Guid.NewGuid().ToString("N"),
            Name = name,
            AreaTypeId = areaTypeId,
            ZoomLevel = zoomLevel,
            ParentFid = "repo-parent",
            SyncDateTime = DateTime.UtcNow,
            ObservationCount = observationCount,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
            WktPolygon = null
        };

}
