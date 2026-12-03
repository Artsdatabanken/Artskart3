namespace Artskart3.Workers.Configuration;

public class CsvExportOptions
{
    public BlobStorageOptions BlobStorage { get; set; } = new();
    public ExportWorkerOptions Worker { get; set; } = new();

    /// <summary>
    /// Basis-URL til Artskart, uten etterfølgende skråstrek. Brukes til kolonnen
    /// «Link til funndetaljer», som blir <c>{WebAppBaseUrl}/?observationId={id}</c>
    /// — køparameteren observation-panel.component.ts alt leser.
    ///
    /// Workeren kjenner ikke sin egen offentlige adresse, og en eksportfil kan
    /// lastes ned lenge etter at den ble laget, så lenken må være absolutt.
    /// Standardverdien er produksjon; andre miljøer setter
    /// CsvExport__WebAppBaseUrl.
    /// </summary>
    public string WebAppBaseUrl { get; set; } = "https://artskart3.artsdatabanken.no";
}

public class BlobStorageOptions
{
    public string ConnectionString { get; set; } = "UseDevelopmentStorage=true";
    public string ContainerName { get; set; } = "csv-exports";
}

public class ExportWorkerOptions
{
    public int BatchSize { get; set; } = 5000;
    public int InterBatchDelayMs { get; set; } = 100;
    public int StuckJobTimeoutMinutes { get; set; } = 10;

    /// <summary>
    /// Hvor mange ganger en eksportjobb får bli gjenopprettet fra Processing før
    /// den merkes Failed. Uten en grense blir en jobb som dreper prosessen liggende
    /// først i køen for alltid og sulter ut alle andre eksporter.
    /// </summary>
    public int MaxAttempts { get; set; } = 3;
    /// <summary>
    /// Antall dager før ferdigstilte eksportjobber og tilhørende blob-filer slettes.
    /// </summary>
    public int ExpiresAtDays { get; set; } = 180;
}
