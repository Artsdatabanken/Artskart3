namespace Artskart3.Core.Application.Import;

/// <summary>
/// Tilstanden en datakilde står i, lagret som <c>int</c> i <c>ImportState.UpdateMode</c>.
/// Port av Artskart 2s <c>UpdateModeEnum</c>, plan 4.7.1.
///
/// TALLVERDIENE ER LAGRET, og rekkefølgen er Artskart 2s. En database som er tatt over
/// fra Artskart 2 har disse verdiene stående i tabellen, så de kan ikke omnummereres.
/// </summary>
public enum ImportUpdateMode
{
    /// <summary>Vanlig drift. Inkrementell lesing fra vannmerket.</summary>
    Ordinary = 0,

    /// <summary>
    /// Full reimport bestilt. Vannmerket nullstilles, alle poster i cachen prosesseres,
    /// og rader i index som ikke lenger finnes i cachen slettes.
    /// </summary>
    ReIndex = 1,

    /// <summary>
    /// Deaktivert av importen selv etter fem feil. <see cref="ImportStateRules"/>.
    /// Settes av maskinen, ikke av et menneske — og krever at noen rydder årsaken før
    /// kilden settes tilbake til <see cref="Ordinary"/>.
    /// </summary>
    ErrorDisabled = 2,

    /// <summary>Deaktivert manuelt. Importen rører den ikke.</summary>
    Disabled = 3,

    /// <summary>Kilden er slettet. Importen rører den ikke.</summary>
    Deleted = 4,

    /// <summary>
    /// Taksonomien skal slås opp på nytt for nodens poster. Artskart 2 bruker den etter
    /// en taksonomioppdatering.
    /// </summary>
    RetryTaxons = 5
}
