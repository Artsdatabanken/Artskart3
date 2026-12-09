using System.Text.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Persistence.QueryBuilders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Artskart3.Infrastructure.Persistence.Services;

/// <summary>
/// API-side implementasjon av IExportService.
/// Håndterer opprettelse og administrasjon av eksportjobber i databasen.
/// Selve CSV-genereringen gjøres av workeren.
/// </summary>
public class ExportService : IExportService
{
    private readonly IArtsKartDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly ExportColumnRegistry _columnRegistry;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly ICadastralUnitService _cadastralUnits;
    private readonly ICustomAreaService _customAreas;
    private readonly IAnonymousUserTokenService _anonymousUserTokens;

    public ExportService(
        IArtsKartDbContext context,
        IConfiguration configuration,
        ExportColumnRegistry columnRegistry,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        IAnonymousUserTokenService anonymousUserTokens)
    {
        _context = context;
        _configuration = configuration;
        _columnRegistry = columnRegistry;
        _taxonHierarchy = taxonHierarchy;
        _cadastralUnits = cadastralUnits;
        _customAreas = customAreas;
        _anonymousUserTokens = anonymousUserTokens;
    }

    public Task<IReadOnlyList<ExportColumnDefinition>> GetAvailableColumnsAsync()
    {
        return Task.FromResult(_columnRegistry.GetAllColumns());
    }

    public async Task<ExportSummaryDto> GetExportSummaryAsync(ObservationSearchFilterDto filter, List<string> columns, string? name, CancellationToken cancellationToken)
    {
        var query = await BuildFilteredQueryAsync(filter, cancellationToken);
        var count = await query.CountAsync(cancellationToken);

        var softLimit = _configuration.GetValue("CsvExport:Limits:SoftRowLimit", 50_000);
        var hardLimit = _configuration.GetValue("CsvExport:Limits:HardRowLimit", 100_000);

        // Målt på en ekte eksport med standardsettet (68 kolonner, 4 416 rader):
        // 1 192 byte per rad, altså ~18 byte per kolonne medregnet skilletegn. Store
        // polygoner kan gjøre filen større; punktgeometrier gjorde det ikke.
        const int bytesPerColumn = 18;
        var selectedCount = columns.Count > 0 ? columns.Count : _columnRegistry.GetDefaultColumnNames().Count;
        var estimatedSize = (long)count * selectedCount * bytesPerColumn;

        return new ExportSummaryDto
        {
            TotalRows = count,
            EstimatedFileSizeBytes = estimatedSize,
            ExceedsSoftLimit = count > softLimit,
            ExceedsHardLimit = count > hardLimit,
            ExportName = SanitizeExportName(name),
            HardLimit = hardLimit
        };
    }

    private static string SanitizeExportName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "eksport";

        var sanitized = new string(name
            .Replace(' ', '-')
            .Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')
            .ToArray());

        return string.IsNullOrEmpty(sanitized) ? "eksport" : sanitized;
    }

    public async Task<StartExportResponseDto> StartExportAsync(Guid? authenticatedUserId, string? anonymousToken, ObservationSearchFilterDto filter, List<string> columns, string? name, CancellationToken cancellationToken)
    {
        var isAnonymous = !authenticatedUserId.HasValue;
        var userId = authenticatedUserId ?? await _anonymousUserTokens.GetUserIdAsync(anonymousToken, cancellationToken);
        var hardLimit = _configuration.GetValue("CsvExport:Limits:HardRowLimit", 100_000);
        var maxConcurrent = isAnonymous
            ? _configuration.GetValue("CsvExport:Limits:MaxConcurrentAnonymousPerUser", 1)
            : _configuration.GetValue("CsvExport:Limits:MaxConcurrentPerUser", 3);

        // Sjekk tidlig for å unngå den kostbare filterspørringen når grensen allerede
        // er nådd. Antall sjekkes på nytt under en database-lås før jobben lagres.
        var activeJobCutoffHours = _configuration.GetValue("CsvExport:Limits:ActiveJobCutoffHours", 24);
        var activeJobCutoff = DateTime.UtcNow.AddHours(-activeJobCutoffHours);

        if (userId is { } existingOwner && await CountActiveJobsAsync(existingOwner, activeJobCutoff, cancellationToken) >= maxConcurrent)
            throw CreateConcurrencyLimitException(maxConcurrent, isAnonymous);

        // Anonyme ID-er er gratis å lage, så grensen per ID stopper ikke en klient som
        // fyller køen. Er køen allerede lang, avvises anonyme starter, slik at innloggede
        // brukere ikke må vente bak dem.
        if (isAnonymous)
        {
            var maxPendingJobs = _configuration.GetValue("CsvExport:Limits:MaxPendingJobsForAnonymousStart", 10);
            var pendingJobCount = await _context.Set<CsvExportJob>()
                .CountAsync(j => j.Status == CsvExportStatus.Pending && j.CreatedAt >= activeJobCutoff, cancellationToken);

            if (pendingJobCount >= maxPendingJobs)
                throw new InvalidOperationException(
                    "Eksportkøen er full akkurat nå. Prøv igjen om litt, eller logg inn for å eksportere.");
        }

        // Sjekk hard limit uten full COUNT — stopp tidlig hvis rad N+1 finnes
        var query = await BuildFilteredQueryAsync(filter, cancellationToken);
        var exceedsLimit = await query.OrderBy(o => o.Id).Skip(hardLimit).AnyAsync(cancellationToken);

        if (exceedsLimit)
            throw new InvalidOperationException(
                $"Antall rader overstiger grensen ({hardLimit}). Bruk summary-endepunktet for nøyaktig antall.");

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        if (userId is { } owner)
        {
            if (!await ExportOwnerLock.TryAcquireAsync(_context, owner, cancellationToken))
                throw new InvalidOperationException("En annen eksportendring pågår. Prøv igjen.");

            // Sesjonen kan ha blitt slettet mens filteret ble sjekket.
            if (isAnonymous && await _anonymousUserTokens.GetUserIdAsync(anonymousToken, cancellationToken) != owner)
                userId = null;
        }

        if (userId is { } lockedOwner && await CountActiveJobsAsync(lockedOwner, activeJobCutoff, cancellationToken) >= maxConcurrent)
            throw CreateConcurrencyLimitException(maxConcurrent, isAnonymous);

        string? newToken = null;
        if (!userId.HasValue)
            (userId, newToken) = _anonymousUserTokens.AddSession();

        var job = new CsvExportJob
        {
            UserId = userId.Value,
            Name = name?.Trim(),
            Status = CsvExportStatus.Pending,
            FilterJson = JsonSerializer.Serialize(filter),
            SelectedColumns = JsonSerializer.Serialize(columns),
        };

        _context.Set<CsvExportJob>().Add(job);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new StartExportResponseDto(job.Id, newToken);
    }

    private Task<int> CountActiveJobsAsync(Guid userId, DateTime cutoff, CancellationToken cancellationToken)
    {
        return _context.Set<CsvExportJob>()
            .CountAsync(j => j.UserId == userId &&
                j.CreatedAt >= cutoff &&
                (j.Status == CsvExportStatus.Pending || j.Status == CsvExportStatus.Processing), cancellationToken);
    }

    private static InvalidOperationException CreateConcurrencyLimitException(int maxConcurrent, bool isAnonymous)
    {
        var userType = isAnonymous ? "anonym bruker" : "bruker";
        return new InvalidOperationException(
            $"Maks {maxConcurrent} samtidige eksportjobber per {userType}. " +
            "Vent til en av dem er ferdig, eller avbryt en av dem i Mitt Artskart.");
    }

    public async Task<CsvExportJobDto?> GetJobStatusAsync(int jobId, Guid userId, CancellationToken cancellationToken)
    {
        var job = await _context.Set<CsvExportJob>()
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.UserId == userId, cancellationToken);

        return job == null ? null : MapToDto(job);
    }

    public async Task<bool> CancelExportAsync(int jobId, Guid userId, CancellationToken cancellationToken)
    {
        // Atomisk oppdatering — unngår at workeren overskriver Complete med Cancelled
        var updated = await _context.Set<CsvExportJob>()
            .Where(j => j.Id == jobId && j.UserId == userId &&
                   (j.Status == CsvExportStatus.Pending || j.Status == CsvExportStatus.Processing))
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, CsvExportStatus.Cancelled)
                .SetProperty(j => j.CompletedAt, DateTime.UtcNow),
                cancellationToken);

        return updated > 0;
    }

    public async Task<string?> GetCsvBlobPathAsync(int jobId, Guid userId, CancellationToken cancellationToken)
    {
        var job = await _context.Set<CsvExportJob>()
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.UserId == userId, cancellationToken);

        if (job?.Status != CsvExportStatus.Complete || string.IsNullOrEmpty(job.BlobPath))
            return null;

        if (job.ExpiresAt.HasValue && job.ExpiresAt.Value < DateTime.UtcNow)
            return null;

        return job.BlobPath;
    }

    public async Task<string?> GetExcelBlobPathAsync(int jobId, Guid userId, CancellationToken cancellationToken)
    {
        var job = await _context.Set<CsvExportJob>()
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.UserId == userId, cancellationToken);

        if (job?.Status != CsvExportStatus.Complete || string.IsNullOrEmpty(job.ExcelBlobPath))
            return null;

        if (job.ExpiresAt.HasValue && job.ExpiresAt.Value < DateTime.UtcNow)
            return null;

        return job.ExcelBlobPath;
    }

    public async Task<List<CsvExportJobDto>> GetUserExportHistoryAsync(Guid userId, CancellationToken cancellationToken)
    {
        var jobs = await _context.Set<CsvExportJob>()
            .AsNoTracking()
            .Where(j => j.UserId == userId)
            .OrderByDescending(j => j.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        return jobs.Select(MapToDto).ToList();
    }

    public async Task<int> ClaimAnonymousExportsAsync(Guid userId, string anonymousToken, CancellationToken cancellationToken)
    {
        if (await _anonymousUserTokens.GetUserIdAsync(anonymousToken, cancellationToken) is not { } anonymousUserId
            || userId == anonymousUserId)
            return 0;

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        if (!await ExportOwnerLock.TryAcquireAsync(_context, anonymousUserId, cancellationToken))
            throw new InvalidOperationException("En annen eksportendring pågår. Prøv igjen.");

        if (!await _anonymousUserTokens.TryRevokeSessionAsync(anonymousToken, anonymousUserId, cancellationToken))
            return 0;

        var claimedCount = await _context.Set<CsvExportJob>()
            .Where(j => j.UserId == anonymousUserId)
            .ExecuteUpdateAsync(update => update.SetProperty(j => j.UserId, userId), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return claimedCount;
    }

    private Task<IQueryable<Observation>> BuildFilteredQueryAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken)
    {
        var query = _context.Set<Observation>().AsNoTracking();
        return ObservationQueryBuilder.ApplyFiltersAsync(_context, _taxonHierarchy, _cadastralUnits, _customAreas, query, filter, cancellationToken);
    }

    private static CsvExportJobDto MapToDto(CsvExportJob job) => new()
    {
        Id = job.Id,
        Name = job.Name,
        FileName = $"{job.Id}-{SanitizeExportName(job.Name)}",
        Status = job.Status,
        TotalRows = job.TotalRows,
        RowsProcessed = job.RowsProcessed,
        FileSize = job.FileSize,
        HasExcel = !string.IsNullOrEmpty(job.ExcelBlobPath),
        CreatedAt = job.CreatedAt,
        StartedAt = job.StartedAt,
        CompletedAt = job.CompletedAt,
        ExpiresAt = job.ExpiresAt,
        ErrorMessage = job.ErrorMessage
    };
}
