# Artskart3.Workers

Bakgrunnstjeneste for Artskart3 som kjører planlagte jobber via **Hangfire**. Kjører som en egen container i Azure Container Apps, se [CONTAINERS.md](../CONTAINERS.md).

## Jobber

| Jobb | Frekvens | Beskrivelse |
|------|----------|-------------|
| CSV-eksport (poll) | Hvert sekund | Poller databasen for ventende eksportjobber, genererer CSV og Excel, laster opp til Azure Blob Storage |
| CSV-eksport (opprydding) | Daglig kl. 03:00 | Sletter utløpte eksportjobber og tilhørende blob-filer |
| Fremmedartsvurderinger | Ukentlig mandag kl. 02:00 | Leser Lister-API-et og lagrer effektive takson- og områdevurderinger |
| Harvest | Placeholder | Henter data fra eksterne datakilder (GBIF, Artsobservasjoner m.fl.) |
| Import | Placeholder | Prosesserer data fra cache til index-databasen |
| Vedlikehold | Placeholder | Taksonomi-sync, områdeoppdateringer |

## Oppsett for lokal utvikling

### 1. Azurite (blob storage-emulator)

Kreves for CSV-eksport. Kjør én gang for å opprette containeren:

```bash
podman run -d --name azurite --restart always \
  -p 10000:10000 -p 10001:10001 -p 10002:10002 \
  mcr.microsoft.com/azure-storage/azurite
```

Containeren starter automatisk ved oppstart etter dette. Manuell kontroll:

```bash
podman start azurite
podman stop azurite
```

### 2. User secrets

Workers-prosjektet trenger connection string til databasen. Bruk samme som API-prosjektet:

```bash
dotnet user-secrets init --project Artskart3.Workers
dotnet user-secrets set "ConnectionStrings:ArtskartIndex" "data source=localhost;initial catalog=Artskart3Index;Integrated Security=true;MultipleActiveResultSets=True;App=EntityFramework;TrustServerCertificate=True" --project Artskart3.Workers
```

### 3. Kjør prosjektet

```bash
dotnet run --project Artskart3.Workers
```

Hangfire-dashboardet er tilgjengelig på `http://localhost:<port>/hangfire` (porten vises i konsollen).

## Kjøre API og Worker samtidig

For å teste hele flyten (opprett eksportjobb via API → worker plukker den opp) må begge prosjektene kjøre samtidig.

### Visual Studio

1. Høyreklikk på solution i Solution Explorer
2. Velg **Configure Startup Projects...**
3. Velg **Multiple startup projects**
4. Sett både `Artskart3.Api` og `Artskart3.Workers` til **Start**
5. Klikk OK og kjør med F5

### JetBrains Rider

1. Klikk på run-konfigurasjonen øverst i toolbar
2. Velg **Edit Configurations...**
3. Klikk **+** → **Compound**
4. Gi den et navn, f.eks. `API + Workers`
5. Legg til både `Artskart3.Api` og `Artskart3.Workers`
6. Kjør compound-konfigurasjonen

### Terminal

Åpne to separate terminaler:

```bash
# Terminal 1
dotnet run --project Artskart3.Api

# Terminal 2
dotnet run --project Artskart3.Workers
```

## Konfigurasjon

Viktige innstillinger i `appsettings.json`:

| Innstilling | Standardverdi | Beskrivelse |
|-------------|---------------|-------------|
| `CsvExport:Limits:SoftRowLimit` | 300 000 | Advarsel til bruker (eksport tillatt) |
| `CsvExport:Limits:HardRowLimit` | 500 000 | Blokkerer eksport |
| `CsvExport:Limits:MaxConcurrentPerUser` | 3 | Maks samtidige jobber per innlogget bruker |
| `CsvExport:Limits:MaxConcurrentAnonymousPerUser` | 1 | Maks samtidige jobber per anonym ID |
| `CsvExport:Limits:MaxPendingJobsForAnonymousStart` | 10 | Anonyme eksporter avvises når så mange jobber allerede venter i køen |
| `CsvExport:Worker:BatchSize` | 5 000 | Rader per database-batch |
| `CsvExport:Worker:InterBatchDelayMs` | 100 | Pause mellom batcher (ms) |
| `CsvExport:Worker:ExpiresAtDays` | 180 | Dager før ferdige eksporter slettes. Det er ikke avklart om eksporter skal utløpe eller beholdes permanent — dette må tas stilling til i prosjektet. |
| `CsvExport:Worker:StuckJobTimeoutMinutes` | 10 | Minutter før en Processing-jobb anses som hengt og tilbakestilles |
| `CsvExport:BlobStorage:ConnectionString` | `UseDevelopmentStorage=true` | Azurite lokalt, ekte connection string i prod |
| `AlienSpeciesAssessment:BaseUrl` | `https://lister.artsdatabanken.no/odata/v1/` | OData-kilde for fremmedartsvurderinger |
| `AlienSpeciesAssessment:ForceSnapshot2023Refresh` | `false` | Setter `true` for å hente det statiske 2023-opptaket på nytt |
| `AlienSpeciesAssessment:Snapshot2023AssessmentUrlPrefix` | `https://lister.artsdatabanken.no/fremmedartslista/2023/` | URL-prefix for lenker til vurderinger fra 2023 |
| `AlienSpeciesAssessment:IndexProjectionBatchSize` | `500000` | Antall `ObservationEntityIndex`-rader per søkeindeksbatch |
| `AlienSpeciesAssessment:IndexZeroProjectionBatchSize` | `500000` | Antall rader uten vurdering som settes til `0` per batch |
| `AlienSpeciesAssessment:IndexProjectionCommandTimeoutSeconds` | `900` | Tidsavbrudd per søkeindeksbatch |
| `AlienSpeciesAssessment:ResetAssessmentsBeforeSync` | `false` | Sletter eksisterende fremmedartsvurderinger i samme transaksjon som en full ny synkronisering |
| `Hangfire:ScheduleDefaults:AlienSpeciesAssessment` | `0 2 * * 1` | Ukentlig cron-plan for vurderingssynkronisering |

## Hangfire

- **Storage:** `Hangfire`-schema i eksisterende index-database (opprettes automatisk)
- **Dashboard:** `/hangfire` (kun tilgjengelig i Development, ingen autentisering foreløpig). For å åpne i andre miljøer: implementer `IDashboardAuthorizationFilter` med rolle-sjekk og fjern `IsDevelopment()`-guard i `Program.cs`.
