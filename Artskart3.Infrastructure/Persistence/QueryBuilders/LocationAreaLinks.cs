using Artskart3.Core.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Persistence.QueryBuilders;

/// <summary>
/// Radene i LocationAreas, som er koblingstabellen bak Location.Areas og ikke har egen
/// entitetsklasse.
/// </summary>
internal static class LocationAreaLinks
{
    public const string AreaId = "AreaId";
    public const string LocationId = "LocationId";

    public static IQueryable<Dictionary<string, object>> All(IArtsKartDbContext context) =>
        context.Set<Dictionary<string, object>>("LocationArea");

    public static IQueryable<int> LocationIdsIn(IArtsKartDbContext context, int[] areaIds) =>
        All(context)
            .Where(la => areaIds.Contains(EF.Property<int>(la, AreaId)))
            .Select(la => EF.Property<int>(la, LocationId));
}
