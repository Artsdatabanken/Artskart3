using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Services;

/// <summary>
/// Fremmedartskategoriene, lastet én gang ved oppstart. De opprettes bare av
/// migreringer, og synkroniseringen av vurderingene legger aldri til nye.
/// </summary>
public sealed class AlienSpeciesCategoryLookup(
    IServiceScopeFactory scopeFactory,
    ILogger<AlienSpeciesCategoryLookup> logger) : IAlienSpeciesCategoryLookup, IHostedService
{
    private const string CategoryTypeName = "Fremmedart";

    private IReadOnlyDictionary<int, AlienSpeciesCategoryInfo>? _categories;

    public IReadOnlyDictionary<int, AlienSpeciesCategoryInfo> Categories =>
        _categories ?? throw new InvalidOperationException("AlienSpeciesCategoryLookup er ikke initialisert.");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IArtsKartDbContext>();
        _categories = await LoadAsync(context, cancellationToken);
        logger.LogInformation("Lastet {Count} fremmedartskategorier", _categories.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static async Task<IReadOnlyDictionary<int, AlienSpeciesCategoryInfo>> LoadAsync(
        IArtsKartDbContext context, CancellationToken cancellationToken) =>
        await Query(context).ToDictionaryAsync(row => row.Id, row => row.Info, cancellationToken);

    /// <summary>
    /// Leser kategoriene fra <paramref name="context"/> første gang de trengs. Reserve
    /// der tjenesten ikke er registrert, som når tester lager repositoriene selv.
    /// </summary>
    public static IAlienSpeciesCategoryLookup FromDatabase(IArtsKartDbContext context) =>
        new DatabaseLookup(context);

    private static IQueryable<(int Id, AlienSpeciesCategoryInfo Info)> Query(IArtsKartDbContext context) =>
        context.Set<Category>().AsNoTracking()
            .Where(category => category.CategoryType.Name == CategoryTypeName)
            .Select(category => new ValueTuple<int, AlienSpeciesCategoryInfo>(
                category.Id, new AlienSpeciesCategoryInfo(category.Name, category.Code)));

    private sealed class DatabaseLookup(IArtsKartDbContext context) : IAlienSpeciesCategoryLookup
    {
        private IReadOnlyDictionary<int, AlienSpeciesCategoryInfo>? _categories;

        public IReadOnlyDictionary<int, AlienSpeciesCategoryInfo> Categories =>
            _categories ??= Query(context).ToDictionary(row => row.Id, row => row.Info);
    }
}
