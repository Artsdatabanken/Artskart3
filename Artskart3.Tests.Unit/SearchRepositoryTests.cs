using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NetTopologySuite.IO;
using RegistrationStatus = Artskart3.Core.Domain.Enums.RegistrationStatus;
using TagEnum = Artskart3.Core.Domain.Enums.Tag;
using LocationGeometryType = Artskart3.Core.Domain.Enums.LocationGeometryType;

namespace Artskart3.Tests.Unit;

public class SearchRepositoryTests
{
    [Fact]
    public async Task GetTaxonsAsync_WithNullName_ReturnsEmpty()
    {
        var contextMock = new Mock<IArtsKartDbContext>();
        var sut = new SearchRepository(contextMock.Object, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        var result = await sut.GetTaxonsAsync(null!);

        result.Should().BeEmpty();
        contextMock.Verify(c => c.Set<Taxon>(), Times.Never);
    }

    [Fact]
    public async Task GetTaxonsAsync_WithWhitespaceName_ReturnsEmpty()
    {
        var contextMock = new Mock<IArtsKartDbContext>();
        var sut = new SearchRepository(contextMock.Object, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        var result = await sut.GetTaxonsAsync("   ");

        result.Should().BeEmpty();
        contextMock.Verify(c => c.Set<Taxon>(), Times.Never);
    }

    [Fact]
    public async Task GetTaxonsAsync_WithMaxCountZero_ThrowsArgumentException()
    {
        var contextMock = new Mock<IArtsKartDbContext>();
        var sut = new SearchRepository(contextMock.Object, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        var act = () => sut.GetTaxonsAsync("fugl", 0);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("maxCount");
    }

    [Fact]
    public async Task GetTaxonsAsync_WithMaxCountTooHigh_ThrowsArgumentException()
    {
        var contextMock = new Mock<IArtsKartDbContext>();
        var sut = new SearchRepository(contextMock.Object, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        var act = () => sut.GetTaxonsAsync("fugl", 1001);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("maxCount");
    }

    [Fact]
    public async Task GetTaxonsAsync_WithNegativeMaxCount_ThrowsArgumentException()
    {
        var contextMock = new Mock<IArtsKartDbContext>();
        var sut = new SearchRepository(contextMock.Object, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

        var act = () => sut.GetTaxonsAsync("fugl", -1);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("maxCount");
    }

    [Fact]
    public async Task GetLocationsAsync_WithNullFilter_UsesDefaultsAndReturnsLocations()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1),
            CreateObservation(2, 1),
            CreateObservation(3, 2));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(null);

        result.Should().HaveCount(2);
        result.Select(x => x.Id).Should().BeEquivalentTo([1, 2]);
    }

    [Fact]
    public async Task GetLocationsAsync_WithTaxonGroupIdFilter_ReturnsOnlyMatchingLocations()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        SeedObservations(context,
            CreateObservation(1, 1, taxonGroupId: 1),
            CreateObservation(2, 2, taxonGroupId: 2));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { TaxonGroupIds = new[] { 1 } });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithCategoryFilter_ReturnsOnlyMatchingLocations()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        SeedObservations(context,
            CreateObservation(1, 1, categoryId: 10),
            CreateObservation(2, 2, categoryId: 20));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { CategoryIds = new[] { 10 } });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithAlienSpeciesCategoryFilter_ReturnsMatchingLocation()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);
        SeedLocations(context, CreateLocation(1, "Oslo"), CreateLocation(2, "Trondheim"));
        var taxon = new Taxon
        {
            Id = 10,
            ValidScientificNameId = 10,
            ScientificNameIdHiarchy = "10",
            TaxonIdHiarchy = "10"
        };
        var categoryType = new CategoryType { Id = 2, Name = "Fremmedart" };
        var category = new Category
        {
            Id = 7,
            Code = "HI",
            Name = "Høy risiko",
            CategoryTypeId = categoryType.Id,
            CategoryType = categoryType
        };
        context.Taxons.Add(taxon);
        context.CategoryTypes.Add(categoryType);
        context.Categories.Add(category);
        context.TaxonAssessments.Add(new TaxonAssessment
        {
            Id = 1,
            ScientificNameId = 10,
            TaxonId = 10,
            CategoryTypeId = 2,
            CategoryId = 7,
            Category = category,
            CategoryType = categoryType,
            Area = "N",
            ExternalAssessmentId = "1",
            Source = Artskart3.Core.Domain.Enums.TaxonAssessmentSource.Current,
            IsEffective = true
        });
        SeedObservations(
            context,
            CreateObservation(1, 1, taxonId: taxon.Id, categoryId: 12),
            CreateObservation(2, 2, categoryId: 13));
        await context.SaveChangesAsync();
        context.Set<ObservationEntityIndex>()
            .Single(row => row.ObservationId == 1)
            .AlienSpeciesCategoryId = category.Id;
        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { CategoryIds = [7] });

        result.Should().ContainSingle().Which.Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithBasisOfRecordFilter_ReturnsOnlyMatchingLocations()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        SeedObservations(context,
            CreateObservation(1, 1, basisOfRecordId: 5),
            CreateObservation(2, 2, basisOfRecordId: 8));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { BasisOfRecordIds = new[] { 5 } });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithRegistrationStatusPresent_ExcludesAbsentAndNotRecovered()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"),
            CreateLocation(4, "Tromso"));

        var absentTag = CreateTag(5, "Absent");
        var notRecoveredTag = CreateTag(6, "NotRecovered");
        var validatedTag = CreateTag(3, "Validated");
        context.Set<Tag>().AddRange(absentTag, notRecoveredTag, validatedTag);

        var foundObservation = CreateObservation(1, 1);
        var absentObservation = CreateObservation(2, 2);
        absentObservation.Tags.Add(absentTag);
        absentObservation.RegistrationStatusId = 2;
        var notRecoveredObservation = CreateObservation(3, 3);
        notRecoveredObservation.Tags.Add(notRecoveredTag);
        notRecoveredObservation.RegistrationStatusId = 3;
        var otherTagObservation = CreateObservation(4, 4);
        otherTagObservation.Tags.Add(validatedTag);
        // Validated er ikke en registreringsstatus - observasjonen er fortsatt «funnet».
        otherTagObservation.RegistrationStatusId = 1;

        SeedObservations(context,
            foundObservation,
            absentObservation,
            notRecoveredObservation,
            otherTagObservation);

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { RegistrationStatusId = 1 });

        result.Select(x => x.Id).Should().BeEquivalentTo([1, 4]);
    }

    [Fact]
    public async Task GetLocationsAsync_WithRegistrationStatusAbsent_ReturnsOnlyAbsent()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        var absentTag = CreateTag(5, "Absent");
        context.Set<Tag>().Add(absentTag);

        var absentObservation = CreateObservation(1, 1);
        absentObservation.Tags.Add(absentTag);
        absentObservation.RegistrationStatusId = 2;
        var foundObservation = CreateObservation(2, 2);

        SeedObservations(context, absentObservation, foundObservation);
        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { RegistrationStatusId = 2 });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_WithRegistrationStatusNotRefound_ReturnsOnlyNotRecovered()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        var notRecoveredTag = CreateTag(6, "NotRecovered");
        context.Set<Tag>().Add(notRecoveredTag);

        var notRecoveredObservation = CreateObservation(1, 1);
        notRecoveredObservation.Tags.Add(notRecoveredTag);
        notRecoveredObservation.RegistrationStatusId = 3;
        var foundObservation = CreateObservation(2, 2);

        SeedObservations(context, notRecoveredObservation, foundObservation);
        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { RegistrationStatusId = 3 });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetLocationsAsync_SetsRegistrationStatusFromAllObservationsAtLocation()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Funn og ikke funnet"),
            CreateLocation(2, "Ikke funnet"),
            CreateLocation(3, "Ikke funnet og ikke gjenfunnet"),
            CreateLocation(4, "Begge tagger"),
            CreateLocation(5, "Annen tagg"));

        var absentTag = CreateTag(5, "Absent");
        var notRecoveredTag = CreateTag(6, "NotRecovered");
        var validatedTag = CreateTag(3, "Validated");
        context.Set<Tag>().AddRange(absentTag, notRecoveredTag, validatedTag);

        Observation Tagged(int id, int locationId, params Tag[] tags)
        {
            var observation = CreateObservation(id, locationId);
            foreach (var tag in tags) observation.Tags.Add(tag);
            return observation;
        }

        SeedObservations(context,
            Tagged(1, 1),
            Tagged(2, 1, absentTag),
            Tagged(3, 2, absentTag),
            Tagged(4, 2, absentTag),
            Tagged(5, 3, absentTag),
            Tagged(6, 3, notRecoveredTag),
            Tagged(7, 4, absentTag, notRecoveredTag),
            Tagged(8, 5, validatedTag));
        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(null);

        result.ToDictionary(x => x.Id, x => x.RegistrationStatus).Should().BeEquivalentTo(new Dictionary<int, RegistrationStatus>
        {
            [1] = RegistrationStatus.Found,
            [2] = RegistrationStatus.Absent,
            [3] = RegistrationStatus.NotRecovered,
            [4] = RegistrationStatus.NotRecovered,
            [5] = RegistrationStatus.Found,
        });
    }

    [Fact]
    public async Task GetLocationsAsync_RegistrationStatusIgnoresObservationsOutsideFilter()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context, CreateLocation(1, "Oslo"));

        var absentTag = CreateTag(5, "Absent");
        context.Set<Tag>().Add(absentTag);

        var absentObservation = CreateObservation(1, 1, taxonGroupId: 1);
        absentObservation.Tags.Add(absentTag);
        SeedObservations(context, absentObservation, CreateObservation(2, 1, taxonGroupId: 2));
        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { TaxonGroupIds = [1] });

        result.Should().ContainSingle().Which.RegistrationStatus.Should().Be(RegistrationStatus.Absent);
    }

    // CollectionId-filtrering er erstattet av OrganizationIds via ObservationEntityIndex.
    // Denne testen krever seeding av ObservationEntityIndex og dekkes av integrasjonstester.

    [Fact]
    public async Task GetLocationsAsync_WithCoordinatePrecisionFromFilter_FiltersCorrectly()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1, coordinatePrecisionInMeters: 10),
            CreateObservation(2, 2, coordinatePrecisionInMeters: 50),
            CreateObservation(3, 3, coordinatePrecisionInMeters: 100));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { CoordinatePrecision = new CoordinatePrecisionDto { From = 50 } });

        result.Select(x => x.Id).Should().BeEquivalentTo([2, 3]);
    }

    [Fact]
    public async Task GetLocationsAsync_WithCoordinatePrecisionToFilter_FiltersCorrectly()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1, coordinatePrecisionInMeters: 10),
            CreateObservation(2, 2, coordinatePrecisionInMeters: 50),
            CreateObservation(3, 3, coordinatePrecisionInMeters: 100));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { CoordinatePrecision = new CoordinatePrecisionDto { To = 50 } });

        result.Select(x => x.Id).Should().BeEquivalentTo([1, 2]);
    }

    [Fact]
    public async Task GetLocationsAsync_WithBothPrecisionFilters_FiltersCorrectly()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1, coordinatePrecisionInMeters: 10),
            CreateObservation(2, 2, coordinatePrecisionInMeters: 50),
            CreateObservation(3, 3, coordinatePrecisionInMeters: 100));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { From = 25, To = 75 }
        });

        result.Should().ContainSingle();
        result[0].Id.Should().Be(2);
    }

    [Fact]
    public async Task GetLocationsAsync_WithMaxResults_LimitsResults()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1),
            CreateObservation(2, 1),
            CreateObservation(3, 1),
            CreateObservation(4, 2),
            CreateObservation(5, 2),
            CreateObservation(6, 3));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { MaxResults = 2 });

        result.Should().HaveCount(2);
        result.Select(x => x.Id).Should().ContainInOrder(1, 2);
    }

    [Fact]
    public async Task GetLocationsAsync_WhenMaxResultsExceedsMax_FallsBackToDefault100000()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        var locations = Enumerable.Range(1, 1000)
            .Select(id => CreateLocation(id, $"Lokalitet {id}"))
            .ToArray();
        var observations = Enumerable.Range(1, 1000)
            .Select(id => CreateObservation(id, id))
            .ToArray();

        SeedLocations(context, locations);
        SeedObservations(context, observations);

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { MaxResults = SearchConstants.MaxLocationResults + 1 });

        result.Should().HaveCount(1000);
    }

    [Fact]
    public async Task GetLocationsAsync_WhenNoObservationsMatchFilter_ReturnsEmpty()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context, CreateLocation(1, "Oslo"));
        SeedObservations(context, CreateObservation(1, 1, taxonGroupId: 1));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { TaxonGroupIds = new[] { 99 } });

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLocationsAsync_WithInvalidCommaListValues_IgnoresInvalidEntries()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"),
            CreateLocation(3, "Bergen"));

        SeedObservations(context,
            CreateObservation(1, 1, taxonGroupId: 1),
            CreateObservation(2, 2, taxonGroupId: 2),
            CreateObservation(3, 3, taxonGroupId: 3));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { TaxonGroupIds = new[] { 1, 2 } });

        result.Select(x => x.Id).Should().BeEquivalentTo([1, 2]);
    }

    [Fact]
    public async Task GetLocationsAsync_WithEmptyStringFilter_IgnoresFilter()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context,
            CreateLocation(1, "Oslo"),
            CreateLocation(2, "Trondheim"));

        SeedObservations(context,
            CreateObservation(1, 1, taxonGroupId: 1),
            CreateObservation(2, 2, taxonGroupId: 2));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto { TaxonGroupIds = null });

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetLocationsAsync_GroupsByLocationId_AggregatatesObservationCount()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context, CreateLocation(1, "Oslo"));
        SeedObservations(context,
            CreateObservation(1, 1),
            CreateObservation(2, 1),
            CreateObservation(3, 1));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto());

        result.Should().ContainSingle();
        result[0].ObservationCount.Should().Be(3);
    }

    [Fact]
    public async Task GetLocationsAsync_MultipleTaxaAtSameLocation_ReturnsSingleLocationWithTotalCount()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context, CreateLocation(1, "Oslo"));
        SeedObservations(context,
            CreateObservation(1, 1, taxonId: 10),
            CreateObservation(2, 1, taxonId: 10),
            CreateObservation(3, 1, taxonId: 20),
            CreateObservation(4, 1, taxonId: 30));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto());

        result.Should().ContainSingle();
        result[0].ObservationCount.Should().Be(4);
    }

    [Fact]
    public async Task GetLocationsAsync_WhenLocationRowMissing_OmitsFromResults()
    {
        await using var context = CreateInMemoryContext();
        var sut = CreateRepository(context);

        SeedLocations(context, CreateLocation(1, "Oslo"));
        SeedObservations(context,
            CreateObservation(1, 1),
            CreateObservation(2, 999));

        await context.SaveChangesAsync();

        var result = await sut.GetLocationsAsync(new LocationSearchFilterDto());

        result.Should().ContainSingle();
        result[0].Id.Should().Be(1);
    }

    [Fact]
    public async Task GetObservationSummaryAsync_CountsMatchesWithStoredMetadata()
    {
        await using var context = CreateInMemoryContext();
        var location = CreateLocation(5000, "Test Locality");
        location.Areas.Add(CreateArea(1, "Municipality", 1, null));
        location.Areas.Add(CreateArea(2, "County", 2, null));
        var historicalArea = CreateArea(3, "Old municipality", 1, null);
        historicalArea.IsCurrent = false;
        location.Areas.Add(historicalArea);
        SeedLocations(context, location);
        context.Set<TaxonGroup>().Add(new TaxonGroup { Id = 1, Name = "Test group" });
        context.Set<Taxon>().Add(CreateTaxon(1, "Test species", "×<i>Testus species</i>"));
        context.Set<TaxonName>().Add(new TaxonName { Id = 1, ScientificName = "Testus species" });
        context.Set<Category>().Add(new Category { Id = 1, Code = "NE", Name = "Ikke vurdert", CategoryTypeId = 1 });
        SeedObservations(context, Enumerable.Range(1, 2501).Select(id => CreateObservation(id, 5000)).ToArray());
        await context.SaveChangesAsync();

        var rows = await CreateRepository(context).GetObservationSummaryAsync(new() { LocationIds = [5000] });

        var row = rows.Should().ContainSingle().Subject;
        row.Count.Should().Be(2501);
        row.ObservationId.Should().BeNull();
        row.Should().BeEquivalentTo(new
        {
            LocationId = 5000, Locality = "Test Locality", CoordinatePrecision = 25,
            MunicipalityName = "Municipality", CountyName = "County",
            TaxonId = 1, PreferredPopularName = "Test species", ScientificName = "×Testus species",
            TaxonGroupId = 1, TaxonGroupName = "Test group",
            CategoryId = 1, CategoryCode = "NE", CategoryTypeId = 1, RegistrationStatusId = 1,
        });
    }

    [Fact]
    public async Task GetObservationSummaryAsync_DoesNotChooseAnAmbiguousMunicipality()
    {
        await using var context = CreateInMemoryContext();
        var location = CreateLocation(5000, "Boundary");
        location.Areas.Add(CreateArea(1, "First", 1, null));
        location.Areas.Add(CreateArea(2, "Second", 1, null));
        SeedLocations(context, location);
        context.Set<TaxonGroup>().Add(new TaxonGroup { Id = 1, Name = "Test group" });
        context.Set<Taxon>().Add(CreateTaxon(1, "Test species", "Testus species"));
        context.Set<TaxonName>().Add(new TaxonName { Id = 1, ScientificName = "Testus species" });
        context.Set<Category>().Add(new Category { Id = 3, Code = "NR", Name = "Ikke risikovurdert", CategoryTypeId = 2 });
        SeedObservations(context, CreateObservation(1, 5000, categoryId: 3), CreateObservation(2, 5000, categoryId: null));
        await context.SaveChangesAsync();

        var rows = await CreateRepository(context).GetObservationSummaryAsync(new() { LocationIds = [5000, 5000] });

        rows.Should().HaveCount(2);
        rows.Should().OnlyContain(r => r.MunicipalityName == null && r.CountyName == null && r.Count == 1);
        rows.Single(r => r.ObservationId == 1).CategoryCode.Should().Be("NR");
        rows.Single(r => r.ObservationId == 2).CategoryCode.Should().BeNull();
    }

    [Fact]
    public async Task GetObservationSummaryAsync_WithoutLocationIds_ReturnsNoRows()
    {
        await using var context = CreateInMemoryContext();
        SeedLocations(context, CreateLocation(5000, "Test Locality"));
        context.Set<Taxon>().Add(CreateTaxon(1, "Test species", "Testus species"));
        SeedObservations(context, CreateObservation(1, 5000));
        await context.SaveChangesAsync();

        var rows = await CreateRepository(context).GetObservationSummaryAsync(new() { LocationIds = [] });

        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task GetObservationSummaryAsync_AppliesTheFilter()
    {
        await using var context = CreateInMemoryContext();
        SeedLocations(context, CreateLocation(5000, "Test Locality"));
        context.Set<TaxonGroup>().Add(new TaxonGroup { Id = 8, Name = "Fugler" });
        context.Set<Taxon>().Add(CreateTaxon(1, "Test species", "Testus species", taxonGroupId: 8));
        SeedObservations(context, CreateObservation(1, 5000, 8), CreateObservation(2, 5000, 8), CreateObservation(3, 5000, 2));
        await context.SaveChangesAsync();

        var rows = await CreateRepository(context).GetObservationSummaryAsync(new()
        {
            LocationIds = [5000],
            Filter = new ObservationSearchFilterDto { TaxonGroupIds = [8] },
        });

        rows.Should().ContainSingle().Which.Count.Should().Be(2);
    }

    [Fact]
    public async Task GetObservationSummaryPageAsync_ReturnsCollectorsNewestFirst()
    {
        await using var context = CreateInMemoryContext();
        SeedLocations(context, CreateLocation(5000, "Test Locality"));
        context.Set<Taxon>().Add(CreateTaxon(1, "Test species", "Testus species"));
        var observations = new[] { CreateObservation(1, 5000), CreateObservation(2, 5000), CreateObservation(3, 5000) };
        observations[0].DateTimeCollected = new DateTime(2024, 10, 5);
        observations[1].DateTimeCollected = new DateTime(2022, 1, 1);
        observations[2].DateTimeCollected = new DateTime(2025, 6, 1);
        observations[0].ObservationDetail = new ObservationDetail { Id = 1, Collector = "Collector", AssociatedReferences = "" };
        SeedObservations(context, observations);
        await context.SaveChangesAsync();

        var page = await CreateRepository(context).GetObservationSummaryPageAsync(new()
        {
            LocationIds = [5000], TaxonId = 1, RegistrationStatusId = 1, Skip = 1, Take = 2,
        });

        page.Should().BeEquivalentTo(
            [
                new ObservationSummaryItemDto { Id = 1, DateTimeCollected = new DateTime(2024, 10, 5), Collector = "Collector", LocationId = 5000 },
                new ObservationSummaryItemDto { Id = 2, DateTimeCollected = new DateTime(2022, 1, 1), Collector = null, LocationId = 5000 },
            ],
            options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task GetLocationPolygonsAsync_SkipsGridSquares_ExceptSensitiveMaskingSquares()
    {
        await using var context = CreateInMemoryContext();
        var wktReader = new WKTReader();
        const string Square = "POLYGON ((0 0, 4000 0, 4000 4000, 0 4000, 0 0))";

        var gridSquare = CreateLocation(1, "Rute");
        gridSquare.Geometry = wktReader.Read(Square);
        var sensitiveSquare = CreateLocation(2, "Locality data withheld");
        sensitiveSquare.LookupId = "1_2000_2000_4_sensitiv";
        sensitiveSquare.Geometry = wktReader.Read(Square);
        var irregularPolygon = CreateLocation(3, "Myr");
        irregularPolygon.Geometry = wktReader.Read("POLYGON ((0 0, 4000 0, 4000 2000, 2000 4000, 0 4000, 0 0))");
        SeedLocations(context, gridSquare, sensitiveSquare, irregularPolygon);
        SeedObservations(context, CreateObservation(1, 1), CreateObservation(2, 2), CreateObservation(3, 3));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).GetLocationPolygonsAsync();

        result.Select(p => (p.LocationId, p.IsSensitive)).Should().BeEquivalentTo([(2, true), (3, false)]);
    }

    [Fact]
    public async Task GetSpeciesAlienCategoryIdsAsync_PrefersEffectiveNorwayAssessment_AndFallsBackToSvalbard()
    {
        await using var context = CreateInMemoryContext();
        context.Set<CategoryType>().AddRange(
            new CategoryType { Id = 1, Name = "Rødliste" },
            new CategoryType { Id = 2, Name = "Fremmedart" });
        context.Set<Category>().AddRange(
            new Category { Id = 5, CategoryTypeId = 1, Code = "NT", Name = "Nær truet" },
            new Category { Id = 7, CategoryTypeId = 2, Code = "HI", Name = "Høy risiko" },
            new Category { Id = 8, CategoryTypeId = 2, Code = "LO", Name = "Lav risiko" });
        context.Set<TaxonAssessment>().AddRange(
            Assessment(1, 8, "S"),
            Assessment(1, 7, "N"),
            Assessment(2, 7, "N", effective: false),
            Assessment(2, 7, "N", deleted: true),
            Assessment(2, 8, "S"),
            Assessment(3, 5, "N", categoryTypeId: 1),
            Assessment(4, 7, "N"));
        await context.SaveChangesAsync();

        var result = await CreateRepository(context).GetSpeciesAlienCategoryIdsAsync([1, 2, 3]);

        result.Should().Equal(new Dictionary<int, int> { [1] = 7, [2] = 8 });

        static TaxonAssessment Assessment(
            int taxonId, int categoryId, string area, bool effective = true, bool deleted = false, int categoryTypeId = 2) =>
            new()
            {
                TaxonId = taxonId,
                CategoryId = categoryId,
                CategoryTypeId = categoryTypeId,
                Area = area,
                ExternalAssessmentId = $"{taxonId}-{area}",
                IsEffective = effective,
                IsDeleted = deleted
            };
    }

    private static ArtskartDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new ArtskartDbContext(options);
    }

    private static SearchRepository CreateRepository(ArtskartDbContext context) =>
        new(context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()), new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

    /// <summary>
    /// Legger inn lokasjonene OG setter GeometryTypeId, som databasen eier.
    ///
    /// Kolonnen er beregnet og persistert fra Geometry, så entiteten har privat
    /// setter og InMemory-provideren fyller den aldri. Polygonstien filtrerer på
    /// nettopp den kolonnen — ikke på STGeometryType() — så uten dette ville
    /// testene sett en tom database. Seederen spiller her samme rolle for
    /// kolonnen som SeedObservations gjør for backfillen.
    /// </summary>
    private static void SeedLocations(ArtskartDbContext context, params Location[] locations)
    {
        context.Set<Location>().AddRange(locations);

        foreach (var location in locations)
        {
            context.Entry(location).Property(l => l.GeometryTypeId).CurrentValue =
                GeometritypeFor(location.Geometry);
        }
    }

    /// <summary>
    /// Samme avbildning som den beregnede kolonnen i ArtskartDbContext. Endres den
    /// ene, må den andre følge.
    /// </summary>
    private static LocationGeometryType GeometritypeFor(NetTopologySuite.Geometries.Geometry? geometry) =>
        geometry?.GeometryType switch
        {
            "Point" => LocationGeometryType.Point,
            "Polygon" => LocationGeometryType.Polygon,
            "MultiPolygon" => LocationGeometryType.MultiPolygon,
            "LineString" => LocationGeometryType.LineString,
            "MultiLineString" => LocationGeometryType.MultiLineString,
            "GeometryCollection" => LocationGeometryType.GeometryCollection,
            _ => LocationGeometryType.Ukjent,
        };

    /// <summary>
    /// Legger inn observasjonene OG den tilhørende raden i ObservationEntityIndex.
    ///
    /// Lokasjonssøket leser fra indekstabellen, ikke fra Observation, fordi
    /// aggregeringen da kan gå i batch mode mot columnstore. Uten en indeksrad
    /// per observasjon ville testene her sett en tom database.
    ///
    /// Kolonnene kopieres fra observasjonen, slik importen gjør (DerivedTableSql).
    /// Det gjør seederen til en levende beskrivelse av den
    /// invarianten: leser repositoriet en kolonne som importen ikke fyller,
    /// feiler testene her.
    ///
    /// Én rad per observasjon, av typen Municipality. Ekte data har én rad per
    /// område observasjonen ligger i — derfor teller repositoriet distinkte
    /// ObservationId og ikke rader. Områdefiltre dekkes av integrasjonstestene,
    /// som har ekte indeksdata.
    /// </summary>
    private static void SeedObservations(ArtskartDbContext context, params Observation[] observations)
    {
        context.Set<Observation>().AddRange(observations);

        var indexRows = observations.Select(o => new ObservationEntityIndex
        {
            ObservationId = o.Id,
            EntityTypeId = (int)Artskart3.Core.Domain.Enums.ObservationIndexEntityType.Municipality,
            EntityId = 1,
            LocationId = o.LocationId,
            TaxonGroupId = o.TaxonGroupId,
            CategoryId = o.CategoryId,
            BasisOfRecordId = o.BasisOfRecordId,
            CoordinatePrecisionInMeters = o.CoordinatePrecisionInMeters,
            DateTimeCollected = o.DateTimeCollected,
            RegistrationStatusId = RegistreringsstatusFor(o),
            HasMediaFiles = o.HasMediaFiles,
            BehaviorId = o.BehaviorId,
            InstitutionOrgId = o.InstitutionOrgId,
            DatasetOrgId = o.DatasetOrgId
        });

        context.Set<ObservationEntityIndex>().AddRange(indexRows);
    }

    /// <summary>
    /// Registreringsstatus utledes fra taggene, slik importen gjør (DerivedTableSql):
    /// ikke gjenfunnet slår ikke funnet, og uten noen av dem står det brukeren
    /// satte på observasjonen (databasens DEFAULT er 1, funnet).
    ///
    /// Repositoriet leser den denormaliserte kolonnen og ikke taggene, så en test
    /// som bare legger på tagger ville ellers sett alt som funnet.
    /// </summary>
    private static byte RegistreringsstatusFor(Observation o) =>
        o.Tags.Any(t => t.Id == (int)TagEnum.NotRecovered) ? (byte)RegistrationStatus.NotRecovered
        : o.Tags.Any(t => t.Id == (int)TagEnum.Absent) ? (byte)RegistrationStatus.Absent
        : o.RegistrationStatusId;

    private static Location CreateLocation(int id, string locality) =>
        new()
        {
            Id = id,
            Locality = locality,
            Latitude = 59.91 + id,
            Longitude = 10.75 + id,
            East = 1000 + id,
            North = 2000 + id,
            CoordinatePrecision = 25,
            NodeId = 1,
            TimeStamp = DateTime.UtcNow,
            Geometry = null
        };

    private static Observation CreateObservation(
        int id,
        int locationId,
        int taxonGroupId = 1,
        int? categoryId = 1,
        int basisOfRecordId = 1,
        int institutionOrgId = 1,
        int? coordinatePrecisionInMeters = 25,
        int taxonId = 1) =>
        new()
        {
            Id = id,
            // Speiler databasens DEFAULT (1) paa kolonnen: 99,67 % av radene er
            // «funnet». Uten dette ville hver test maattet sette den selv.
            RegistrationStatusId = 1,
            DateLastModified = DateTime.UtcNow,
            DateTimeRecordImported = DateTime.UtcNow,
            DateTimeRecordProcessed = DateTime.UtcNow,
            NodeId = 1,
            BasisOfRecordId = basisOfRecordId,
            TaxonId = taxonId,
            MatchedScientificNameId = 1,
            TaxonGroupId = taxonGroupId,
            CategoryId = categoryId,
            Latitude = 59.91,
            Longitude = 10.75,
            CoordinatePrecisionInMeters = coordinatePrecisionInMeters,
            East = 1000,
            North = 2000,
            LocationId = locationId,
            InstitutionOrgId = institutionOrgId,
            HashCode = id,
            ProcessEngineId = 1,
            HasAnnotations = false,
            HasErrors = false
        };

    private static Tag CreateTag(int id, string name) =>
        new()
        {
            Id = id,
            Name = name,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    private static Area CreateArea(int id, string name, int areaTypeId, int? observationCount, object? wktPolygon = null) =>
        new()
        {
            Id = id,
            DocumentId = $"doc-{id}",
            Fid = $"fid-{id}",
            Name = name,
            AreaTypeId = areaTypeId,
            ParentFid = "parent",
            SyncDateTime = DateTime.UtcNow,
            ObservationCount = observationCount,
            Bbox = "bbox",
            TimeStamp = DateTime.UtcNow,
            IsCurrent = true,
            WktPolygon = null,
            Centroid = null
        };
    private static Taxon CreateTaxon(int id, string preferredPopularName, string validScientificName, int taxonGroupId = 1, int taxonRankId = 1) =>
        new()
        {
            Id = id,
            PreferredPopularName = preferredPopularName,
            ValidScientificName = validScientificName,
            ValidScientificNameAuthorship = null,
            TaxonGroupId = taxonGroupId,
            TaxonRankId = taxonRankId,
            // satisfy non-nullable model properties
            ScientificNameIdHiarchy = string.Empty,
            TaxonIdHiarchy = string.Empty
        };

    /// <summary>
    /// Valget mellom grenformen og ELLER-formen. Grenformen henter TOP(skip + take)
    /// PER gren og fletter i minnet, så det er produktet som må begrenses — ikke
    /// grenantallet alene, som er det eneste taket som fantes.
    ///
    /// Regelen brukes av BEGGE grenformene: områdegrenene (opptil
    /// MaxAreaBranches = 64) og organisasjons-/taksongruppegrenene (opptil
    /// MaxBranches = 8). Den siste manglet kallet en periode, og casene merket
    /// «organisasjonsgrenene» under er det verste den stien slipper gjennom.
    /// </summary>
    [Theory]
    // Normale brukerreiser: side 1 med 10 per side gir take 40 med lookahead.
    [InlineData(1, 40, false)]
    [InlineData(64, 40, false)]
    // Grenantallet alene over taket.
    [InlineData(65, 1, true)]
    [InlineData(1500, 1, true)]
    // Lovlig grenantall, men dypt offset: 64 x (100 000 + 40 000) = 8,96 mill. rader.
    [InlineData(64, 140_000, true)]
    // Få grener, men dypt nok offset til å sprenge budsjettet alene.
    [InlineData(4, 140_000, true)]
    // Nøyaktig på budsjettet er innenfor; én rad over er utenfor.
    [InlineData(50, 10_000, false)]
    [InlineData(50, 10_001, true)]
    // Organisasjonsgrenene, verste lovlige kall: 8 organisasjoner, side 11 à 10 000
    // per side. MaxObservationSkip er 100 000 og MaxObservationResults 10 000, så
    // trengs blir 110 000 og produktet 880 000 rader — 1,76 x budsjettet.
    [InlineData(8, 110_000, true)]
    // Og den normale reisen gjennom samme sti skal fortsatt bruke grenformen.
    [InlineData(8, 50, false)]
    public void BrukEllerFormen_BegrenserBaadeGrenerOgProdukt(int grener, int trengs, bool forventet) =>
        SearchRepository.BrukEllerFormen(grener, trengs).Should().Be(forventet);

    /// <summary>
    /// Produktet må regnes i long. I int-aritmetikk ville 3 x 1 000 000 000 rent
    /// over til et negativt tall, sammenligningen blitt falsk, og den dyreste
    /// forespørselen av alle sluppet gjennom til grenformen.
    /// </summary>
    [Fact]
    public void BrukEllerFormen_RennerIkkeOverVedStoreVerdier() =>
        SearchRepository.BrukEllerFormen(3, 1_000_000_000).Should().BeTrue();

    public static TheoryData<LocationSearchFilterDto, bool> MatrikkelfiltreOgRecompile => new()
    {
        // Bare geografi: planen blir den samme uansett verdier.
        { new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"] }, false },
        { new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"], MunicipalityIds = ["4206"] }, false },
        { new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"], RestrictedAreaIds = ["Naturbase VV00000575"] }, false },
        // Med et filter som varierer i bredde: planen fra ett kan ikke gjenbrukes for et annet.
        { new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"], TaxonGroupIds = [8] }, true },
        { new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"], Sensitive = true }, true },
        // Egendefinert område: lokasjonslisten gir samme estimat uansett innhold, som matrikkelenhetene.
        { new LocationSearchFilterDto { CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))" }, false },
        { new LocationSearchFilterDto { CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))", CountyIds = ["03"] }, false },
        { new LocationSearchFilterDto { CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))", TaxonGroupIds = [8] }, true },
        // Uten matrikkelenhet eller egendefinert område gjelder ikke regelen.
        { new LocationSearchFilterDto { TaxonGroupIds = [8] }, false },
        // Historiske områder alltid: antallet lokasjoner varierer med området.
        { new LocationSearchFilterDto { HistoricalAreaIds = [669] }, true },
        { new LocationSearchFilterDto { HistoricalAreaIds = [669], MunicipalityIds = ["4206"] }, true },
    };

    [Theory]
    [MemberData(nameof(MatrikkelfiltreOgRecompile))]
    public void NeedsRecompileWithLocationBasedAreas_MatrikkelBareMedAndreFiltreEnnGeografi(LocationSearchFilterDto filter, bool forventet) =>
        SearchRepository.NeedsRecompileWithLocationBasedAreas(filter).Should().Be(forventet);

    [Theory]
    [MemberData(nameof(MatrikkelfiltreOgRecompile))]
    public void FacetNeedsRecompile_FoelgerSammeRegel(LocationSearchFilterDto filter, bool forventet) =>
        SearchRepository.FacetNeedsRecompile(filter, FilterMask.Select(filter)).Should().Be(forventet);

    [Fact]
    public void FacetNeedsRecompile_MedBoolFasett_RegnerMaskenSomEtFilter()
    {
        var filter = new LocationSearchFilterDto { CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))" };
        var mask = FilterMask.WithBit(FilterMask.Select(filter), FilterMask.HasMediaFiles, false);

        SearchRepository.FacetNeedsRecompile(filter, mask).Should().BeTrue();
        SearchRepository.FacetNeedsRecompile(new LocationSearchFilterDto(), mask).Should().BeFalse();
    }

    [Theory]
    [InlineData(255_000, 6_643_000, 270_000, 6_653_000, false)]       // Oslo, 15 × 10 km
    [InlineData(258_797, 7_041_774, 408_210, 7_158_924, false)]       // Trondheim, 150 × 117 km
    [InlineData(175_000, 6_575_000, 325_000, 6_725_000, false)]       // 150 × 150 km, grensen
    [InlineData(175_000, 6_575_000, 325_001, 6_725_000, true)]
    [InlineData(150_000, 6_550_000, 350_000, 6_750_000, true)]        // 200 × 200 km
    [InlineData(-1_090_701, 5_863_864, 2_071_015, 8_342_874, true)]   // hele landet
    public void NeedsRecompileForEnvelope_BareOver150x150Km(double minX, double minY, double maxX, double maxY, bool forventet) =>
        SearchRepository.NeedsRecompileForEnvelope(new EnvelopeDto { MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY })
            .Should().Be(forventet);

    [Fact]
    public void NeedsRecompileForEnvelope_UtenUtsnitt_Nei() =>
        SearchRepository.NeedsRecompileForEnvelope(null).Should().BeFalse();

    [Fact]
    public void NeedsRecompileWithLocationBasedAreas_EndrerIkkeFilteret()
    {
        var filter = new LocationSearchFilterDto { CadastralUnitIds = ["1101-1/2"], RestrictedAreaIds = ["Naturbase VV00000575"] };

        SearchRepository.NeedsRecompileWithLocationBasedAreas(filter);

        filter.CadastralUnitIds.Should().NotBeNull();
        filter.RestrictedAreaIds.Should().NotBeNull();
    }
}
