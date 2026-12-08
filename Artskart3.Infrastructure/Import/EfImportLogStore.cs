using System.Text.Json;
using System.Text.Json.Serialization;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Skriver <c>dbo.ImportLog</c>, formet etter hva Artskart 2 faktisk legger der.
///
/// MÅLT I GULLBASEN, 615 RADER. Det som varierer er tidene, sumkolonnene og
/// <c>Mode_ProcessMode</c>. Resten er konstant i hver eneste rad:
/// <c>Mode_Command = 1</c>, <c>Mode_PartitionYear = 2008</c>,
/// <c>Mode_SensitiveRecords = 0</c>, og <c>Mode_FilePath</c> og <c>Mode_Dataset</c>
/// alltid <c>NULL</c>. <c>SumUpdatedRecords</c> er 0 i alle 615 — Artskart 2 fyller den
/// aldri, og da gjør ikke denne det heller.
///
/// RUNTIME ER MINUTTER, IKKE SEKUNDER. Det er verdt å si fordi feilen er usynlig i små
/// tall: rad 624 gikk fra 20. november 03:10 til 22. november 18:24, altså 63 timer, og
/// står med 3793.18. Sekunder ville gitt 227 591.
///
/// SERIALIZEDOBJECT BÆRER ID-EN SIN, så raden settes inn først og oppdateres etterpå.
/// Det er ett ekstra kall én gang per natt, og alternativet er et objekt som mangler
/// feltet Artskart 2 har i alle rader.
/// </summary>
public sealed class EfImportLogStore(
    ArtskartDbContext context,
    ILogger<EfImportLogStore> logger) : IImportLogStore
{
    /// <summary>Artskart 2 skriver dette i hver rad.</summary>
    private const int Kommando = 1;

    private const int Partisjonsår = 2008;

    /// <summary>
    /// <c>ImportServiceProcessMode.Normal</c> — 0 i Artskart 2s enum
    /// (<c>Enums/ImportServiceCommand.cs</c>): Normal, Reprocess, ReprocessNoHash,
    /// ReprocessOccurenceId, ReprocessOccurenceIdNoHash, Recover, RetryRejects,
    /// UpdateStatistics, Unrecognized.
    ///
    /// DEN NATTLIGE KJØRINGEN ER «NORMAL». Gullbasen har 117 rader med modus 2,
    /// <c>ReprocessNoHash</c> — men det er paritetsriggen som kjørte dem, og den slo
    /// hash-sjekken av med vilje for at hver måling skulle tolke alt om. Å arve 2 hit
    /// ville sagt at driftskjøringen vår aldri stoler på hashen, og det er ikke sant:
    /// <see cref="Core.Application.Import.ImportModeSelector"/> slår den av bare for
    /// ReIndex og RetryTaxons.
    ///
    /// Modusen logges per kjøring, og kjøringen tar flere noder med ulik modus, så
    /// kolonnen kan ikke si noe presist om den enkelte noden. Begrunnelsen per node
    /// ligger i <c>ImportModeDecision.Begrunnelse</c> og går til loggen.
    /// </summary>
    private const int Prosessmodus = 0;

    /// <summary>Artskart 2 skriver 3 for en node som feilet, i alle 68 radene som har feltet.</summary>
    private const int FeiletImportResultat = 3;

    /// <summary>
    /// Artskart 2 utelater nullverdier — rad 623 har ingen sumfelter fordi alle var 0.
    /// Uten dette ville raden vår sett annerledes ut enn Artskart 2s for samme kjøring.
    /// </summary>
    private static readonly JsonSerializerOptions Oppsett = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    public async Task LagreAsync(ImportRunLog kjøring, CancellationToken cancellationToken = default)
    {
        try
        {
            var minutter = (kjøring.Finished - kjøring.Started).TotalMinutes;

            var rad = new ImportLog
            {
                Timestamp = kjøring.Started,
                TimestampFinished = kjøring.Finished,
                Runtime = minutter,
                SumRecordsProcessed = kjøring.Nodes.Sum(x => x.Read),
                SumNewRecordsImported = kjøring.Nodes.Sum(x => x.Imported),
                SumUpdatedRecords = 0,
                SumRecordsRejected = kjøring.Nodes.Sum(x => x.Rejected),
                SumRecordsDeleted = kjøring.Nodes.Sum(x => x.Deleted),
                ModeCommand = Kommando,
                ModeProcessMode = Prosessmodus,
                ModePartitionYear = Partisjonsår,
                ModeFilePath = null,
                ModeDataset = null,
                ModeSensitiveRecords = false,

                // Fylles når raden har fått en Id.
                SerializedObject = string.Empty
            };

            context.Set<ImportLog>().Add(rad);
            await context.SaveChangesAsync(cancellationToken);

            rad.SerializedObject = Serialiser(rad.Id, kjøring, minutter);
            await context.SaveChangesAsync(cancellationToken);

            logger.LogInformation(
                "ImportLog {Id}: {Noder} noder, {Lest} lest, {Importert} importert, "
                + "{Avvist} avvist, {Slettet} slettet, {Minutter} min, {Feil} feilet.",
                rad.Id, kjøring.Nodes.Count, rad.SumRecordsProcessed, rad.SumNewRecordsImported,
                rad.SumRecordsRejected, rad.SumRecordsDeleted, Math.Round(minutter, 2),
                kjøring.Failures.Count);
        }
        catch (Exception feil)
        {
            // EN KJØRING SKAL IKKE FEILE FORDI LOGGEN IKKE KUNNE SKRIVES. Postene er
            // allerede committet; her er det bare sporet som mangler.
            logger.LogError(feil, "Klarte ikke skrive ImportLog. Importen er uberørt.");
        }
    }

    private static string Serialiser(int id, ImportRunLog kjøring, double minutter) =>
        JsonSerializer.Serialize(
            new Kjøringsobjekt
            {
                Id = id,
                ProcessedSourceDatabaseCount = kjøring.Nodes.Count,
                TimeStamp = kjøring.Started,
                TimeStampFinished = kjøring.Finished,
                Runtime = minutter,
                SumRecordsProcessed = kjøring.Nodes.Sum(x => x.Read),
                SumNewRecordsImported = kjøring.Nodes.Sum(x => x.Imported),
                SumRecordsRejected = kjøring.Nodes.Sum(x => x.Rejected),
                ProcessDataSourceErrors = [.. kjøring.Failures.Select(x => new Nodefeil
                {
                    DataSourceId = x.NodeId,
                    DataSourceName = x.Name,
                    ErrorMessage = x.ErrorMessage,
                    ImportResult = FeiletImportResultat,
                    TimeStamp = x.Timestamp
                })],
                Mode = new Modus
                {
                    Command = Kommando,
                    Ids = kjøring.RequestedNodes,
                    ProcessMode = Prosessmodus,
                    PartitionYear = Partisjonsår
                }
            },
            Oppsett);

    /// <summary>
    /// Feltnavnene er Artskart 2s, hentet fra <c>SerializedObject</c> i gullbasen, så en
    /// rad fra Artskart 3 kan leses av det samme som leser Artskart 2s rader.
    /// </summary>
    private sealed record Kjøringsobjekt
    {
        public int Id { get; init; }

        public int ProcessedSourceDatabaseCount { get; init; }

        public DateTime TimeStamp { get; init; }

        public DateTime TimeStampFinished { get; init; }

        public double Runtime { get; init; }

        public int SumRecordsProcessed { get; init; }

        public int SumNewRecordsImported { get; init; }

        public int SumRecordsRejected { get; init; }

        public IReadOnlyList<Nodefeil> ProcessDataSourceErrors { get; init; } = [];

        /// <summary>Tom i alle 615 radene, men feltet er der.</summary>
        public IReadOnlyList<object> ProcessDataSourceWarnings { get; init; } = [];

        public Modus Mode { get; init; } = new();
    }

    private sealed record Nodefeil
    {
        public int DataSourceId { get; init; }

        public string? DataSourceName { get; init; }

        public string ErrorMessage { get; init; } = string.Empty;

        /// <summary>Tomme i Artskart 2s rader, men feltene er der.</summary>
        public IReadOnlyList<object> ErrorStatistics { get; init; } = [];

        public IReadOnlyList<object> DatasourceErrors { get; init; } = [];

        public int ImportResult { get; init; }

        public DateTime TimeStamp { get; init; }
    }

    private sealed record Modus
    {
        public int Command { get; init; }

        public IReadOnlyList<int> Ids { get; init; } = [];

        public int ProcessMode { get; init; }

        public int PartitionYear { get; init; }
    }
}
