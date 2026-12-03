using NetTopologySuite.Geometries;
using NetTopologySuite.Simplify;

namespace Artskart3.Core.Application.Services;

/// <summary>
/// Får for lange verdier ned i en Excel-celle.
///
/// Excel tar maksimalt 32 767 tegn per celle, og eksporten har to kilder som går
/// over: lokalitetsgeometrier og nvarchar(MAX)-feltene på ObservationDetail.
/// CSV-en har ingen slik grense og får alltid den fulle verdien — det er bare
/// xlsx-utgaven av raden som behandles her.
/// </summary>
public static class ExcelCellFitter
{
    /// <summary>
    /// Toleransen starter på én meter — lokalitetsgeometriene er i SRID 25833, så
    /// enheten er meter — og dobles til WKT-en får plass.
    /// </summary>
    private const double StartTolerance = 1.0;

    /// <summary>
    /// Nødbrems, ikke en forventning. 16 km toleranse ville visket ut selv et
    /// fylke, og ingen målt geometri er i nærheten av å trenge det: medianen er
    /// 286 tegn, p99 er 22 276, og den verste («Sogneelva», 28 331 punkter) er
    /// 693 600 tegn — altså 21 ganger over grensen, ikke tusen.
    /// </summary>
    private const double MaxTolerance = 16384.0;

    /// <summary>
    /// Forenkler en geometri til WKT-en får plass i en Excel-celle.
    ///
    /// TopologyPreservingSimplifier og ikke Douglas-Peucker rett på: den siste kan
    /// gjøre et polygon ugyldig — selvskjærende ringer, hull som faller utenfor —
    /// og eksporten finnes nettopp for at folk skal kunne åpne geometrien i et
    /// kartprogram. En ugyldig geometri er verre enn en grov.
    /// </summary>
    /// <returns>
    /// WKT-en som skal stå i Excel-cellen, og merknaden som forklarer hva som
    /// skjedde. Merknaden er null når geometrien fikk plass uendret.
    /// </returns>
    public static (string Wkt, string? Note) FitGeometry(Geometry? geometry, string fullWkt)
    {
        if (fullWkt.Length <= ExportColumnRegistry.ExcelMaxCellLength)
        {
            return (fullWkt, null);
        }

        if (geometry is null)
        {
            // Kan ikke skje i praksis — WKT-en kom fra geometrien — men en tom celle
            // er bedre enn en xlsx Excel nekter å åpne.
            return ("", $"Geometrien er {fullWkt.Length} tegn og får ikke plass i en "
                        + "Excel-celle. Bruk CSV-filen.");
        }

        var pointsBefore = geometry.NumPoints;

        for (var tolerance = StartTolerance; tolerance <= MaxTolerance; tolerance *= 2)
        {
            var simplified = TopologyPreservingSimplifier.Simplify(geometry, tolerance);
            var wkt = simplified.AsText();

            if (wkt.Length <= ExportColumnRegistry.ExcelMaxCellLength)
            {
                return (wkt,
                    $"Forenklet med {tolerance:0.###} m toleranse: "
                    + $"{pointsBefore} → {simplified.NumPoints} punkter. "
                    + "CSV-filen har geometrien uforenklet.");
            }
        }

        return ("",
            $"Geometrien har {pointsBefore} punkter og kunne ikke forenkles nok til en "
            + "Excel-celle. Bruk CSV-filen.");
    }

    /// <summary>
    /// Avkorter en for lang tekstcelle. Gjelder i praksis AssociatedReferences, som
    /// er nvarchar(MAX) — to rader av 61 millioner er over grensen.
    /// </summary>
    public static string Truncate(string text)
    {
        if (text.Length <= ExportColumnRegistry.ExcelMaxCellLength)
        {
            return text;
        }

        const string marker = "… [avkortet, se CSV-filen]";
        var cut = ExportColumnRegistry.ExcelMaxCellLength - marker.Length;

        // Ikke del et surrogatpar; et ensomt høyt surrogat blir ugyldig tekst i xlsx-en.
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return string.Concat(text.AsSpan(0, cut), marker);
    }
}
