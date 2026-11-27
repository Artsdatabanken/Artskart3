using Artskart3.Core.Application.Import.Writing;

namespace Artskart3.Core.Application.Import;

/// <summary>
/// Kjøringsloggen, <c>dbo.ImportLog</c>. Fase 9, speiling av Artskart 2.
///
/// ÉN RAD PER KJØRING, ikke per node. Målt i gullbasen: 615 rader, og
/// <c>SerializedObject</c> bærer hele kjøringsobjektet med nodefeilene inni.
/// </summary>
public interface IImportLogStore
{
    /// <summary>
    /// Lagrer kjøringen. Kaster ikke videre på noe kaller må håndtere — loggen er en
    /// logg, og en kjøring som gikk bra skal ikke rapporteres som feilet fordi den ikke
    /// kunne skrives ned.
    /// </summary>
    /// <param name="kjøring">Kjøringen som skal logges.</param>
    /// <param name="cancellationToken">Avbryter skrivingen.</param>
    Task LagreAsync(ImportRunLog kjøring, CancellationToken cancellationToken = default);
}

/// <summary>
/// Det loggen trenger å vite om en kjøring.
/// </summary>
/// <param name="Started">Da kjøringen begynte.</param>
/// <param name="Finished">Da den var ferdig.</param>
/// <param name="RequestedNodes">
/// Nodene kjøringen ble bedt om å ta. Blir <c>Mode.Ids</c> i det serialiserte objektet,
/// som i Artskart 2.
/// </param>
/// <param name="Nodes">Nodene som gikk gjennom.</param>
/// <param name="Failures">Nodene som feilet. Blir <c>ProcessDataSourceErrors</c>.</param>
public sealed record ImportRunLog(
    DateTime Started,
    DateTime Finished,
    IReadOnlyList<int> RequestedNodes,
    IReadOnlyList<ImportNodeResult> Nodes,
    IReadOnlyList<ImportNodeFailure> Failures);

/// <summary>
/// En node som feilet, slik Artskart 2 skriver den i <c>ProcessDataSourceErrors</c>.
/// </summary>
/// <param name="NodeId">Noden.</param>
/// <param name="Name">Nodens navn, om det var kjent da den feilet.</param>
/// <param name="ErrorMessage">Feilen.</param>
/// <param name="Timestamp">Da den feilet.</param>
public sealed record ImportNodeFailure(
    int NodeId,
    string? Name,
    string ErrorMessage,
    DateTime Timestamp);
