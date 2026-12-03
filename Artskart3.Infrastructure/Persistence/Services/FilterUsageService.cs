using System.Data;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Persistence.Services;

public class FilterUsageService(
    IArtsKartDbContext context,
    TimeProvider timeProvider,
    int maxRowsPerDay = FilterUsageService.MaxRowsPerDay) : IFilterUsageService
{
    /// <summary>Nye kombinasjoner over dette telles ikke den dagen; de som alt har en rad, telles videre.</summary>
    public const int MaxRowsPerDay = 5_000;

    public async Task RecordAsync(IObservationFilter? filter, bool used, CancellationToken cancellationToken = default)
    {
        var day = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        // varchar som kolonnen: en nvarchar-parameter ville gjort om kolonnen i stedet for å søke i nøkkelen.
        var filterTypes = new SqlParameter("@filterTypes", SqlDbType.VarChar, ObservationFilterTypes.MaxLength)
        {
            Value = ObservationFilterTypes.Of(filter),
        };
        var applied = used ? 0 : 1;
        var usedCount = used ? 1 : 0;

        // HOLDLOCK: uten den kan to samtidige kall for en ny rad begge forsøke å sette den inn.
        await context.Database.ExecuteSqlAsync($"""
            MERGE dbo.FilterUsage WITH (HOLDLOCK) AS target
            USING (SELECT {day} AS Day, {filterTypes} AS FilterTypes,
                          (SELECT COUNT(*) FROM dbo.FilterUsage WHERE Day = {day}) AS RowsThatDay) AS source
                ON target.Day = source.Day AND target.FilterTypes = source.FilterTypes
            WHEN MATCHED THEN
                UPDATE SET AppliedCount = target.AppliedCount + {applied}, UsedCount = target.UsedCount + {usedCount}
            WHEN NOT MATCHED AND source.RowsThatDay < {maxRowsPerDay} THEN
                INSERT (Day, FilterTypes, AppliedCount, UsedCount)
                VALUES (source.Day, source.FilterTypes, {applied}, {usedCount});
            """, cancellationToken);
    }
}
