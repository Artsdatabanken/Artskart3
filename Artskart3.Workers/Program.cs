using System.Text;
using Azure.Identity;
using Hangfire;
using Hangfire.SqlServer;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.DependencyInjection;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Infrastructure.Services;
using Artskart3.Infrastructure.Services.AlienSpecies;
using Artskart3.Workers.Export;
using Artskart3.Workers.Import;
using Artskart3.Workers.Configuration;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Infrastructure.Import.Writing;
using Artskart3.Infrastructure.Maintenance;
using Artskart3.Workers.Maintenance;
using Artskart3.Workers.DataSources;
using Artskart3.Workers.Taxonomy;
using Artskart3.Core.Application.Taxonomy;
using Artskart3.Workers.Areas;
using Artskart3.Workers.Organizations;
using Artskart3.Core.Application.Areas;
using Artskart3.Workers.AlienAssessment;
using Microsoft.Extensions.Options;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

if (!builder.Environment.IsDevelopment())
{
    var keyVaultUrl = new Uri($"https://{builder.Configuration["KeyVault:Name"]}.vault.azure.net/");
    builder.Configuration.AddAzureKeyVault(keyVaultUrl, new DefaultAzureCredential());
}

var logger = LoggerFactory.Create(c => c.AddConsole().AddDebug())
    .CreateLogger("Startup");

logger.LogInformation("Artskart3.Workers - Starting up");
logger.LogInformation("Environment: {Environment}", builder.Environment.EnvironmentName);

// Database
var dbConnectionString = builder.Configuration.GetConnectionString("ArtskartIndex");
var workerConnectionString = builder.Configuration.GetConnectionString("ArtskartIndex_Worker");
workerConnectionString = string.IsNullOrEmpty(workerConnectionString) ? dbConnectionString : workerConnectionString;

builder.Services.AddDbContext<ArtskartDbContext>(options =>
{
    options.UseSqlServer(workerConnectionString, x =>
    {
        x.UseNetTopologySuite();
        x.CommandTimeout(600);
    });
    options.ConfigureWarnings(w =>
        w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});
builder.Services.AddScoped<IArtsKartDbContext>(provider =>
    provider.GetRequiredService<ArtskartDbContext>());

// Cache-databasen til Artskart 2. Leses av importen, aldri skrevet til.
//
// Registreres uansett, slik at workeren starter på en maskin uten tilgang til cachen.
// Mangler strengen, feiler først den jobben som faktisk prøver å lese — og da har
// loggen allerede sagt hvorfor.
var cacheConnectionString = builder.Configuration.GetConnectionString("ArtskartCache");
builder.Services.AddCacheReader(cacheConnectionString);

if (string.IsNullOrWhiteSpace(cacheConnectionString))
{
    logger.LogWarning(
        "ConnectionStrings:ArtskartCache er ikke satt. Importjobber kan ikke lese fra cache-databasen.");
}

// Importens egne innstillinger. Standardverdiene er trygge: 250 000 poster per runde og
// alle aktive noder — se ImportOptions.
//
// LESES FOER AddImportServices, fordi annotasjonskilden avgjoeres ved registrering: er
// AnnotationFixtureDirectory tom, registreres den ikke, og importen kjoerer uten
// annotasjoner. Se merknaden i AddImportServices.
var importOptions = builder.Configuration.GetSection(ImportOptions.SectionName).Get<ImportOptions>()
                    ?? new ImportOptions();
builder.Services.AddSingleton(importOptions);
builder.Services.AddImportServices(importOptions);

if (importOptions.Nodes.Length > 0)
{
    logger.LogWarning(
        "Import:Nodes er satt ({Noder}). Importen kjører bare disse nodene, og de andre "
        + "datakildene får ikke nye data.",
        string.Join(", ", importOptions.Nodes));
}

// Skrivingen har sin egen tilkobling fordi staging-tabellene lever i sesjonen og
// derfor ikke kan dele EFs. Samme database, egen forbindelse.
builder.Services.AddSingleton(new ObservationWriterOptions
{
    ConnectionString = workerConnectionString ?? string.Empty,
    BatchSize = importOptions.BatchSize
});

// Etterarbeidet — tellinger og columnstore-vedlikehold — bruker samme base, men sine
// egne tidsgrenser: setningene skanner hele Observation.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(MaintenanceOptions.SectionName).Get<MaintenanceOptions>()
    ?? new MaintenanceOptions { ConnectionString = workerConnectionString ?? string.Empty });

// Hangfire
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(dbConnectionString, new SqlServerStorageOptions
    {
        SchemaName = "Hangfire",
        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
        QueuePollInterval = TimeSpan.FromSeconds(15),
        PrepareSchemaIfNecessary = true
    }));

builder.Services.AddHangfireServer();

// Konfigurasjon
builder.Services.Configure<CsvExportOptions>(
    builder.Configuration.GetSection("CsvExport"));
builder.Services.Configure<AlienSpeciesAssessmentOptions>(
    builder.Configuration.GetSection(AlienSpeciesAssessmentOptions.SectionName));

// Tjenester
builder.Services.AddScoped<IBlobStorageService, Artskart3.Infrastructure.Services.BlobStorageService>();
builder.Services.AddScoped<CsvWriterService>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<ImportJob>();
builder.Services.AddScoped<ObservationCountJob>();
builder.Services.AddScoped<DatabaseMaintenanceJob>();

// Taksonomispeilingen. MIDLERTIDIG: den leser fra Artskart 2s RavenDB, og hele
// Artskart3.Workers/Taxonomy skal slettes når harvest-delen flytter dokumentene til
// SQL Server. Derfor er alt samlet her — én HttpClient, ett sett innstillinger, én jobb.
builder.Services.AddSingleton(
    builder.Configuration.GetSection("Taxonomy").Get<TaxonomyOptions>() ?? new TaxonomyOptions());
builder.Services.AddHttpClient<ITaxonomySource, RavenTaxonomySource>((sp, klient) =>
{
    var innstillinger = sp.GetRequiredService<TaxonomyOptions>();

    klient.BaseAddress = new Uri(innstillinger.BaseAddress);

    // 180 000 taksoner i én strøm. Standardtimeouten på 100 sekunder holder ikke.
    klient.Timeout = TimeSpan.FromMinutes(30);
});
// Datakilderegisteret. MIDLERTIDIG av samme grunn som taksonomispeilingen: naar
// Artskart 3 tar over, fjernes RavenDB og registeret lever i SQL Server.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(DataSourceMirrorOptions.SectionName).Get<DataSourceMirrorOptions>()
    ?? new DataSourceMirrorOptions());
builder.Services.AddHttpClient<IDataSourceDocumentSource, RavenDataSourceSource>((sp, klient) =>
{
    var oppsett = sp.GetRequiredService<DataSourceMirrorOptions>();

    klient.BaseAddress = new Uri(oppsett.BaseAddress);
    klient.Timeout = TimeSpan.FromSeconds(oppsett.TimeoutSeconds);
});
builder.Services.AddScoped<DataSourceRefreshService>();

// Omraaderegisteret. KILDEN ER ARTSKART 2s SQL-INDEKS og ikke RavenDB - se
// AreaMirrorOptions for hvorfor. Registreres BARE naar tilkoblingen er satt: uten den
// kjorer importen paa omraadene som staar i basen, og det er en gyldig kjoring.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AreaMirrorOptions.SectionName).Get<AreaMirrorOptions>()
    ?? new AreaMirrorOptions());

var omradeKilde = builder.Configuration.GetConnectionString("AreaSourceIndex");

if (!string.IsNullOrWhiteSpace(omradeKilde))
{
    builder.Services.AddScoped<IAreaSource>(sp => new SqlAreaSource(
        omradeKilde,
        ImportStagingSchema.Srid,
        sp.GetRequiredService<ILogger<SqlAreaSource>>()));

    builder.Services.AddScoped<AreaRefreshService>();
}
else
{
    logger.LogInformation(
        "ConnectionStrings:AreaSourceIndex er ikke satt. Omraadespeilingen er av.");
}

// Organisasjonsregisteret. SAMME KILDEBASE SOM OMRAADENE, og samme grunn til at id-ene
// maa bevares: Observation.InstitutionOrgId peker paa dem. Se
// OrganizationMirrorOptions for hvorfor importen ikke kan opprette en utgiver selv.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(OrganizationMirrorOptions.SectionName)
        .Get<OrganizationMirrorOptions>()
    ?? new OrganizationMirrorOptions());

if (!string.IsNullOrWhiteSpace(omradeKilde))
{
    builder.Services.AddScoped<IOrganizationSource>(sp => new SqlOrganizationSource(
        omradeKilde,
        sp.GetRequiredService<ILogger<SqlOrganizationSource>>()));

    builder.Services.AddScoped<OrganizationRefreshService>();
}

else
{
    logger.LogInformation(
        "ConnectionStrings:AreaSourceIndex er ikke satt. Organisasjonsspeilingen er av.");
}

// Institusjonsaliasene. SAMME RAVEN SOM DATAKILDENE — aliasene finnes ikke i noen
// SQL-tabell, de ligger som en liste paa institusjonsdokumentet (Institution.Aliases).
// Registreres uavhengig av AreaSourceIndex: kodene hentes fra vaar egen base.
builder.Services.AddHttpClient<IInstitutionAliasSource, RavenInstitutionSource>((sp, klient) =>
{
    var oppsett = sp.GetRequiredService<DataSourceMirrorOptions>();

    klient.BaseAddress = new Uri(oppsett.BaseAddress);
    klient.Timeout = TimeSpan.FromSeconds(oppsett.TimeoutSeconds);
});
builder.Services.AddScoped<OrganizationAliasRefreshService>();

builder.Services.AddScoped<TaxonomyRefreshService>();
builder.Services.AddScoped<Artskart3.Infrastructure.Import.TaxonomyObservationUpdater>();
builder.Services.AddScoped<TaxonomyRefreshJob>();

// Verneområder fra Miljødirektoratet. IKKE midlertidig, i motsetning til speilingen
// over: dette er den varige kilden, og Artskart 2 henter fra samme tjeneste. Se
// plan 4.12.10 for målingene bak sidestørrelsen og den daglige frekvensen.
builder.Services.AddSingleton(
    builder.Configuration.GetSection("ProtectedAreas").Get<ProtectedAreaOptions>()
    ?? new ProtectedAreaOptions());
builder.Services.AddHttpClient<IProtectedAreaSource, ArcGisProtectedAreaSource>((sp, klient) =>
{
    // Tidsavbruddet settes også i kilden, men HttpClient-fabrikken er stedet som
    // gjelder for selve klienten. En enkelt side kan være 18 MB.
    klient.Timeout = sp.GetRequiredService<ProtectedAreaOptions>().RequestTimeout;
});
builder.Services.AddScoped<ProtectedAreaRefreshService>();
builder.Services.AddScoped<ProtectedAreaRefreshJob>();
builder.Services.AddSingleton<Artskart3.Core.Application.Services.ExportColumnRegistry>();
builder.Services.AddHttpClient<IAlienSpeciesAssessmentClient, AlienSpeciesAssessmentClient>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<AlienSpeciesAssessmentOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false
});
builder.Services.AddScoped<AlienSpeciesAssessmentSyncService>();
builder.Services.AddScoped<AlienSpeciesAssessmentSyncJob>();

// Taksonhierarki. Workeren trenger dette fordi taksonfilteret må utvides hierarkisk
// på nøyaktig samme måte som i API-ets forhåndstelling — ellers teller API-et ett
// utvalg og workeren skriver et annet.
//
// Registreres likt som i API-et (samme singleton bak både konkret type og
// grensesnitt, med hosted service som laster ved oppstart). Alternativet var et
// eget, lettere rangoppslag her, men to implementasjoner av det samme oppslaget
// er akkurat den avvikstypen denne endringen skal bli kvitt.
builder.Services.AddSingleton<TaxonHierarchyService>();
builder.Services.AddSingleton<ITaxonHierarchyService>(sp => sp.GetRequiredService<TaxonHierarchyService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<TaxonHierarchyService>());

// Matrikkelenheter og egendefinerte områder i filteret slås opp likt som i API-et.
builder.Services.AddAreaLookupServices(
    builder.Configuration.GetSection(KartverketEiendomOptions.SectionName).Get<KartverketEiendomOptions>() ?? new KartverketEiendomOptions(),
    builder.Configuration.GetValue("CustomArea:StoreLocationLists", true));

// Helsesjekk
builder.Services.AddHealthChecks();

var app = builder.Build();

// Verifiser tilkobling til blob storage ved oppstart (f.eks. at Azurite kjører lokalt).
// CSV-eksport krever blob storage, så vi feiler raskt med en tydelig melding hvis den ikke er tilgjengelig.
await CheckBlobStorageConnectionAsync(app.Services, logger);

// Hangfire Dashboard — kun tilgjengelig i Development.
// TODO: Legg til autentisering/autorisering for andre miljøer når det er avklart med prosjektgruppen.
if (app.Environment.IsDevelopment())
{
    app.MapHangfireDashboard("/hangfire");
    logger.LogInformation("Hangfire Dashboard: {Url}", $"{app.Urls.FirstOrDefault() ?? "http://localhost:5035"}/hangfire");
}

app.MapHealthChecks("/health");

// Registrer recurring jobs
RegisterRecurringJobs(
    app.Services.GetRequiredService<IRecurringJobManager>(),
    app.Services.GetRequiredService<IConfiguration>());

// Verneområdene hentes med en gang hvis de aldri er hentet, eller hvis forrige
// henting er for gammel. Se ProtectedAreaSchedule.
KjørVerneområderVedOppstartOmNødvendig(app.Services, logger);

logger.LogInformation("Artskart3.Workers - Started successfully");

app.Run();

async Task CheckBlobStorageConnectionAsync(IServiceProvider services, ILogger startupLogger)
{
    using var scope = services.CreateScope();
    var blobStorage = scope.ServiceProvider.GetRequiredService<IBlobStorageService>();
    try
    {
        await blobStorage.CheckConnectionAsync();
        startupLogger.LogInformation("Blob storage-tilkobling verifisert.");
    }
    catch (Exception ex)
    {
        startupLogger.LogWarning(ex,
            "Kan ikke koble til blob storage ved oppstart. " +
            "Eksportjobber vil feile med en gang til blob storage er tilgjengelig igjen.");
    }
}

void RegisterRecurringJobs(IRecurringJobManager recurringJobManager, IConfiguration configuration)
{
    var schedules = configuration.GetSection("Hangfire:ScheduleDefaults");

    // CSV-eksport — poller databasen for ventende jobber
    var csvExportCron = schedules["CsvExportPoll"] ?? "*/30 * * * * *";
    recurringJobManager.AddOrUpdate<CsvExportPollJob>(
        "csv-export-poll",
        job => job.ExecuteAsync(CancellationToken.None),
        csvExportCron);

    // Opprydding av utløpte eksportjobber — kjører daglig kl. 03:00
    var cleanupCron = schedules["CsvExportCleanup"] ?? "0 3 * * *";
    recurringJobManager.AddOrUpdate<CsvExportCleanupJob>(
        "csv-export-cleanup",
        job => job.ExecuteAsync(CancellationToken.None),
        cleanupCron);

    // Verneområder fra Miljødirektoratet. REKKEFØLGE: referansedata før harvest.
    // Planen (4.6) sier at harvest, import og vedlikehold skal kjøres som en kjede,
    // og at referansedata — taksonomi og områder — hører før harvest i den kjeden.
    // Når kjeden finnes, skal denne jobben inn som første ledd i stedet for å stå
    // som en egen cron. Inntil da ligger den på 23:30 UTC, en halvtime før importen.
    var verneområderCron = schedules["ProtectedAreaRefresh"] ?? ProtectedAreaSchedule.DefaultCron;
    recurringJobManager.AddOrUpdate<ProtectedAreaRefreshJob>(
        ProtectedAreaSchedule.RecurringJobId,
        job => job.RunAsync(CancellationToken.None),
        verneområderCron);

    // IMPORTEN, NATTLIG. Modusen velges per node av ImportModeSelector: den første
    // kjøringen av en node leser alt, deretter leses bare det som har endret seg siden
    // ImportState.TrackDateOfLastRecordProcessed. Ett kall gjør altså både
    // førstegangsimporten og de nattlige påfyllingene — det er ikke to jobber.
    //
    // 00:00 UTC, altså 01:00 norsk vintertid og 02:00 sommertid. Etter verneområdene
    // (23:30 UTC), i den rekkefølgen plan 4.6 beskriver.
    //
    // MERK `Import:Nodes`. Er den satt, kjøres BARE de nodene — den finnes for
    // paritetsriggen og for feilsøking. I produksjon skal den være tom, ellers står
    // resten av datakildene stille uten at noe sier fra.
    var importCron = schedules["Import"] ?? "0 0 * * *";
    recurringJobManager.AddOrUpdate<ImportJob>(
        "import-nightly",
        job => job.ExecuteAsync(CancellationToken.None),
        importCron);

    // Fremtidige jobber (harvest, vedlikehold) registreres her
}

// Legger verneområdejobben i kø med en gang hvis forrige kjøring er ukjent eller for
// gammel. Hangfires egen cron starter aldri en jobb ved oppstart, og en ny base ville
// derfor stått uten verneområder fram til første nattlige kjøring.
//
// Kaster ikke. Er ikke Hangfire-lageret tilgjengelig ennå, er det ikke en grunn til at
// workeren ikke skal starte — den nattlige kjøringen tar det.
void KjørVerneområderVedOppstartOmNødvendig(IServiceProvider services, ILogger startupLogger)
{
    try
    {
        var oppsett = services.GetRequiredService<ProtectedAreaOptions>();

        using var tilkobling = services.GetRequiredService<JobStorage>().GetConnection();

        var jobb = tilkobling.GetRecurringJobs()
            .FirstOrDefault(x => x.Id == ProtectedAreaSchedule.RecurringJobId);

        if (!ProtectedAreaSchedule.TrengerKjøringNå(
                jobb?.LastExecution, jobb?.LastJobState, DateTime.UtcNow, oppsett.CatchUpInterval))
        {
            startupLogger.LogInformation(
                "Verneområder: forrige kjøring {Tidspunkt:u} er fersk nok. Venter på nattlig kjøring.",
                jobb!.LastExecution!.Value);
            return;
        }

        services.GetRequiredService<IBackgroundJobClient>()
            .Enqueue<ProtectedAreaRefreshJob>(job => job.RunAsync(CancellationToken.None));

        startupLogger.LogInformation(
            "Verneområder: forrige kjøring er {Tilstand}. Henter nå.",
            jobb?.LastExecution is null
                ? "ukjent"
                : $"fra {jobb.LastExecution.Value:u} (tilstand {jobb.LastJobState})");
    }
    catch (Exception ex)
    {
        startupLogger.LogWarning(ex,
            "Verneområder: kunne ikke avgjøre om hentingen må kjøres nå. "
            + "Den nattlige kjøringen er uberørt.");
    }
    var alienSpeciesAssessmentCron = schedules["AlienSpeciesAssessment"] ?? "0 2 * * 1";
    recurringJobManager.AddOrUpdate<AlienSpeciesAssessmentSyncJob>(
        "alien-species-assessment-sync",
        job => job.ExecuteAsync(CancellationToken.None),
        alienSpeciesAssessmentCron);

    // Fremtidige jobber (harvest, import, vedlikehold) registreres her
}
