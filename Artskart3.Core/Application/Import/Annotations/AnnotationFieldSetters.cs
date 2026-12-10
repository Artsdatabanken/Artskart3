using System.Globalization;
using Artskart3.Core.Application.Import.Models;

namespace Artskart3.Core.Application.Import.Annotations;

/// <summary>
/// Hvilke felt en annotasjon kan endre, og hvordan de settes. Erstatter Artskart 2s
/// refleksjon i <c>AnnotationsHelper.SetPropertyValue</c>. Plan 4.11.4 lag 1.
///
/// EKSPLISITT TABELL, IKKE REFLEKSJON. Artskart 2 slår opp annotasjonens
/// <c>Field.Name</c> med <c>GetType().GetProperty(name)</c> og gjør ingenting hvis navnet
/// ikke finnes — den logger og returnerer <c>false</c>. En skrivefeil i et feltnavn, eller
/// en omdøping i modellen, gir da stille tap: annotasjonen ser anvendt ut og er det ikke.
///
/// MÅLT: fiksturen fra 4. november 2026 har 6 353 unike annotasjoner og BARE SJU distinkte
/// feltnavn. Hele universet er altså lite nok til å skrives ut, og da fanger kompilatoren
/// en omdøping i <see cref="CacheRecord"/> i stedet for at den blir et driftsproblem.
/// Listen kan dessuten eksponeres til annotasjonsgrensesnittet, så et ugyldig navn ikke
/// kan skrives i utgangspunktet.
///
/// VAKTEN PÅ <c>OriginalValue</c> ER BEVART, inkludert de tre unntakene. Artskart 2 skriver
/// bare den nye verdien hvis postens nåværende verdi er lik annotasjonens
/// <c>OriginalValue</c> — altså hvis kilden ikke har endret seg under annotasjonen.
/// Unntakene er lat og lon som står på «0», og tom
/// <c>CoordinateUncertaintyInMeters</c>: der skrives verdien uansett.
/// </summary>
public static class AnnotationFieldSetters
{
    /// <summary>
    /// Feltnavnene annotasjoner kan bruke, med leser og skriver for hvert. Nøkkelen er
    /// tjenestens navn og sammenlignes ordinært — Artskart 2s refleksjonsoppslag er
    /// også ordinært.
    /// </summary>
    private static readonly Dictionary<string, Felt> Felter = new(StringComparer.Ordinal)
    {
        // Lat og lon er double på CacheRecord, ikke string. Artskart 2 leser dem med
        // ToString() under tråd-kulturen (nb-NO) og bytter komma til punktum før
        // sammenligningen; her formateres de invariant, som gir samme streng uten
        // mellomsteget.
        ["Latitude"] = new(
            r => r.Latitude.ToString(CultureInfo.InvariantCulture),
            (r, v) => r.Latitude = double.Parse(v, CultureInfo.InvariantCulture)),

        ["Longitude"] = new(
            r => r.Longitude.ToString(CultureInfo.InvariantCulture),
            (r, v) => r.Longitude = double.Parse(v, CultureInfo.InvariantCulture)),

        ["CoordinateUncertaintyInMeters"] = new(
            r => r.CoordinateUncertaintyInMeters,
            (r, v) => r.CoordinateUncertaintyInMeters = v),

        ["ScientificName"] = new(
            r => r.ScientificName,
            (r, v) => r.ScientificName = v),

        ["ScientificNameAuthor"] = new(
            r => r.ScientificNameAuthor,
            (r, v) => r.ScientificNameAuthor = v),

        ["IdentificationQualifier"] = new(
            r => r.IdentificationQualifier,
            (r, v) => r.IdentificationQualifier = v),

        ["EstablishmentMeans"] = new(
            r => r.EstablishmentMeans,
            (r, v) => r.EstablishmentMeans = v)
    };

    /// <summary>Feltnavnene tabellen dekker. Til validering og til grensesnittet.</summary>
    public static IReadOnlyCollection<string> KjenteFeltnavn => Felter.Keys;

    public static bool Kjenner(string? feltnavn) =>
        feltnavn is not null && Felter.ContainsKey(feltnavn);

    /// <summary>
    /// Setter feltet hvis vakten tillater det, og gir den FORRIGE verdien tilbake slik at
    /// kalleren kan lagre den under <c>_original_</c>.
    ///
    /// <c>false</c> betyr «ikke anvendt», og det er tre grunner: ukjent feltnavn, en verdi
    /// som ikke kan tolkes, eller at posten er endret siden annotasjonen ble laget.
    /// Artskart 2 skiller ikke mellom dem i returverdien, og det gjør ikke denne heller —
    /// men her logges de ikke bort: kalleren får utfallet og kan rapportere det per
    /// annotasjon (plan 4.11.4 lag 4).
    /// </summary>
    public static bool TrySett(
        CacheRecord record,
        string? feltnavn,
        string? originalValue,
        string? nyVerdi,
        out string? forrigeVerdi,
        out AnnotationSetResult utfall)
    {
        ArgumentNullException.ThrowIfNull(record);

        forrigeVerdi = null;

        if (feltnavn is null || !Felter.TryGetValue(feltnavn, out var felt))
        {
            utfall = AnnotationSetResult.UkjentFelt;

            return false;
        }

        if (string.IsNullOrEmpty(nyVerdi))
        {
            utfall = AnnotationSetResult.TomNyVerdi;

            return false;
        }

        var naa = felt.Les(record) ?? string.Empty;

        forrigeVerdi = naa;

        if (!VaktenTillater(feltnavn, originalValue ?? string.Empty, naa))
        {
            utfall = AnnotationSetResult.KildenErEndret;

            return false;
        }

        try
        {
            felt.Skriv(record, nyVerdi);
        }
        catch (Exception feil) when (feil is FormatException or OverflowException or ArgumentException)
        {
            utfall = AnnotationSetResult.UgyldigVerdi;

            return false;
        }

        utfall = AnnotationSetResult.Anvendt;

        return true;
    }

    /// <summary>
    /// Vakten fra <c>AnnotationsHelper.cs:390</c>, med de tre unntakene bevart ordrett.
    /// </summary>
    private static bool VaktenTillater(string feltnavn, string originalValue, string naa) =>
        originalValue.Equals(naa, StringComparison.InvariantCultureIgnoreCase)
        || (feltnavn is "Latitude" or "Longitude" && naa == "0")
        || (feltnavn == "CoordinateUncertaintyInMeters" && string.IsNullOrWhiteSpace(naa));

    private sealed record Felt(Func<CacheRecord, string?> Les, Action<CacheRecord, string> Skriv);
}

/// <summary>Hvorfor en feltendring ble anvendt eller ikke.</summary>
public enum AnnotationSetResult
{
    Anvendt = 0,

    /// <summary>Feltnavnet finnes ikke i tabellen. I Artskart 2 en stille logglinje.</summary>
    UkjentFelt = 1,

    /// <summary>Annotasjonen har ingen ny verdi. Artskart 2 filtrerer dem bort tidligere.</summary>
    TomNyVerdi = 2,

    /// <summary>
    /// Postens verdi stemmer ikke med annotasjonens <c>OriginalValue</c> — kilden er
    /// endret siden annotasjonen ble laget, og da skal den ikke overskrives.
    /// </summary>
    KildenErEndret = 3,

    /// <summary>Verdien kunne ikke tolkes til feltets type.</summary>
    UgyldigVerdi = 4
}
