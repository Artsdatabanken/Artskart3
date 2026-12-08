using Artskart3.Core.Application.Import.Models;

namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Avgjør om et funn er sensitivt, og i så fall om det skal maskeres eller skjules.
/// Port av Artskart 2s <c>ProcessSensitiveObservations.SensitiveResult</c>.
///
/// REKKEFØLGEN PÅ SJEKKENE ER BEVART, og den er ikke den man ville skrevet fra grunnen.
/// Den er beholdt fordi utfallet skal være identisk med Artskart 2s — se merknadene
/// under de to stedene der rekkefølgen har en målbar følge.
///
/// AVGJØR, REDIGERER IKKE. Steget som kaller denne eier redigeringen; her tas bare
/// beslutningen. Det skiller «hva skal skje» fra «gjør det», og gjør beslutningen
/// testbar uten database.
/// </summary>
public static class SensitivityEvaluator
{
    /// <summary>
    /// Avgjørelsen for ett funn.
    /// </summary>
    /// <param name="observation">Funnet, med dato og atferd satt.</param>
    /// <param name="rule">Regelen som traff på taksonet, eller <c>null</c>.</param>
    /// <param name="datasetIsSensitive">
    /// Er hele datasettet merket sensitivt? Da maskeres funnet selv uten en artsregel.
    /// </param>
    public static SensitivityVerdict Evaluate(
        ImportedObservation observation,
        SpeciesSensitivity? rule,
        bool datasetIsSensitive)
    {
        ArgumentNullException.ThrowIfNull(observation);

        if (rule is null) return DatasettEllerIngenting(observation, datasetIsSensitive);

        var harÅpentMaskertInnsyn = rule.AccessCategories.Contains(AccessCategory.A);
        var harBegrensetInnsyn = rule.AccessCategories.Contains(AccessCategory.C);
        var iHekketiden = rule.BreedingWindow?.Contains(observation.DateTimeCollected) ?? false;

        // Har regelen et hekkevindu og funnet ligger utenfor, gjelder den ikke.
        if (rule.AccessCategories.Count == 0
            || (rule.BreedingWindow is not null && !iHekketiden))
        {
            return DatasettEllerIngenting(observation, datasetIsSensitive);
        }

        // HEKKETIDEN SLÅR ALT, OG DEN SLÅR FØR ATFERDSSJEKKEN. Et funn i hekketiden
        // maskeres uansett hvilken atferd regelen ellers krever, og uansett
        // innsynskategori — også om kategorien alene ville gitt «skjul». Det er
        // Artskart 2s rekkefølge, og den er bevart.
        if (iHekketiden) return SensitivityVerdict.Masker(rule.CellSize, rule.ValidScientificName);

        // ATFERD: KREVER REGELEN EN ATFERD SOM FUNNET IKKE HAR, GJELDER DEN IKKE.
        // Merk at et funn UTEN registrert atferd dermed går fri. Artskart 2 har en
        // kommentar om nettopp det — «As of now we assume that no behavior means not
        // sensitive» — og det er en bevisst, men diskutabel, antakelse.
        if (rule.Behaviors is { Count: > 0 }
            && !observation.BehaviorIds.Any(id => rule.Behaviors.Any(b => (int)b == id)))
        {
            return DatasettEllerIngenting(observation, datasetIsSensitive);
        }

        if (harÅpentMaskertInnsyn) return SensitivityVerdict.Masker(rule.CellSize, rule.ValidScientificName);

        // KATEGORI C ELLER RUTESTØRRELSE 0 BETYR SKJUL. I Artskart 2 faller alt som
        // kommer hit til «skjul» uansett — de to siste grenene gir samme svar, så den
        // eksplisitte betingelsen er i praksis uten virkning. Beholdt som dokumentasjon
        // av hva som var ment.
        _ = harBegrensetInnsyn || rule.CellSize == 0;

        return SensitivityVerdict.Skjul(rule.ValidScientificName);
    }

    /// <summary>
    /// Ingen artsregel traff. Da avgjør datasettet: er det merket sensitivt, maskeres
    /// funnet likevel; ellers er det ikke sensitivt.
    /// </summary>
    private static SensitivityVerdict DatasettEllerIngenting(
        ImportedObservation observation, bool datasetIsSensitive) =>
        datasetIsSensitive
            ? SensitivityVerdict.MaskerHeleDatasettet(observation.DatasetId ?? string.Empty)
            : SensitivityVerdict.IkkeSensitiv;
}
