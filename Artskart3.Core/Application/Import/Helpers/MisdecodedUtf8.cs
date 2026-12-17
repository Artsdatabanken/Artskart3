using System.Buffers;
using System.Text;
using Artskart3.Core.Application.Import.Models;

namespace Artskart3.Core.Application.Import.Helpers;

/// <summary>
/// Retter UTF-8 som er lest som Windows-1252 eller Latin-1, slik at «Ã¸» blir «ø» og
/// «Ã…» blir «Å». Cachen har slike verdier fra noen kilder.
///
/// Bare sekvenser som dekoder til gyldig UTF-8 byttes ut, så ekte tekst som «Åse» står
/// urørt, og tekst med både riktige og feilkodede tegn blir rettet. Tre-byte-sekvenser
/// rettes bare med ledetegnet «â» (tankestrek, anførselstegn, €), fordi «à»–«ï» er
/// vanlige bokstaver. En sekvens rettes bare hvis den gir et tegn som hører hjemme i
/// slike data (Latin-1, gresk, kyrillisk, vanlige aksenter, tegnsetting), så «Ø•» ikke
/// blir et arabisk tegn. Rettet tekst normaliseres til NFC. Erstatningstegnet U+FFFD kan
/// ikke rettes: den opprinnelige byten er borte.
/// </summary>
public static class MisdecodedUtf8
{
    private const char TwoByteLeadFirst = 'Â';
    private const char TwoByteLeadLast = 'ß';
    private const char ThreeByteLead = 'â';
    private const char NoBreakSpace = ' ';

    // Dobbel feilkoding krever to runder.
    private const int MaxPasses = 2;

    private static readonly Dictionary<char, byte> Cp1252Specials = new()
    {
        ['€'] = 0x80, ['‚'] = 0x82, ['ƒ'] = 0x83, ['„'] = 0x84,
        ['…'] = 0x85, ['†'] = 0x86, ['‡'] = 0x87, ['ˆ'] = 0x88,
        ['‰'] = 0x89, ['Š'] = 0x8A, ['‹'] = 0x8B, ['Œ'] = 0x8C,
        ['Ž'] = 0x8E, ['‘'] = 0x91, ['’'] = 0x92, ['“'] = 0x93,
        ['”'] = 0x94, ['•'] = 0x95, ['–'] = 0x96, ['—'] = 0x97,
        ['˜'] = 0x98, ['™'] = 0x99, ['š'] = 0x9A, ['›'] = 0x9B,
        ['œ'] = 0x9C, ['ž'] = 0x9E, ['Ÿ'] = 0x9F,
    };

    /// <summary>Teksten med feilkodede sekvenser rettet, eller samme instans hvis ingen finnes.</summary>
    public static string? Repair(string? text) => Repair(text, null);

    /// <summary>Som <see cref="Repair(string?)"/>, og kaller <paramref name="onReplaced"/> med hver feilkodede sekvens og tegnet den ble rettet til.</summary>
    public static string? Repair(string? text, Action<string, string>? onReplaced)
    {
        if (text is null) return null;

        var result = text;
        for (var pass = 0; pass < MaxPasses && MayContainMisdecoding(result); pass++)
        {
            var repaired = RepairOnce(result, onReplaced);
            if (ReferenceEquals(repaired, result)) break;
            result = repaired;
        }

        // Kombinerende aksenter (a + ring) slås sammen til ett tegn (å).
        return ReferenceEquals(result, text) ? text : result.Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Retter fritekstfeltene på posten. Identitetsfelt og felt som slås opp mot
    /// referansedata (taksonomi, fylke, kommune, BasisOfRecord) står urørt, så posten
    /// matcher det samme som før.
    /// </summary>
    public static void RepairFreeText(CacheRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        record.Collector = Repair(record.Collector);
        record.IdentifiedBy = Repair(record.IdentifiedBy);
        record.Locality = Repair(record.Locality);
        record.LocationRemarks = Repair(record.LocationRemarks);
        record.Habitat = Repair(record.Habitat);
        record.Okologi = Repair(record.Okologi);
        record.Substrat = Repair(record.Substrat);
        record.Notes = Repair(record.Notes);
        record.FieldNotes = Repair(record.FieldNotes);
        record.EventRemarks = Repair(record.EventRemarks);
        record.CollectingMethod = Repair(record.CollectingMethod);
        record.SamplingProtocol = Repair(record.SamplingProtocol);
        record.SamplingEffort = Repair(record.SamplingEffort);
        record.IdentificationRemarks = Repair(record.IdentificationRemarks);
        record.PreparationType = Repair(record.PreparationType);
        record.DatasetName = Repair(record.DatasetName);
        record.AssociatedReferences = Repair(record.AssociatedReferences);
        record.RightsHolder = Repair(record.RightsHolder);
        record.DynamicProperties = Repair(record.DynamicProperties);
    }

    /// <summary>
    /// <c>LIKE</c>-mønster som finner kandidater i SQL Server. Må brukes med en binær
    /// kollasjon, ellers er tegnklassene ikke kodepunktintervaller.
    /// </summary>
    public static string SqlLikePattern { get; } =
        $"%[{TwoByteLeadFirst}-{TwoByteLeadLast}{ThreeByteLead}][\u0080-¿{string.Concat(Cp1252Specials.Keys)}]%";

    private static bool MayContainMisdecoding(string text) =>
        text.AsSpan().IndexOfAnyInRange(TwoByteLeadFirst, ThreeByteLead) >= 0;

    private static string RepairOnce(string text, Action<string, string>? onReplaced)
    {
        StringBuilder? result = null;
        Span<byte> bytes = stackalloc byte[3];
        var copiedUpTo = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var length = SequenceLength(text[i]);
            if (length == 0 || i + length > text.Length) continue;

            bytes[0] = (byte)text[i];
            var valid = true;
            for (var k = 1; k < length && valid; k++)
                valid = TryContinuationByte(text[i + k], out bytes[k]);

            // «PÅ» + hardt mellomrom er ekte tekst, ikke «Š».
            if (length == 2 && text[i + 1] == NoBreakSpace && text[i] is not ('Â' or 'Ã'))
                continue;

            if (!valid
                || Rune.DecodeFromUtf8(bytes[..length], out var rune, out var consumed) != OperationStatus.Done
                || consumed != length
                || !IsPlausible(rune))
                continue;

            var replacement = rune.ToString();
            onReplaced?.Invoke(text.Substring(i, length), replacement);

            result ??= new StringBuilder(text.Length);
            result.Append(text, copiedUpTo, i - copiedUpTo);
            result.Append(replacement);
            i += length - 1;
            copiedUpTo = i + 1;
        }

        if (result is null) return text;

        result.Append(text, copiedUpTo, text.Length - copiedUpTo);
        return result.ToString();
    }

    private static bool IsPlausible(Rune rune) => rune.Value switch
    {
        // Ikke latinsk utvidet: «Ä»+U+0087 og «Å»+U+0099 i dataene er Latin-2-feil
        // («Bæverfjord, Møre»), og ville blitt «ć» og «ř».
        >= 0x00A0 and <= 0x00FF => true,
        >= 0x0300 and <= 0x030C or 0x0327 or 0x0328 => true, // vanlige kombinerende aksenter
        >= 0x0370 and <= 0x04FF => true, // gresk og kyrillisk
        >= 0x2010 and <= 0x205E => true, // tankestrek, anførselstegn, kulepunkt, ‰
        >= 0x20A0 and <= 0x20CF => true, // valuta
        >= 0x2100 and <= 0x22FF => true, // ™, ℃, piler, matematiske tegn
        _ => false,
    };

    private static int SequenceLength(char c) => c switch
    {
        >= TwoByteLeadFirst and <= TwoByteLeadLast => 2,
        ThreeByteLead => 3,
        _ => 0,
    };

    private static bool TryContinuationByte(char c, out byte value)
    {
        if (c is >= '\u0080' and <= '¿')
        {
            value = (byte)c;
            return true;
        }

        return Cp1252Specials.TryGetValue(c, out value) && value <= 0xBF;
    }
}
