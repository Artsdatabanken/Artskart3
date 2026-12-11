using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Tests.Integration.Fixtures;

/// <summary>
/// Historiske kommuner med lokasjonene koblet til seg i LocationAreas, slik importen kobler
/// dem. Fid-en skiller testenes områder fra hverandre og finner rester etter en avbrutt
/// kjøring.
/// </summary>
internal static class HistoricalAreaSeed
{
    public static async Task<int> AddAsync(ArtskartDbContext context, string fid, params int[] locationIds)
    {
        foreach (var rest in await context.Set<Area>().Where(a => a.Fid == fid && !a.IsCurrent).Select(a => a.Id).ToListAsync())
            await RemoveAsync(context, rest);

        var area = new Area
        {
            DocumentId = Guid.NewGuid().ToString("N"),
            Fid = fid,
            Name = $"Historisk testområde {fid}",
            AreaTypeId = 1,
            ZoomLevel = 2,
            ParentFid = "99",
            SyncDateTime = DateTime.UtcNow,
            Bbox = "bbox",
            TimeStamp = new DateTime(2019, 1, 29),
            IsCurrent = false,
        };
        context.Set<Area>().Add(area);
        await context.SaveChangesAsync();

        context.Set<Dictionary<string, object>>("LocationArea").AddRange(locationIds.Select(locationId =>
            new Dictionary<string, object> { ["AreaId"] = area.Id, ["LocationId"] = locationId }));
        await context.SaveChangesAsync();
        return area.Id;
    }

    public static async Task RemoveAsync(ArtskartDbContext context, int areaId)
    {
        await context.Set<Dictionary<string, object>>("LocationArea")
            .Where(la => EF.Property<int>(la, "AreaId") == areaId).ExecuteDeleteAsync();
        await context.Set<Area>().Where(a => a.Id == areaId).ExecuteDeleteAsync();
    }
}
