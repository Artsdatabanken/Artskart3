namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Hekkesesongen til en art, som måned og dag uten år.
///
/// ARTSKART 2 BRUKER <c>Tuple&lt;DateTime, DateTime&gt;</c> og leser bare måned og dag av
/// dem. Årstallet der er støy — det er 1 i det ene tilfellet og dagens år i det andre,
/// og ingen av stedene betyr det noe. Her er typen det den faktisk er.
/// </summary>
/// <param name="StartMonth">Måneden sesongen starter, 1–12.</param>
/// <param name="StartDay">Dagen sesongen starter.</param>
/// <param name="EndMonth">Måneden sesongen slutter, 1–12.</param>
/// <param name="EndDay">Dagen sesongen slutter.</param>
public readonly record struct BreedingWindow(int StartMonth, int StartDay, int EndMonth, int EndDay)
{
    /// <summary>
    /// Ligger datoen i sesongen?
    ///
    /// SESONGEN KAN KRYSSE NYTTÅR, og da er starten et høyere måned/dag-tall enn slutten
    /// — for eksempel 1. november til 15. februar. Sammenligningen må derfor snus for de
    /// vinduene, ellers ville de aldri truffet.
    ///
    /// Mangler datoen, er svaret nei. Det er Artskart 2s oppførsel, og det er den
    /// forsiktige: uten dato kan vi ikke vite om funnet er i hekketiden.
    /// </summary>
    public bool Contains(DateTime? dato)
    {
        if (dato is null) return false;

        var start = (StartMonth, StartDay);
        var slutt = (EndMonth, EndDay);
        var funn = (dato.Value.Month, dato.Value.Day);

        return start.CompareTo(slutt) <= 0
            ? funn.CompareTo(start) >= 0 && funn.CompareTo(slutt) <= 0
            : funn.CompareTo(slutt) <= 0 || funn.CompareTo(start) >= 0;
    }
}
