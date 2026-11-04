namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Regelverket for sensitive arter.
///
/// EGET GRENSESNITT FORDI LISTA ER FORVALTNINGSDATA. I dag er den hardkodet, slik
/// Artskart 2 har den, og det er med vilje: riggen sammenligner mot Artskart 2, så
/// dagens regler er det som gjør målingen meningsfull. Men plan 4.10.1 punkt 3 foreslår
/// å flytte lista til en tabell så Miljødirektoratets liste kan oppdateres uten deploy,
/// og en full gjennomgang av merkingen pågår. Grensesnittet gjør at
/// <see cref="SensitivityEvaluator"/> ikke vet hvor reglene kommer fra, så byttet kan
/// gjøres uten å røre beslutningslogikken.
/// </summary>
public interface ISensitiveSpeciesRules
{
    /// <summary>
    /// Regelen som gjelder for et takson, eller <c>null</c>.
    /// </summary>
    /// <param name="scientificNameIds">
    /// HELE det taksonomiske hierarkiet til posten, ikke bare artens egen navne-id. En
    /// regel på slekt skal treffe en art i slekten, og det er hierarkiet som gjør det
    /// mulig. Artskart 2 bruker <c>ImportTasksContext.AllScientificNameIds</c>.
    /// </param>
    SpeciesSensitivity? Match(IReadOnlyCollection<int> scientificNameIds);
}
