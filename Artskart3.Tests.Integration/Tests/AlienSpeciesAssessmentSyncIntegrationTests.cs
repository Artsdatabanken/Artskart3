using System.Data.Common;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Maintenance;
using Artskart3.Infrastructure.Services.AlienSpecies;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Integration.Tests;

[Collection(nameof(DatabaseCollection))]
public class AlienSpeciesAssessmentSyncIntegrationTests : IAsyncLifetime
{
    private readonly DatabaseFixture _db;
    private readonly ProjectionCancellationInterceptor _projectionCancellation = new();
    private ArtskartDbContext _context = null!;
    private Dictionary<int, int?> _originalCategoryCounts = [];
    private readonly List<int> _createdSyncRunIds = [];
    private readonly List<int> _createdObservationIds = [];
    private int _scientificNameId;
    private int _snapshotScientificNameId;
    private int _duplicateTaxonId;

    public AlienSpeciesAssessmentSyncIntegrationTests(DatabaseFixture db)
    {
        _db = db;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x => x.UseNetTopologySuite())
            .AddInterceptors(_projectionCancellation)
            .Options;
        _context = new ArtskartDbContext(options);
    }

    public async Task DisposeAsync()
    {
        if (_createdSyncRunIds.Count > 0)
        {
            await _context.Set<TaxonAssessmentSyncRun>()
                .Where(run => _createdSyncRunIds.Contains(run.Id))
                .ExecuteDeleteAsync();
        }
        if (_scientificNameId > 0)
        {
            await _context.Set<TaxonAssessment>()
                .Where(assessment =>
                    assessment.ScientificNameId == _scientificNameId ||
                    assessment.ScientificNameId == _snapshotScientificNameId)
                .ExecuteDeleteAsync();
        }
        await _context.Set<ObservationEntityIndex>()
            .Where(index => _createdObservationIds.Contains(index.ObservationId))
            .ExecuteDeleteAsync();
        await _context.Observations
            .Where(observation => _createdObservationIds.Contains(observation.Id))
            .ExecuteDeleteAsync();

        if (_duplicateTaxonId > 0)
        {
            await _context.TaxonAssessments
                .Where(assessment => assessment.TaxonId == _duplicateTaxonId)
                .ExecuteDeleteAsync();
            await _context.Taxons
                .Where(taxon => taxon.Id == _duplicateTaxonId)
                .ExecuteDeleteAsync();
        }

        foreach (var (categoryId, count) in _originalCategoryCounts)
        {
            await _context.Categories
                .Where(category => category.Id == categoryId)
                .ExecuteUpdateAsync(update => update.SetProperty(category => category.ObservationCount, count));
        }

        await _context.DisposeAsync();
    }

    [Fact]
    public async Task SynchronizeAsync_PublishesCurrentPrecedenceAndObservationProjection()
    {
        var categoryType = await _context.CategoryTypes.SingleAsync(type => type.Name == "Fremmedart");
        var alienCategory = await _context.Categories
            .SingleAsync(category => category.CategoryTypeId == categoryType.Id && category.Code == "LO");
        var redCategory = await _context.Categories
            .Where(category => category.CategoryType.Name == "Rødliste")
            .FirstAsync();
        var sourceTaxonName = await _context.TaxonNames
            .Include(name => name.Taxon)
            .Where(name => !name.IsDeleted && name.TaxonId.HasValue && name.Taxon != null && !name.Taxon.IsDeleted)
            .FirstAsync();
        var snapshotOnlyTaxonName = await _context.TaxonNames
            .Where(name =>
                !name.IsDeleted &&
                name.TaxonId.HasValue &&
                name.Taxon != null &&
                !name.Taxon.IsDeleted &&
                name.Id != sourceTaxonName.Id &&
                name.TaxonId != sourceTaxonName.TaxonId)
            .FirstAsync();
        var taxon = sourceTaxonName.Taxon!;
        _scientificNameId = sourceTaxonName.Id;
        _snapshotScientificNameId = snapshotOnlyTaxonName.Id;
        _duplicateTaxonId = 2_147_400_000;
        var duplicateTaxon = new Taxon
        {
            Id = _duplicateTaxonId,
            ExternalTaxonId = 0,
            TaxonRankId = taxon.TaxonRankId,
            ParentTaxonId = 0,
            ValidScientificNameId = sourceTaxonName.Id,
            ValidScientificName = taxon.ValidScientificName,
            TaxonGroupId = taxon.TaxonGroupId,
            ExistsInCountry = true,
            ScientificNameIdHiarchy = taxon.ValidScientificNameId.ToString(),
            TaxonIdHiarchy = _duplicateTaxonId.ToString()
        };
        _context.Taxons.Add(duplicateTaxon);
        _context.TaxonAssessments.Add(new TaxonAssessment
        {
            ScientificNameId = 990_000_004,
            TaxonId = _duplicateTaxonId,
            CategoryTypeId = categoryType.Id,
            CategoryId = alienCategory.Id,
            Area = "N",
            ExternalAssessmentId = "101",
            Source = TaxonAssessmentSource.Current,
            AssessmentUrl = "https://lister.artsdatabanken.no/arter/fremmedartslista/101",
            LastSeenAt = DateTime.UtcNow.AddDays(-7),
            IsEffective = true
        });
        _originalCategoryCounts = await _context.Categories
            .Where(category => category.CategoryTypeId == categoryType.Id)
            .ToDictionaryAsync(category => category.Id, category => category.ObservationCount);

        var observationId = await SeedObservationIndexAsync(taxon, sourceTaxonName.Id, redCategory.Id, null, 1);
        var unassessedObservationId = await SeedObservationIndexAsync(
            duplicateTaxon, sourceTaxonName.Id, redCategory.Id, alienCategory.Id, 2);
        var previouslyUnassessedObservationId = await SeedObservationIndexAsync(
            taxon, sourceTaxonName.Id, redCategory.Id, 0, 3);

        var client = new StubAlienSpeciesAssessmentClient(
            [new CurrentAlienSpeciesAssessment(
                101,
                "N",
                "LO",
                new AlienSpeciesScientificNameInformation(990_000_003),
                [new AlienSpeciesPreviousAssessment(2023, "2023")])],
            [
                new AlienSpeciesAssessment2023(
                    2023,
                    "N",
                    new AlienSpeciesScientificName(sourceTaxonName.Id),
                    "HI"),
                new AlienSpeciesAssessment2023(
                    2024,
                    "N",
                    new AlienSpeciesScientificName(snapshotOnlyTaxonName.Id),
                    "NR")
            ]);
        var service = new AlienSpeciesAssessmentSyncService(
            _context,
            client,
            Options.Create(new AlienSpeciesAssessmentOptions
            {
                IndexProjectionBatchSize = 1,
                IndexZeroProjectionBatchSize = 1,
                IndexProjectionCommandTimeoutSeconds = 60,
                ResetAssessmentsBeforeSync = true
            }),
            NullLogger<AlienSpeciesAssessmentSyncService>.Instance);

        var run = await service.SynchronizeAsync();
        _createdSyncRunIds.Add(run!.Id);

        var observation = await _context.Observations.AsNoTracking()
            .SingleAsync(item => item.Id == observationId);
        var assessments = await _context.TaxonAssessments.AsNoTracking()
            .Where(item =>
                !item.IsDeleted &&
                (item.ScientificNameId == sourceTaxonName.Id ||
                 item.ScientificNameId == snapshotOnlyTaxonName.Id))
            .ToListAsync();
        observation.CategoryId.Should().Be(redCategory.Id);
        (await ReadProjectedCategoryAsync(observationId)).Should().Be(alienCategory.Id);
        (await ReadProjectedCategoryAsync(unassessedObservationId)).Should().Be(0);
        (await ReadProjectedCategoryAsync(previouslyUnassessedObservationId)).Should().Be(alienCategory.Id);
        assessments.Should().HaveCount(3);
        var currentAssessment = assessments.Single(item => item.Source == TaxonAssessmentSource.Current);
        currentAssessment.TaxonId.Should().Be(taxon.Id);
        currentAssessment
            .ScientificNameId.Should().Be(_scientificNameId);
        currentAssessment.AssessmentUrl.Should().Be(
            "https://lister.artsdatabanken.no/arter/fremmedartslista/101");
        var updatedCategory = await _context.Categories.AsNoTracking()
            .SingleAsync(category => category.Id == alienCategory.Id);
        updatedCategory.ObservationCount.Should().BeGreaterThanOrEqualTo(1);
        await using (var importCountRefresh = await _context.Database.BeginTransactionAsync())
        {
            await _context.Database.ExecuteSqlRawAsync(ObservationCountSql.Targets.Single(t => t.Table == "Category").Sql);
            var afterImport = await _context.Categories.AsNoTracking().SingleAsync(c => c.Id == alienCategory.Id);
            afterImport.ObservationCount.Should().Be(updatedCategory.ObservationCount);
            await importCountRefresh.RollbackAsync();
        }
        assessments.Where(item => item.IsEffective).Should().HaveCount(2);
        var snapshotAssessment = assessments.Single(
            item =>
                item.Source == TaxonAssessmentSource.Snapshot2023 &&
                item.ScientificNameId == snapshotOnlyTaxonName.Id);
        snapshotAssessment.AssessmentUrl.Should().Be(
            "https://lister.artsdatabanken.no/fremmedartslista/2023/2024");

        var weeklyClient = new StubAlienSpeciesAssessmentClient(
            [new CurrentAlienSpeciesAssessment(
                101,
                "N",
                "LO",
                new AlienSpeciesScientificNameInformation(990_000_005),
                [new AlienSpeciesPreviousAssessment(2023, "2023")])],
            []);
        var weeklyService = new AlienSpeciesAssessmentSyncService(
            _context,
            weeklyClient,
            Options.Create(new AlienSpeciesAssessmentOptions()),
            NullLogger<AlienSpeciesAssessmentSyncService>.Instance);

        var weeklyRun = await weeklyService.SynchronizeAsync();
        _createdSyncRunIds.Add(weeklyRun!.Id);

        var continuityAssessment = await _context.TaxonAssessments.AsNoTracking()
            .Where(assessment =>
                !assessment.IsDeleted &&
                assessment.Source == TaxonAssessmentSource.Current &&
                assessment.ExternalAssessmentId == "101")
            .SingleAsync();
        continuityAssessment.TaxonId.Should().Be(taxon.Id);
        continuityAssessment.ScientificNameId.Should().Be(sourceTaxonName.Id);
    }

    [Fact]
    public async Task SynchronizeAsync_RetryProjectsFallbackAfterCancelledAssessmentMove()
    {
        var source = await _context.TaxonNames.Include(n => n.Taxon)
            .FirstAsync(n => !n.IsDeleted && n.Taxon != null && !n.Taxon.IsDeleted);
        var destination = await _context.TaxonNames
            .FirstAsync(n => !n.IsDeleted && n.Taxon != null && !n.Taxon.IsDeleted && n.TaxonId != source.TaxonId);
        _scientificNameId = source.Id;
        _snapshotScientificNameId = destination.Id;
        var categories = await _context.Categories
            .Where(c => c.CategoryType.Name == "Fremmedart")
            .ToDictionaryAsync(c => c.Code);
        var oldCategory = categories["LO"];
        var fallbackCategory = categories["HI"];
        _originalCategoryCounts = categories.Values.ToDictionary(c => c.Id, c => c.ObservationCount);

        var snapshot = new TaxonAssessment
        {
            TaxonId = source.TaxonId!.Value,
            ScientificNameId = source.Id,
            CategoryTypeId = fallbackCategory.CategoryTypeId,
            CategoryId = fallbackCategory.Id,
            Area = "N",
            Source = TaxonAssessmentSource.Snapshot2023,
            ExternalAssessmentId = "2023"
        };
        _context.TaxonAssessments.Add(snapshot);
        await _context.SaveChangesAsync();
        _context.TaxonAssessments.Add(new TaxonAssessment
        {
            TaxonId = source.TaxonId.Value,
            ScientificNameId = source.Id,
            CategoryTypeId = oldCategory.CategoryTypeId,
            CategoryId = oldCategory.Id,
            Area = "N",
            Source = TaxonAssessmentSource.Current,
            ExternalAssessmentId = "101",
            IsEffective = true
        });
        var observationId = await SeedObservationIndexAsync(source.Taxon!, source.Id, oldCategory.Id, oldCategory.Id, 1);

        var client = new StubAlienSpeciesAssessmentClient(
            [new CurrentAlienSpeciesAssessment(101, "N", "LO", new AlienSpeciesScientificNameInformation(destination.Id), [])],
            [new AlienSpeciesAssessment2023(2023, "N", new AlienSpeciesScientificName(source.Id), "HI")]);
        var service = new AlienSpeciesAssessmentSyncService(
            _context, client, Options.Create(new AlienSpeciesAssessmentOptions()),
            NullLogger<AlienSpeciesAssessmentSyncService>.Instance);
        var lastRunId = await _context.TaxonAssessmentSyncRuns.MaxAsync(r => (int?)r.Id) ?? 0;
        using var cancellation = new CancellationTokenSource();
        _projectionCancellation.CancelBeforeProjection = cancellation;

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SynchronizeAsync(cancellation.Token));

            var failedRun = await _context.TaxonAssessmentSyncRuns.AsNoTracking().SingleAsync(r => r.Id > lastRunId);
            failedRun.Status.Should().Be(TaxonAssessmentSyncStatus.Failed);
            (await _context.TaxonAssessments.AsNoTracking().SingleAsync(a => a.Id == snapshot.Id))
                .IsEffective.Should().BeTrue();
            (await ReadProjectedCategoryAsync(observationId)).Should().Be(oldCategory.Id);

            var retry = await service.SynchronizeAsync();

            retry!.Status.Should().Be(TaxonAssessmentSyncStatus.Succeeded);
            (await ReadProjectedCategoryAsync(observationId)).Should().Be(fallbackCategory.Id);
            (await _context.Categories.AsNoTracking().SingleAsync(c => c.Id == fallbackCategory.Id))
                .ObservationCount.Should().BeGreaterThanOrEqualTo(1);
        }
        finally
        {
            _createdSyncRunIds.AddRange(await _context.TaxonAssessmentSyncRuns
                .Where(r => r.Id > lastRunId).Select(r => r.Id).ToListAsync());
        }
    }

    private Task<int?> ReadProjectedCategoryAsync(int observationId) =>
        _context.Set<ObservationEntityIndex>()
            .Where(index => index.ObservationId == observationId)
            .Select(index => index.AlienSpeciesCategoryId)
            .SingleAsync();

    private async Task<int> SeedObservationIndexAsync(
        Taxon taxon, int scientificNameId, int categoryId, int? alienCategoryId, int hashCode)
    {
        var basisOfRecord = await _context.BasisOfRecords.FirstAsync();
        var observation = new Observation
        {
            DateLastModified = DateTime.UtcNow,
            DateTimeRecordImported = DateTime.UtcNow,
            DateTimeRecordProcessed = DateTime.UtcNow,
            NodeId = 1,
            TaxonId = taxon.Id,
            MatchedScientificNameId = scientificNameId,
            TaxonGroupId = taxon.TaxonGroupId,
            CategoryId = categoryId,
            BasisOfRecordId = basisOfRecord.Id,
            Latitude = 60,
            Longitude = 10,
            East = 100,
            North = 100,
            HashCode = hashCode,
            ProcessEngineId = 1
        };
        _context.Observations.Add(observation);
        await _context.SaveChangesAsync();
        _createdObservationIds.Add(observation.Id);
        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = observation.Id,
            EntityTypeId = 1,
            EntityId = 1,
            TaxonGroupId = taxon.TaxonGroupId,
            CategoryId = categoryId,
            AlienSpeciesCategoryId = alienCategoryId,
            BasisOfRecordId = basisOfRecord.Id,
            RegistrationStatusId = 1
        });
        await _context.SaveChangesAsync();
        return observation.Id;
    }

    private sealed class ProjectionCancellationInterceptor : DbCommandInterceptor
    {
        public CancellationTokenSource? CancelBeforeProjection { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (CancelBeforeProjection is { } source &&
                command.CommandText.Contains("SET idx.AlienSpeciesCategoryId", StringComparison.Ordinal))
            {
                CancelBeforeProjection = null;
                source.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class StubAlienSpeciesAssessmentClient(
        IReadOnlyList<CurrentAlienSpeciesAssessment> current,
        IReadOnlyList<AlienSpeciesAssessment2023> snapshot) : IAlienSpeciesAssessmentClient
    {
        public Task<TaxonAssessmentFetchResult<CurrentAlienSpeciesAssessment>> GetCurrentAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TaxonAssessmentFetchResult<CurrentAlienSpeciesAssessment>(current, 1));

        public Task<TaxonAssessmentFetchResult<AlienSpeciesAssessment2023>> GetSnapshot2023Async(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TaxonAssessmentFetchResult<AlienSpeciesAssessment2023>(snapshot, 1));
    }
}
