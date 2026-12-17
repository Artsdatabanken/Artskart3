using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.QueryBuilders;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using AreaType = Artskart3.Core.Domain.Enums.AreaType;
using BasisOfRecord = Artskart3.Core.Domain.Entities.BasisOfRecord;
using Category = Artskart3.Core.Domain.Entities.Category;
using OrganizationType = Artskart3.Core.Domain.Entities.OrganizationType;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Sorteringen av listevisningen. «Low» har den laveste verdien i alle kolonnene. «High» og
/// «HighOlder» har samme høyere verdi, så de skilles på dato med nyeste først i begge
/// retninger. «Blank» mangler verdi, eller har en klienten ikke kjenner, og skal alltid være sist.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class ObservationSortingIntegrationTests : IAsyncLifetime
{
    private const string Prefix = "sorttest";
    private const int GroupLow = 967101;
    private const int GroupHigh = 967102;
    private const int GroupUnknown = 967103;
    private const int TaxonLow = 967201;
    private const int TaxonHigh = 967202;
    private const int TaxonBlank = 967203;
    private const int OrganizationTypeId = 967300;
    private const int AreaLow = 967401;
    private const int AreaHigh = 967402;
    private const int OceanArea = 967403;
    private const string CustomArea = "POLYGON ((0 0, 1 0, 1 1, 0 0))";

    private readonly DatabaseFixture _db;
    private ArtskartDbContext _context = null!;

    private int _low;
    private int _high;
    private int _highOlder;
    private int _blank;
    private int[] _all = [];
    private int[] _locationIds = [];
    private int _historicalAreaId;
    private int[] _categoryIds = [];
    private int[] _basisOfRecordIds = [];

    public ObservationSortingIntegrationTests(DatabaseFixture db) => _db = db;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        _context = new ArtskartDbContext(options);

        await RemoveTestDataAsync();
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await HistoricalAreaSeed.RemoveAsync(_context, _historicalAreaId);
        await RemoveTestDataAsync();
        await _context.DisposeAsync();
    }

    public static TheoryData<ObservationSortColumn> Columns() =>
        new(Enum.GetValues<ObservationSortColumn>().Where(c => c != ObservationSortColumn.Date));

    [Theory]
    [MemberData(nameof(Columns))]
    public async Task GetSortedObservationIds_SortsTheColumnBothWays_WithBlanksLast(ObservationSortColumn column)
    {
        var filter = new ObservationSearchFilterDto { ObservationIds = _all };

        var ascending = await Repository().GetSortedObservationIdsAsync(filter, Sort(column, descending: false));
        var descending = await Repository().GetSortedObservationIdsAsync(filter, Sort(column, descending: true));

        ascending.Should().Equal(_low, _high, _highOlder, _blank);
        descending.Should().Equal(_high, _highOlder, _low, _blank);
    }

    [Fact]
    public async Task GetSortedObservationIds_ByIndividualCount_PutsTextWithoutANumberAfterTheNumbers()
    {
        await _context.Set<ObservationDetail>().Where(d => d.Id == _highOlder)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.IndividualCount, "noen"));
        var filter = new ObservationSearchFilterDto { ObservationIds = _all };

        var ascending = await Repository().GetSortedObservationIdsAsync(filter, Sort(ObservationSortColumn.IndividualCount, descending: false));
        var descending = await Repository().GetSortedObservationIdsAsync(filter, Sort(ObservationSortColumn.IndividualCount, descending: true));

        ascending.Should().Equal(_low, _high, _highOlder, _blank);
        descending.Should().Equal(_high, _low, _highOlder, _blank);
    }

    [Fact]
    public async Task SortedIds_ReadsAtMostTheMaximum()
    {
        var observations = _context.Set<Observation>().Where(o => _all.Contains(o.Id));

        var ids = await ObservationSorting
            .SortedIds(_context, observations, Sort(ObservationSortColumn.Locality, descending: false), 3)
            .ToListAsync();

        ids.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetObservationsPage_KeepsTheOrderOfTheIds()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 2, ResultsPerPage = 1 };

        var page = await Repository().GetObservationsPageAsync([_blank, _low, _highOlder, _high], filter);

        page.Select(o => o.Id).Should().Equal(_low, _highOlder, _high);
        page[0].Collector.Should().Be("Anne", "den viste siden har med listekolonnene");
        page[1].Collector.Should().BeNull("radene etter siden brukes bare til å telle sider");
    }

    /// <summary>Filtrene som finner sidene på hver sin måte i SearchRepository.</summary>
    public static TheoryData<string> FilterPaths() =>
        ["observations", "taxonGroups", "area", "manyAreas", "customArea", "areaAndCustomArea", "historicalArea"];

    [Theory]
    [MemberData(nameof(FilterPaths))]
    public async Task GetOldestObservations_PutsTheOldestFirst_AndUndatedLast(string path)
    {
        var filter = FilterFor(path);

        (await Repository().GetOldestObservationsAsync(filter)).Select(o => o.Id)
            .Should().Equal(_low, _highOlder, _high, _blank);
        (await Repository().GetObservationsAsync(filter)).Select(o => o.Id)
            .Should().Equal(_high, _highOlder, _low, _blank);
    }

    [Theory]
    [MemberData(nameof(FilterPaths))]
    public async Task GetOldestObservations_PagesAcrossTheUndated(string path)
    {
        var filter = FilterFor(path);
        filter.ResultsPerPage = 1;

        filter.PageNumber = 3;
        (await Repository().GetOldestObservationsAsync(filter)).Select(o => o.Id).Should().Equal(_high, _blank);
        filter.PageNumber = 4;
        (await Repository().GetOldestObservationsAsync(filter)).Select(o => o.Id).Should().Equal(_blank);
        filter.PageNumber = 5;
        (await Repository().GetOldestObservationsAsync(filter)).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(FilterPaths))]
    public async Task GetSortedObservationIds_FindsTheSameObservationsAsTheList(string path)
    {
        var ids = await Repository().GetSortedObservationIdsAsync(
            FilterFor(path), Sort(ObservationSortColumn.Locality, descending: false));

        ids.Should().Equal(_low, _high, _highOlder, _blank);
    }

    /// <summary>
    /// Med aktivitet i filteret leses indekstabellen. «Low» mister radene sine der, som funn på
    /// lokasjoner uten område, og skal fortsatt være med.
    /// </summary>
    [Theory]
    [InlineData("observations")]
    [InlineData("area")]
    [InlineData("historicalArea")]
    [InlineData("customArea")]
    public async Task GetSortedObservationIds_WithABehaviorFilter_IncludesLocationsWithoutAreas(string path)
    {
        var filter = FilterFor(path);
        filter.BehaviorIds = [2, 12];
        var sort = Sort(ObservationSortColumn.Locality, descending: false);

        (await Repository().GetSortedObservationIdsAsync(filter, sort)).Should().Equal(_low, _high, _highOlder);

        if (path == "area") return;
        await _context.Set<ObservationEntityIndex>().Where(i => i.ObservationId == _low).ExecuteDeleteAsync();
        (await Repository(locationsWithoutAreas: [_locationIds[1]]).GetSortedObservationIdsAsync(filter, sort))
            .Should().Equal(_low, _high, _highOlder);
    }

    [Fact]
    public async Task GetSortedObservationIds_WithABehaviorFilter_IncludesObservationsWithoutALocation()
    {
        await _context.Set<ObservationEntityIndex>().Where(i => i.ObservationId == _low).ExecuteDeleteAsync();
        await _context.Set<Observation>().Where(o => o.Id == _low)
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.LocationId, (int?)null));
        var filter = new ObservationSearchFilterDto { ObservationIds = _all, BehaviorIds = [2, 12] };

        var ids = await Repository().GetSortedObservationIdsAsync(filter, Sort(ObservationSortColumn.Collector, descending: false));

        ids.Should().Equal(_low, _high, _highOlder);
    }

    private ObservationSearchFilterDto FilterFor(string path) => path switch
    {
        "observations" => new() { ObservationIds = _all },
        "taxonGroups" => new() { TaxonGroupIds = [GroupLow, GroupHigh, GroupUnknown] },
        "area" => new() { OceanAreaIds = [OceanArea.ToString()] },
        "manyAreas" => new() { OceanAreaIds = [.. Enumerable.Range(OceanArea, 70).Select(id => id.ToString())] },
        "customArea" => new() { CustomAreaWkt = CustomArea },
        "areaAndCustomArea" => new() { OceanAreaIds = [OceanArea.ToString()], CustomAreaWkt = CustomArea },
        "historicalArea" => new() { HistoricalAreaIds = [_historicalAreaId] },
        _ => throw new ArgumentOutOfRangeException(nameof(path), path, null),
    };

    private ObservationSortDto Sort(ObservationSortColumn column, bool descending) => new()
    {
        Column = column,
        Descending = descending,
        ValueOrder = column switch
        {
            // Motsatt av ID-ene, og uten verdien til «Blank».
            ObservationSortColumn.RegistrationStatus => [2, 1],
            ObservationSortColumn.Category => [_categoryIds[1], _categoryIds[0]],
            ObservationSortColumn.BasisOfRecord => [_basisOfRecordIds[1], _basisOfRecordIds[0]],
            ObservationSortColumn.Behavior => [12, 2],
            _ => null,
        },
    };

    private SearchRepository Repository(int[]? locationsWithoutAreas = null) => new(
        _context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
        new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(),
        new StubCustomAreaService(new() { [CustomArea] = _locationIds }, locationIdsWithAreas: [.. _locationIds.Except(locationsWithoutAreas ?? [])]));

    private async Task SeedAsync()
    {
        var borrowedTaxon = await _context.Set<Taxon>().AsNoTracking().OrderBy(t => t.Id).FirstAsync();
        var taxonNameId = await _context.Set<TaxonName>().OrderBy(t => t.Id).Select(t => t.Id).FirstAsync();
        _categoryIds = await _context.Set<Category>().OrderBy(c => c.Id).Select(c => c.Id).Take(2).ToArrayAsync();
        _basisOfRecordIds = await _context.Set<BasisOfRecord>().OrderBy(b => b.Id).Select(b => b.Id).Take(3).ToArrayAsync();

        _context.Set<TaxonGroup>().AddRange(
            new TaxonGroup { Id = GroupLow, Name = "Alger" },
            new TaxonGroup { Id = GroupHigh, Name = "Biller" });
        _context.Set<Taxon>().AddRange(
            TestTaxon(TaxonLow, "Alfa beta", "Aas, 1950", "ask", borrowedTaxon),
            TestTaxon(TaxonHigh, "<i>Beta alfa</i>", "(Berg, 1900)", "bjørk", borrowedTaxon),
            TestTaxon(TaxonBlank, null, null, "", borrowedTaxon));
        _context.Set<Area>().AddRange(
            TestArea(AreaType.Municipality, AreaLow, "Alta"), TestArea(AreaType.Municipality, AreaHigh, "Bodø"),
            TestArea(AreaType.County, AreaLow, "Agder"), TestArea(AreaType.County, AreaHigh, "Buskerud"));

        var organizationType = new OrganizationType { Id = OrganizationTypeId, Name = Prefix, Description = Prefix };
        _context.Set<OrganizationType>().Add(organizationType);
        var institutionHigh = TestOrganization("B-institusjon");
        var institutionLow = TestOrganization("A-institusjon");
        var datasetHigh = TestOrganization("B-datasett");
        var datasetLow = TestOrganization("A-datasett");
        _context.Set<Organization>().AddRange(institutionHigh, institutionLow, datasetHigh, datasetLow);

        var locationHigh = TestLocation("Berg");
        var locationLow = TestLocation("Aker");
        var locationBlank = TestLocation(null);
        _context.Set<Location>().AddRange(locationHigh, locationLow, locationBlank);
        await _context.SaveChangesAsync();
        _locationIds = [locationHigh.Id, locationLow.Id, locationBlank.Id];

        var low = TestObservation(new DateTime(2019, 1, 1), GroupLow, TaxonLow, locationLow);
        (low.RegistrationStatusId, low.CategoryId, low.BasisOfRecordId, low.BehaviorId) = (2, _categoryIds[1], _basisOfRecordIds[1], 12);
        (low.CoordinatePrecisionInMeters, low.InstitutionOrgId, low.DatasetOrgId) = (10, institutionLow.Id, datasetLow.Id);

        var high = High(new DateTime(2021, 1, 1));
        var highOlder = High(new DateTime(2020, 1, 1));

        var blank = TestObservation(null, GroupUnknown, TaxonBlank, locationBlank);
        (blank.RegistrationStatusId, blank.BasisOfRecordId) = (3, _basisOfRecordIds[2]);

        Observation High(DateTime date)
        {
            var observation = TestObservation(date, GroupHigh, TaxonHigh, locationHigh);
            observation.RegistrationStatusId = 1;
            observation.CategoryId = _categoryIds[0];
            observation.BasisOfRecordId = _basisOfRecordIds[0];
            observation.BehaviorId = 2;
            observation.CoordinatePrecisionInMeters = 200;
            observation.InstitutionOrgId = institutionHigh.Id;
            observation.DatasetOrgId = datasetHigh.Id;
            return observation;
        }

        Observation TestObservation(DateTime? date, int taxonGroupId, int taxonId, Location location) => new()
        {
            ProxyId = Prefix,
            DateLastModified = DateTime.UtcNow,
            DateTimeRecordImported = DateTime.UtcNow,
            DateTimeRecordProcessed = DateTime.UtcNow,
            DateTimeCollected = date,
            NodeId = 1,
            TaxonId = taxonId,
            MatchedScientificNameId = taxonNameId,
            TaxonGroupId = taxonGroupId,
            LocationId = location.Id,
            ProcessEngineId = 1,
        };

        // Én om gangen, så ID-ene ikke tilfeldigvis gir riktig rekkefølge.
        foreach (var observation in new[] { highOlder, blank, low, high })
        {
            _context.Set<Observation>().Add(observation);
            await _context.SaveChangesAsync();
        }

        (_low, _high, _highOlder, _blank) = (low.Id, high.Id, highOlder.Id, blank.Id);
        _all = [_low, _high, _highOlder, _blank];

        _context.Set<ObservationDetail>().AddRange(
            Detail(low, "Anne", "9 ex"), Detail(high, "Bjarne", "10"), Detail(highOlder, "Bjarne", "10"));
        _context.Set<ObservationEntityIndex>().AddRange(
            new[] { low, high, highOlder, blank }.Select(o => IndexRow(o, AreaType.OceanArea, OceanArea)));
        foreach (var type in new[] { AreaType.Municipality, AreaType.County })
        {
            _context.Set<ObservationEntityIndex>().AddRange(
                IndexRow(low, type, AreaLow), IndexRow(high, type, AreaHigh), IndexRow(highOlder, type, AreaHigh));
        }
        await _context.SaveChangesAsync();

        _historicalAreaId = await HistoricalAreaSeed.AddAsync(_context, "967499", _locationIds);
    }

    private static Taxon TestTaxon(int id, string? scientificName, string? author, string? popularName, Taxon borrowed) => new()
    {
        Id = id,
        TaxonRankId = borrowed.TaxonRankId,
        ExternalTaxonId = id,
        ValidScientificNameId = borrowed.ValidScientificNameId,
        ValidScientificName = scientificName,
        ValidScientificNameAuthorship = author,
        PreferredPopularName = popularName,
        TaxonGroupId = borrowed.TaxonGroupId,
        ExistsInCountry = true,
        ScientificNameIdHiarchy = id.ToString(),
        TaxonIdHiarchy = id.ToString(),
    };

    private static Area TestArea(AreaType type, int fid, string name) => new()
    {
        DocumentId = Prefix,
        Fid = fid.ToString(),
        Name = name,
        AreaTypeId = (int)type,
        ZoomLevel = 2,
        ParentFid = "99",
        SyncDateTime = DateTime.UtcNow,
        Bbox = "bbox",
        TimeStamp = DateTime.UtcNow,
        IsCurrent = true,
    };

    private static Organization TestOrganization(string name) => new()
    {
        Name = name, Code = Prefix, OrganizationTypeId = OrganizationTypeId,
        DateCreated = DateTime.UtcNow, DateModified = DateTime.UtcNow,
    };

    private static Location TestLocation(string? locality) => new()
    {
        LookupId = Prefix, Locality = locality, East = 284_000, North = 6_671_000, NodeId = 1, TimeStamp = DateTime.UtcNow,
    };

    private static ObservationDetail Detail(Observation observation, string collector, string individualCount) => new()
    {
        Id = observation.Id, Collector = collector, IndividualCount = individualCount, AssociatedReferences = "",
    };

    private static ObservationEntityIndex IndexRow(Observation observation, AreaType type, int entityId) => new()
    {
        ObservationId = observation.Id,
        EntityTypeId = (int)type,
        EntityId = entityId,
        TaxonGroupId = observation.TaxonGroupId,
        BasisOfRecordId = observation.BasisOfRecordId,
        RegistrationStatusId = observation.RegistrationStatusId,
        BehaviorId = observation.BehaviorId,
        DateTimeCollected = observation.DateTimeCollected,
        LocationId = observation.LocationId,
    };

    private async Task RemoveTestDataAsync()
    {
        _context.ChangeTracker.Clear();
        var ids = _context.Set<Observation>().Where(o => o.ProxyId == Prefix).Select(o => o.Id);
        await _context.Set<ObservationEntityIndex>().Where(i => ids.Contains(i.ObservationId)).ExecuteDeleteAsync();
        await _context.Set<ObservationDetail>().Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync();
        await _context.Set<Observation>().Where(o => o.ProxyId == Prefix).ExecuteDeleteAsync();
        await _context.Set<Location>().Where(l => l.LookupId == Prefix).ExecuteDeleteAsync();
        await _context.Set<Organization>().Where(o => o.Code == Prefix).ExecuteDeleteAsync();
        await _context.Set<OrganizationType>().Where(t => t.Id == OrganizationTypeId).ExecuteDeleteAsync();
        await _context.Set<Area>().Where(a => a.DocumentId == Prefix).ExecuteDeleteAsync();
        await _context.Set<Taxon>().Where(t => t.Id >= TaxonLow && t.Id <= TaxonBlank).ExecuteDeleteAsync();
        await _context.Set<TaxonGroup>().Where(g => g.Id == GroupLow || g.Id == GroupHigh).ExecuteDeleteAsync();
    }
}
