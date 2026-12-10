using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.Import.Annotations;

/// <summary>
/// Anvender annotasjonene på én post. Port av Artskart 2s
/// <c>AnnotationsHelper.ApplyAnnotations</c>. Fase 10, plan 4.11.
///
/// TRE TING SKJER PER ANNOTASJON, i denne rekkefølgen: flagging, skjuling, feltendringer.
/// De to første setter kvalitetstype og tagg; den tredje er den eneste som setter
/// <c>HasAnnotations</c> og tag 9 — og bare hvis en endring faktisk slo gjennom.
///
/// REKKEFØLGEN ER NYESTE FØRST, og det er Artskart 2s. Merk at matcheren sorterer
/// STIGENDE på <c>DatetimeCreated</c> og denne sorterer SYNKENDE på samme felt, så
/// matcherens sortering er uten virkning. Begge bruker opprettelsestid, ikke endringstid,
/// så en annotasjon som er redigert senere taper mot en som ble opprettet senere. Hull A2
/// i plan 4.11.3. Bevart, fordi gullsettet skal måles til null først.
///
/// HASH-REKALKULERINGEN ER IKKE PORTERT. Se <see cref="Anvend"/>.
/// </summary>
public static class AnnotationApplier
{
    /// <summary>
    /// Anvender annotasjonene og gir utfallet per annotasjon tilbake — plan 4.11.4 lag 4.
    /// Artskart 2 logger utfallet og glemmer det; her bæres det ut, slik at «traff
    /// annotasjonen noe?» kan besvares uten å lese logger.
    ///
    /// <para>
    /// HASHEN REGNES IKKE OM HER, og det er et bevisst avvik fra Artskart 2.
    /// <c>AnnotationsHelper.cs:85</c> gjør <c>record.HashCode =
    /// calculator.GetHashCode(record)</c> så snart annotasjonslista ikke er tom. Tre
    /// grunner til å la det ligge:
    /// </para>
    /// <list type="number">
    /// <item>Artskart 3 har ingen hash-kalkulator. <c>ImportSimplePropertiesStep</c>
    /// kopierer kildens hash, og det er verifisert mot cachen: Artskart 3s verdi er lik
    /// <c>DarwinCoreProxies.Hash</c> på alle 2 336 målte poster, Artskart 2s på ingen.</item>
    /// <item>En bit-identisk port er trolig ikke mulig å gjøre trygt.
    /// <c>HashCodeCalculator.GetHashCode</c> ender på <c>sb.ToString().GetHashCode()</c>,
    /// og <c>String.GetHashCode()</c> er STABIL i .NET Framework men RANDOMISERT PER
    /// PROSESS i .NET 5 og senere. En naiv port ville gitt ny verdi for hver kjøring. Å
    /// treffe Artskart 2 krever å reimplementere Frameworks egen strenghash, og det er en
    /// avhengighet til en implementasjonsdetalj Microsoft ikke lover noe om.</item>
    /// <item>Det er en designbeslutning for fase 9, ikke en porteringsdetalj: skal
    /// hashen bety «kilden er endret» (Artskart 3 i dag) eller «kilden eller
    /// annotasjonene er endret» (Artskart 2)? Plan 4.11.4 lag 2 foreslår det første, med
    /// <c>AnnotationStateHash</c> som egen kolonne.</item>
    /// </list>
    /// <para>
    /// Følgen for målingen er kjent og attribuert: 2 421 poster i gullsett medium avviker
    /// på <c>HashCode</c> uten at noen annen målt kolonne gjør det. Se
    /// <c>ForskjellerAK2OgAK3.md</c> kapittel 1e.
    /// </para>
    /// </summary>
    public static IReadOnlyList<AnnotationOutcome> Anvend(
        IReadOnlyList<AnnotationDto> annotasjoner,
        CacheRecord record,
        ImportedObservation observation,
        ImportContext context)
    {
        ArgumentNullException.ThrowIfNull(annotasjoner);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(context);

        var utfall = new List<AnnotationOutcome>(annotasjoner.Count);

        foreach (var a in annotasjoner.OrderByDescending(x => x.DatetimeCreated))
        {
            if (a.Actions.FlagObservations)
            {
                observation.ObservationQualityTypeId = (int)ObservationQuality.QualityIssue;
                LeggTilTagg(observation, Tag.QualityIssue);
                context.AppendDynamicProperty(AnnotasjonsIdNokkel, a.Id.ToString(Tallformat));
            }

            if (a.Actions.HideObservations)
            {
                observation.ObservationQualityTypeId = (int)ObservationQuality.QualityIssueHidden;
                LeggTilTagg(observation, Tag.Blocked);
                context.AppendDynamicProperty(AnnotasjonsIdNokkel, a.Id.ToString(Tallformat));
            }

            // HULL A1: `return`, IKKE `continue`. Artskart 2 avbryter HELE løkka her, så
            // alle annotasjoner med lavere presedens på samme post hoppes stille over —
            // inkludert flagging og skjuling, som ligger over dette punktet for de
            // annotasjonene som ennå ikke er behandlet. Planen kaller det «nesten sikkert
            // en skrivefeil» (7.2 punkt 12), men rettingen endrer resultatet for poster
            // med flere annotasjoner, så den er et åpent punkt. Gjelder 7 annotasjoner i
            // fiksturen. Bevart med vilje.
            if (!a.Actions.AcceptChanges)
            {
                utfall.Add(new AnnotationOutcome(a.Id, AnnotationOutcomeKind.AvbrotResten, 0));

                return utfall;
            }

            var antallEndret = AnvendFelter(a, record, context);

            if (antallEndret > 0)
            {
                observation.HasAnnotations = true;
                LeggTilTagg(observation, Tag.AnnotatedChanges);
            }

            utfall.Add(new AnnotationOutcome(
                a.Id,
                antallEndret > 0 ? AnnotationOutcomeKind.Anvendt : AnnotationOutcomeKind.IngenEndring,
                antallEndret));
        }

        return utfall;
    }

    /// <summary>Nøkkelen Artskart 2 samler annotasjons-ID-ene under.</summary>
    private const string AnnotasjonsIdNokkel = "_annotationIds";

    private static readonly System.Globalization.CultureInfo Tallformat =
        System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>
    /// Feltendringene for én annotasjon. Gir antallet som faktisk slo gjennom.
    ///
    /// ANDRE FORSØK PÅ ARTSNAVN. Slår den vanlige vakten feil for
    /// <c>ScientificName</c> — altså at postens navn ikke er likt annotasjonens
    /// <c>OriginalValue</c> — prøver Artskart 2 én gang til med
    /// <c>ScientificNameWithAuthorship</c> som originalverdi. Grunnen er at posten ofte
    /// bærer navn pluss forfatter («Bubo bubo (L.)») der annotasjonen bare oppgir navnet.
    /// </summary>
    private static int AnvendFelter(AnnotationDto a, CacheRecord record, ImportContext context)
    {
        var endret = 0;

        foreach (var felt in a.Fields.Where(f => !string.IsNullOrEmpty(f.NewValue)))
        {
            if (TrySett(record, context, a.Id, felt.Name, felt.OriginalValue, felt.NewValue))
            {
                endret++;

                continue;
            }

            if (felt.Name == nameof(CacheRecord.ScientificName)
                && !string.IsNullOrWhiteSpace(a.ScientificNameWithAuthorship)
                && TrySett(record, context, a.Id, felt.Name, a.ScientificNameWithAuthorship, felt.NewValue))
            {
                endret++;
            }
        }

        return endret;
    }

    /// <summary>
    /// Setter feltet og fører sporene Artskart 2 fører: kildens verdi under
    /// <c>_original_</c>, og annotasjonens id under <c>_annotationIds</c>. Begge skrives
    /// bare når endringen faktisk slo gjennom.
    /// </summary>
    private static bool TrySett(
        CacheRecord record, ImportContext context, int annotasjonsId,
        string? feltnavn, string? originalValue, string? nyVerdi)
    {
        if (!AnnotationFieldSetters.TrySett(
                record, feltnavn, originalValue, nyVerdi, out var forrige, out _))
        {
            return false;
        }

        context.SaveOriginalValue(feltnavn!, forrige);
        context.AppendDynamicProperty(AnnotasjonsIdNokkel, annotasjonsId.ToString(Tallformat));

        return true;
    }

    private static void LeggTilTagg(ImportedObservation observation, Tag tag)
    {
        if (!observation.HasTag(tag)) observation.AddTag(tag);
    }
}

/// <summary>Hva som skjedde med én annotasjon på én post. Plan 4.11.4 lag 4.</summary>
/// <param name="AnnotationId">Annotasjonen.</param>
/// <param name="Kind">Utfallet.</param>
/// <param name="FeltEndret">Hvor mange feltendringer som slo gjennom.</param>
public readonly record struct AnnotationOutcome(
    int AnnotationId,
    AnnotationOutcomeKind Kind,
    int FeltEndret);

public enum AnnotationOutcomeKind
{
    /// <summary>Minst én feltendring slo gjennom. Posten fikk <c>HasAnnotations</c> og tag 9.</summary>
    Anvendt = 0,

    /// <summary>
    /// Annotasjonen traff posten, men ingen feltendring slo gjennom — typisk fordi
    /// kilden er endret siden annotasjonen ble laget, eller fordi den bare flagger eller
    /// skjuler. Dette er klassen som setter <c>_annotationIds</c> og tag 7/8 uten
    /// <c>HasAnnotations</c>, og som under hull A6 aldri tilbakestilles.
    /// </summary>
    IngenEndring = 1,

    /// <summary>
    /// <c>AcceptChanges</c> var usann, og Artskart 2 avbryter da hele løkka. Annotasjoner
    /// med lavere presedens på samme post ble ikke behandlet. Hull A1.
    /// </summary>
    AvbrotResten = 2
}
