using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Infrastructure.Persistence.Services;
using Artskart3.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Artskart3.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ISearchRepository, SearchRepository>();
        services.AddScoped<IObservationDetailsRepository, ObservationDetailsRepository>();
        services.AddScoped<INotificationsRepository, NotificationsRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ILookupRepository, LookupRepository>();
        services.AddScoped<IMapLayerRepository, MapLayerRepository>();
        // Add other repositories here
        return services;
    }

    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddSingleton<AreaHierarchyService>();
        services.AddSingleton<IAreaHierarchyService>(sp => sp.GetRequiredService<AreaHierarchyService>());
        services.AddHostedService(sp => sp.GetRequiredService<AreaHierarchyService>());
        services.AddSingleton<TaxonHierarchyService>();
        services.AddSingleton<ITaxonHierarchyService>(sp => sp.GetRequiredService<TaxonHierarchyService>());
        services.AddHostedService(sp => sp.GetRequiredService<TaxonHierarchyService>());
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IObservationDetailsService, ObservationDetailsService>();
        services.AddHttpClient(ObservationMapService.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<IObservationMapService, ObservationMapService>();
        services.AddScoped<INotificationsService, NotificationsService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<IMapLayerService, MapLayerService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddSingleton<IAnonymousUserTokenService, AnonymousUserTokenService>();
        services.AddScoped<ISavedFilterService, SavedFilterService>();
        services.AddScoped<IFilterUsageService, FilterUsageService>();
        services.AddSingleton<ExportColumnRegistry>();
        services.AddScoped<IBlobStorageService, BlobStorageService>();
        services.AddScoped<IAreaCountCacheService, AreaCountCacheService>();
        services.AddScoped<ILocationCountCacheService, LocationCountCacheService>();
        // Leses her så et ødelagt fasettregister stopper oppstarten, ikke første kall.
        _ = FacetCountCacheDimensions.All;
        services.AddScoped<IFacetCountCacheService, FacetCountCacheService>();
        services.AddScoped<IFacetCountService, FacetCountService>();
        services.AddScoped<IFacetAggregationRunner, FacetAggregationRunner>();
        services.AddScoped<IStatisticsService, StatisticsService>();
        // Singleton: taket skal deles av alle forespørslene.
        services.AddSingleton<FacetQueryLimiter>();

        // Polygondatasettet i minnet. Singleton fordi det er ~360 MB som skal
        // bygges én gang, og en egen bakgrunnstjeneste bygger det uten å holde
        // igjen oppstarten.
        services.AddSingleton<IPolygonLocationStore, PolygonLocationStore>();
        services.AddHostedService<PolygonLocationStoreBuilder>();
        // Add other application services here
        return services;
    }

    /// <summary>
    /// Brukes av både API-et og workeren, fordi CSV-eksporten også må kunne filtrere på
    /// matrikkelenhet og egendefinert område. storeLocationLists er CustomArea:StoreLocationLists,
    /// se <see cref="LocationListStore.Enabled"/>.
    /// </summary>
    public static IServiceCollection AddAreaLookupServices(
        this IServiceCollection services, KartverketEiendomOptions options, bool storeLocationLists)
    {
        LocationListStore.Enabled = storeLocationLists;
        services.AddMemoryCache();
        services.AddHttpClient<ICadastralUnitService, CadastralUnitService>(client =>
        {
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        services.AddScoped<ICustomAreaService, CustomAreaService>();
        return services;
    }

    /// <summary>Bare i API-et: funndetaljene er de eneste som viser annoteringer.</summary>
    public static IServiceCollection AddObservationAnnotations(this IServiceCollection services, AnnotationApiOptions options)
    {
        services.AddHttpClient<IObservationAnnotationService, ObservationAnnotationService>(client =>
        {
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        return services;
    }

    /// <summary>
    /// Bare i API-et, se <see cref="LocationsWithoutAreasWarmup"/>. Workeren kjører eksporter,
    /// der noen sekunder ekstra på første egendefinerte område ikke merkes.
    /// </summary>
    public static IServiceCollection AddCustomAreaWarmup(this IServiceCollection services) =>
        services.AddHostedService<LocationsWithoutAreasWarmup>();
}
