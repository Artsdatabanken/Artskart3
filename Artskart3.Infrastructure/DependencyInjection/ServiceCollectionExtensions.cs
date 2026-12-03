using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Maintenance;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Artskart3.Infrastructure.Cache;
using Artskart3.Infrastructure.Import;
using Artskart3.Infrastructure.Import.Writing;
using Artskart3.Infrastructure.Maintenance;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Infrastructure.Persistence.Services;
using Artskart3.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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
        services.AddSingleton<AlienSpeciesCategoryLookup>();
        services.AddSingleton<IAlienSpeciesCategoryLookup>(sp => sp.GetRequiredService<AlienSpeciesCategoryLookup>());
        services.AddHostedService(sp => sp.GetRequiredService<AlienSpeciesCategoryLookup>());
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IObservationDetailsService, ObservationDetailsService>();
        services.AddHttpClient(ObservationMapService.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<IObservationMapService, ObservationMapService>();
        services.AddScoped<INotificationsService, NotificationsService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<IMapLayerService, MapLayerService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IAnonymousUserTokenService, AnonymousUserTokenService>();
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
    /// Lesestien mot Artskart 2s cache-database. Egen kontekst og egen
    /// tilkoblingsstreng (<c>ConnectionStrings:ArtskartCache</c>) fordi cachen er en
    /// annen database med en annen eier — den skal leses, aldri skrives.
    ///
    /// Registreres bare der den brukes, altså i Artskart3.Workers. API-et har ingenting
    /// å gjøre i cachen.
    /// </summary>
    public static IServiceCollection AddCacheReader(this IServiceCollection services, string? connectionString)
    {
        services.AddDbContext<ArtskartCacheDbContext>(options =>
        {
            options.UseSqlServer(connectionString, sql => sql.CommandTimeout(600));

            // Cache-skjemaet eies av EF6-modellen i Artskart 2 og er ikke under
            // migrasjonskontroll her. Uten dette advarer EF om ventende
            // modellendringer for en kontekst som aldri skal migrere noe.
            options.ConfigureWarnings(w =>
                w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });

        services.AddScoped<ICacheRecordReader, CacheRecordReader>();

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
    /// Tolkningstjenestene importen bruker.
    ///
    /// Alle er singleton fordi de holder referansedata i minnet: 4 224
    /// områdegeometrier (319 MB) og hele taksonomien (152 756 taksoner, 228 639 navn).
    /// Oppslagene leser fra indeksbasen én gang, ved første bruk — en worker som ikke
    /// importerer betaler ingenting.
    /// </summary>
    /// <param name="services">Beholderen.</param>
    /// <param name="importOptions">
    /// Importinnstillingene, hvis de er kjent paa registreringstidspunktet. Trengs bare
    /// for annotasjonskilden, som maa avgjores her og ikke ved oppslag — se merknaden
    /// under. Utelates den, kjorer importen uten annotasjoner.
    /// </param>
    public static IServiceCollection AddImportServices(
        this IServiceCollection services, ImportOptions? importOptions = null)
    {
        // Transformasjonene bufres statisk og er tråd-trygge etter opprettelse.
        services.AddSingleton<ICoordinateTransformer, ProjNetCoordinateTransformer>();

        // Geografitjenesten holder 4 224 områdegeometrier i minnet og må derfor være
        // singleton — én kopi per prosess, lastet ved første oppslag.
        services.AddSingleton<IAreaGeometrySource, EfAreaGeometrySource>();
        // Innstillingene sendes med fordi CurrentAreasOnly avgjør om oppslaget
        // filtrerer. Er de ikke kjent her, faller tjenesten tilbake på Artskart 2s
        // oppførsel: ingen filtrering.
        services.AddSingleton<IGeographyService>(sp => new GeographyService(
            sp.GetRequiredService<IAreaGeometrySource>(),
            sp.GetRequiredService<ICoordinateTransformer>(),
            sp.GetRequiredService<ILogger<GeographyService>>(),
            importOptions));

        // Navneoppslaget holder hele taksonomien i minnet og er singleton av samme
        // grunn som geografitjenesten.
        services.AddSingleton<ITaxonomySource, EfTaxonomySource>();
        services.AddSingleton<ITaxonNameResolver, TaxonNameResolver>();

        // 15 rader, lastet ved første bruk.
        services.AddSingleton<ICategoryLookup, EfCategoryLookup>();

        // Sensitive arter (fase 8, plan 4.10). Rutenettjenesten holder opptil 118 128
        // rutegeometrier i minnet og er singleton av samme grunn som geografitjenesten.
        //
        services.AddSingleton<ISensitiveSpeciesRules, SensitiveSpeciesRules>();
        services.AddSingleton<IMaskingGridSource, EfMaskingGridSource>();
        services.AddSingleton<IMaskingGridService, MaskingGridService>();

        // Annotasjoner (fase 10, plan 4.11), bare hvis en fikstur er oppgitt.
        //
        // AVGJØRES VED REGISTRERING, IKKE VED OPPSLAG. `ImportService` tar kilden som en
        // valgfri avhengighet, så en UREGISTRERT kilde betyr «kjør uten annotasjoner» — og
        // det er dagens drift. Kunne vi bare registrert den og returnert null ved oppslag,
        // ville beholderen kastet; derfor må katalogen være kjent her.
        //
        // Oppgis en katalog som ikke finnes, kaster `FileAnnotationSource` i
        // konstruktøren. Det er riktig: en stille kjøring uten annotasjoner ser ut som et
        // porteringsavvik i målingen.
        //
        // Singleton fordi det globale settet er 5 405 annotasjoner i 17 MB JSON, og det
        // leses ellers på nytt for hver node.
        //
        // SNAPSHOTET VINNER OVER TJENESTEN. Er en fikstur oppgitt, er det en
        // paritetskjøring, og da skal den levende kilden ikke slå inn selv om den er
        // konfigurert — ellers måler riggen mot et sett som endrer seg under føttene.
        if (!string.IsNullOrWhiteSpace(importOptions?.AnnotationFixtureDirectory))
        {
            var katalog = importOptions.AnnotationFixtureDirectory;

            services.AddSingleton<IAnnotationSource>(sp => new FileAnnotationSource(
                katalog, sp.GetRequiredService<ILogger<FileAnnotationSource>>()));
        }
        else if (importOptions?.AnnotationService.ErKonfigurert == true)
        {
            var innstillinger = importOptions.AnnotationService;

            // NAVNGITTE KLIENTER OG SINGLETON-TJENESTER, ikke typede klienter. En typet
            // klient registreres transient, og da ville globalsettet på 17 MB blitt lastet
            // ned på nytt for hver node i stedet for én gang per kjøring.
            //
            // Tokenklienten går til utstederen og ikke til tjenesten, så den har sitt eget,
            // kortere tidsavbrudd — 30 sekunder mot tjenestens 120.
            services.AddHttpClient(AnnotationTokenProvider.KlientNavn,
                klient => klient.Timeout = TimeSpan.FromSeconds(30));

            services.AddHttpClient(HttpAnnotationSource.KlientNavn,
                klient => klient.Timeout = TimeSpan.FromSeconds(innstillinger.TimeoutSeconds));

            services.AddSingleton(innstillinger);

            services.AddSingleton<IAnnotationTokenProvider>(sp => new AnnotationTokenProvider(
                sp.GetRequiredService<IHttpClientFactory>(),
                innstillinger,
                sp.GetRequiredService<ILogger<AnnotationTokenProvider>>()));

            services.AddSingleton<IAnnotationSource>(sp => new HttpAnnotationSource(
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<IAnnotationTokenProvider>(),
                innstillinger,
                sp.GetRequiredService<ILogger<HttpAnnotationSource>>()));
        }

        // Organisasjonsregisteret er 25 943 rader og slås opp per post. Singleton av
        // samme grunn som de to over.
        services.AddSingleton<IOrganizationRegistry, EfOrganizationRegistry>();

        // Datakilderegisteret er derimot scoped og ubufret: 39 rader, lest per
        // nodekjøring, fordi konfigurasjonen endres utenfor importen.
        services.AddScoped<IDataSourceRegistry, EfDataSourceRegistry>();

        // Scoped, som registeret over: raden leses før og skrives etter hver node, og
        // den skal være den som gjelder nå — ikke den som gjaldt da prosessen startet.
        services.AddScoped<IImportStateStore, EfImportStateStore>();
        services.AddScoped<IImportLogStore, EfImportLogStore>();
        services.AddScoped<IProcessedRecordIndex, EfProcessedRecordIndex>();

        // Opprettelsen av manglende organisasjoner skriver, og er derfor scoped.
        // Registreringen gjør den tilgjengelig; om den faktisk brukes avgjøres der
        // stegkjeden bygges per nodekjøring — uten den kjører importen i
        // opprett-ikke-modus (plan 4.8).
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IOrganizationCreator, EfOrganizationCreator>();

        // Funntyper og atferder: 20 rader til sammen, lastet ved første bruk.
        services.AddSingleton<IReferenceValueRegistry, EfReferenceValueRegistry>();

        // Etterarbeidet: tellingene på oppslagstabellene (plan 4.5 punkt 12).
        services.AddScoped<IObservationCountService, ObservationCountService>();
        services.AddScoped<ICountCacheMaintenance, CountCacheMaintenance>();

        // Skrivingen eier sin egen tilkobling: staging-tabellene lever i sesjonen, så
        // den kan ikke dele EFs. Innstillingene registreres der workeren starter.
        services.AddSingleton<IObservationWriter, ObservationWriter>();

        // Variantskrivingen er bokføring, ikke data posten trenger — kan utelates fra
        // kjeden uten at utfallet for posten endres.
        services.AddScoped<IReferenceVariantWriter, EfReferenceVariantWriter>();

        // Kjedefabrikken og nodekjøringen. Kjeden bygges per node fordi to av stegene
        // har tilstand som hører til én kjøring; fabrikken selv er tilstandsløs.
        services.AddSingleton<ImportStepChainFactory>();

        return services;
    }

    /// <summary>
    /// Bare i API-et, se <see cref="LocationsWithoutAreasWarmup"/>. Workeren kjører eksporter,
    /// der noen sekunder ekstra på første egendefinerte område ikke merkes.
    /// </summary>
    public static IServiceCollection AddCustomAreaWarmup(this IServiceCollection services) =>
        services.AddHostedService<LocationsWithoutAreasWarmup>();
}
