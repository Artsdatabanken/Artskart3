namespace Artskart3.Core.Application.Maintenance;

/// <summary>
/// Tellebufferne og de avledede tabellene importen eier.
///
/// REKKEFØLGEN ER HELE POENGET, og den er ikke en preferanse:
///
///   1. <see cref="UgyldiggjørAsync"/> FØR første rad skrives
///   2. importer
///   3. <see cref="ByggOmAsync"/> etterpå
///
/// Uten steg 1 svarer bufferne fra gamle tall i hele import- og byggevinduet, og
/// kontrakten er at en buffer skal gi NØYAKTIG det tellingen gir. Avviker den, er den
/// feil — og feilen vises som gale tall på kartet uten en eneste feilmelding.
///
/// <c>SourceRows</c>-VAKTEN ERSTATTER IKKE STEG 1. Oppslaget nekter å bruke en buffer
/// der radantallet i <c>ObservationEntityIndex</c> har flyttet seg, men den fanger bare
/// en import som ENDRER RADANTALLET. En <c>UPDATE</c> som bytter verdier, en sletting og
/// innsetting som går opp i null, eller en koordinatretting slipper forbi.
/// </summary>
public interface ICountCacheMaintenance
{
    /// <summary>
    /// Setter <c>Status</c> til <c>'Building'</c> i begge tilstandstabellene. Oppslaget
    /// leser bare <c>'Ready'</c>, så kallene faller tilbake til live aggregering —
    /// riktige svar, bare tregere.
    /// </summary>
    Task UgyldiggjørAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Setter <c>Status</c> tilbake til <c>'Ready'</c> uten å bygge noe.
    ///
    /// BARE NÅR IMPORTEN IKKE SKREV EN ENESTE RAD. En natt uten nye poster er det
    /// normale utfallet, og da er bufferen like gyldig som før — den skal ikke stå
    /// ugyldig til neste natt bare fordi vi ugyldiggjorde den i forkant. Kalles aldri
    /// etter en import som faktisk skrev noe.
    /// </summary>
    Task GjenopprettAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Bygger områdebufferen, deretter lokasjonsbufferen.
    ///
    /// REKKEFØLGEN ER ET KRAV: lokasjonsbufferen slår opp flerverdi-bøttene sine i
    /// <c>AreaCountCacheBucketMember</c>, som områdebufferen eier, og nekter å bygge på
    /// foreldede. Målt 23. oktober 2026: 827 s + 632 s over 134 705 341 indeksrader,
    /// altså omtrent 24 minutter.
    /// </summary>
    Task ByggOmAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Bygger <c>HistoricalAreaLocation</c> på nytt.
    ///
    /// Nye lokaliteter må kobles til de historiske områdene de ligger i, ellers mangler
    /// de i filteret på historiske områder. Uavhengig av tellebufferne — ingen av
    /// byggeskriptene deres leser tabellen — så rekkefølgen mot dem er fri.
    /// </summary>
    Task ByggHistoriskeOmrådekoblingerAsync(CancellationToken cancellationToken);
}
