using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Artskart3.Core.Application.Import;

/// <summary>
/// Serialiserer en nøkkel/verdi-samling til JSON slik Artskart 2 gjør det.
///
/// TO TING MÅTTE MATCHES, og begge ble funnet ved å sammenligne gullsett lite:
/// 79 174 av 85 411 observasjoner hadde ulik <c>DynamicProperties</c>, og ingen av dem
/// hadde ulike DATA. Kolonnen var ikke sammenlignet av riggen før 3. november 2026.
///
/// 1. SORTERINGEN ER KULTURFØLSOM I ARTSKART 2. <c>RecordsProcessor.cs:279</c> gjør
///    <c>OrderBy(x =&gt; x.Key)</c> uten komparator, og <c>Program.cs</c> setter
///    <c>CurrentCulture = nb-NO</c>. Da sorterer <c>_</c> FØR bokstaver, så
///    <c>_original_ScientificName</c> kommer før <c>IdentificationRemarks</c>. Med
///    <see cref="StringComparer.Ordinal"/> er det omvendt: <c>_</c> er U+005F, altså
///    etter <c>A–Z</c> og før <c>a–z</c>. Det alene ga 37 380 avvik.
///
/// 2. TEGNRØMMINGEN TREFFER ULIKE TEGN. Artskart 2 bruker
///    <c>System.Web.Script.Serialization.JavaScriptSerializer</c>, som skriver ikke-ASCII
///    RÅTT men rømmer de fire HTML-følsomme tegnene <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>
///    og <c>'</c> som <c>\uXXXX</c>. <c>System.Text.Json</c> rømmer som standard BÅDE
///    HTML-tegnene og alt ikke-ASCII.
///
///    Målt i gullsett lite: «Gråor» ble <c>Gråor</c> i Artskart 3 (41 661 avvik), og
///    med <c>UnsafeRelaxedJsonEscaping</c> forsvant de — men da ble ampersanden skrevet
///    som rå <c>&amp;</c>, og 90 poster med forfatternavn som «(J. &amp; C.Presl)» avvek
///    i stedet. Artskart 2 har 91 rader med den rømmet og ingen med den rå.
///
///    Derfor et eksplisitt oppsett: tillat alle Unicode-områder, forby de fire tegnene.
///    <c>JavaScriptEncoder.Create(UnicodeRanges.All)</c> alene holder ikke — den rømmer
///    også <c>+</c>, som Artskart 2 skriver rått.
///
/// SORTERINGEN BURDE VÆRT ORDINAL, og det er verdt å si: en kulturfølsom sortering gjør
/// JSON-strengen avhengig av maskinens kultur og ICU-versjon. To Artskart 2-instanser
/// kan derfor skrive ulik streng for samme data — og siden strengen er med i
/// hash-beregningen, kan det utløse reimport av poster som ikke har endret seg. Det er
/// ført som et punkt i bugdokumentet. Her gjenskapes oppførselen med vilje, fordi
/// gullsettene skal kunne måles til null.
/// </summary>
public static class DynamicPropertyJson
{
    /// <summary>
    /// Artskart 2s sorteringsrekkefølge: kulturfølsom, nb-NO. Eksplisitt kultur og ikke
    /// <c>CurrentCulture</c>, slik at importen gir samme svar uansett hva tråden står på.
    /// </summary>
    private static readonly StringComparer Nøkkelrekkefølge =
        StringComparer.Create(CultureInfo.GetCultureInfo("nb-NO"), ignoreCase: false);

    /// <summary>
    /// Tegnene <c>JavaScriptSerializer</c> rømmer. <c>"</c> og <c>\</c> står ikke her:
    /// de er obligatoriske JSON-rømminger og skrives <c>\"</c> og <c>\\</c> av begge.
    /// </summary>
    private static readonly char[] RømmedeTegn = ['<', '>', '&', '\''];

    private static readonly JsonSerializerOptions Innstillinger = Bygg();

    private static JsonSerializerOptions Bygg()
    {
        var tegnoppsett = new TextEncoderSettings();

        tegnoppsett.AllowRanges(UnicodeRanges.All);
        tegnoppsett.ForbidCharacters(RømmedeTegn);

        return new JsonSerializerOptions { Encoder = JavaScriptEncoder.Create(tegnoppsett) };
    }

    /// <summary>
    /// Samlingen som JSON, sortert på nøkkel. <c>null</c> om den er tom — Artskart 2
    /// skriver ikke <c>{}</c>.
    /// </summary>
    public static string? Serialiser(IReadOnlyDictionary<string, string?> egenskaper)
    {
        ArgumentNullException.ThrowIfNull(egenskaper);

        if (egenskaper.Count == 0) return null;

        var sortert = egenskaper
            .OrderBy(x => x.Key, Nøkkelrekkefølge)
            .ToDictionary(x => x.Key, x => x.Value);

        return JsonSerializer.Serialize(sortert, Innstillinger);
    }
}
