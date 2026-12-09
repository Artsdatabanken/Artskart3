namespace Artskart3.Core.Application.Import;

/// <summary>
/// Feiltellingen som deaktiverer en datakilde. Port av Artskart 2s
/// <c>ImportState.AddFailCount</c> og <c>ResetFailCount</c>, plan 4.7.1.
///
/// REGELEN ER RAR, OG DEN ER PORTERT MED VILJE. Artskart 2 deaktiverer kilden ved hver
/// femte feil — ikke ved den femte og deretter for alltid — og nullstiller bare når
/// <c>FailCount % 5 != 0</c>. Det siste er det som gjør det hele til et system framfor
/// en teller: står telleren på nøyaktig 5 fordi kilden nettopp ble deaktivert, skal en
/// enkelt vellykket kjøring IKKE viske ut at det skjedde. Noen må se på årsaken og sette
/// <c>UpdateMode</c> tilbake selv.
/// </summary>
public static class ImportStateRules
{
    /// <summary>Hvor mange feil på rad som deaktiverer kilden.</summary>
    public const int FeilGrense = 5;

    /// <summary>
    /// Telleren etter en feilet kjøring, og modusen den gir.
    ///
    /// Returnerer <see cref="ImportUpdateMode.ErrorDisabled"/> når den nye telleren er
    /// et multiplum av fem. Er kilden alt deaktivert manuelt
    /// (<see cref="ImportUpdateMode.Disabled"/> eller
    /// <see cref="ImportUpdateMode.Deleted"/>), beholdes den modusen — importen skal
    /// ikke overskrive et menneskes valg med sitt eget.
    /// </summary>
    public static (int FailCount, ImportUpdateMode UpdateMode) EtterFeil(
        int gjeldendeTeller,
        ImportUpdateMode gjeldendeModus)
    {
        var teller = gjeldendeTeller + 1;

        if (gjeldendeModus is ImportUpdateMode.Disabled or ImportUpdateMode.Deleted)
        {
            return (teller, gjeldendeModus);
        }

        return teller % FeilGrense == 0
            ? (teller, ImportUpdateMode.ErrorDisabled)
            : (teller, gjeldendeModus);
    }

    /// <summary>
    /// Telleren etter en vellykket kjøring.
    ///
    /// NULLSTILLER BARE NÅR TELLEREN IKKE STÅR PÅ EN GRENSE. Står den på 5, 10 eller 15,
    /// ble kilden nettopp deaktivert, og da skal sporet stå. Se klassekommentaren.
    /// </summary>
    public static int EtterSuksess(int gjeldendeTeller) =>
        gjeldendeTeller % FeilGrense == 0 ? gjeldendeTeller : 0;
}
