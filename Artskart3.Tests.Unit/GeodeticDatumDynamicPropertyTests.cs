using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Models;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Den rene <c>GeodeticDatum</c>-nøkkelen i <c>DynamicProperties</c>.
///
/// DEN ER IKKE KILDENS DATUM. Artskart 2 skriver den bare når en annotasjon har endret
/// geometri, og setter først verdien til «Wgs84» selv. Kildens datum ligger i
/// <c>_original_GeodeticDatum</c> og er alt identisk i de to basene — 611 630 poster.
/// Dette gjelder de 5 734 der Artskart 2 i tillegg skriver den syntetiske verdien.
/// </summary>
public class GeodeticDatumDynamicPropertyTests
{
    private static readonly ImportRunSettings Innstillinger = new()
    {
        NodeId = 22,
        ProcessEngineId = 7,
        ProcessedAt = new DateTime(2026, 11, 27, 3, 0, 0, DateTimeKind.Utc),
        ImportedAt = new DateTime(2026, 11, 27, 3, 0, 0, DateTimeKind.Utc)
    };

    private static CacheRecord Post(string? datum = null) => new()
    {
        Id = "post-a",
        ScientificName = "Bubo bubo",
        Latitude = 62.434006,
        Longitude = 7.975093,
        GeodeticDatum = datum
    };

    /// <summary>
    /// En annotasjon som overstyrer feltene, slik gullsettets 5 734 har.
    ///
    /// <c>OriginalValue</c> MÅ VÆRE POSTENS NÅVÆRENDE VERDI. Vakten fra
    /// <c>AnnotationsHelper.cs:390</c> krever det, ellers anvendes ikke endringen — og da
    /// skrives heller ingen <c>_original_</c>-nøkkel, som er det denne testen måler på.
    /// </summary>
    private static AnnotationMatcher Matcher(params string[] felter)
    {
        var annotasjon = new AnnotationDto
        {
            Id = 37,
            DatetimeCreated = new DateTime(2026, 1, 1),
            DatetimeChanged = new DateTime(2026, 1, 1),
            Actions = new AnnotationActionsDto { AcceptChanges = true },
            Observations = [new AnnotationObservationDto { ObservationProxyId = "post-a" }],
            Fields = [.. felter.Select(x => new AnnotationFieldDto
            {
                Name = x,
                OriginalValue = x switch
                {
                    "Latitude" => "62.434006",
                    "Longitude" => "7.975093",
                    "ScientificName" => "Bubo bubo",
                    _ => string.Empty
                },
                NewValue = x switch
                {
                    "CoordinateUncertaintyInMeters" => "50",
                    "ScientificName" => "Bubo scandiacus",
                    _ => "63.0"
                }
            })]
        };

        return new AnnotationMatcher([annotasjon], []);
    }

    [Fact]
    public void Skriver_wgs84_nar_latitude_er_annotert()
    {
        var utfall = new ImportRecordProcessor([], Matcher("Latitude"))
            .Process(Post("ed50"), Innstillinger);

        utfall.Observation.DynamicProperties.Should().Contain("\"GeodeticDatum\":\"Wgs84\"");
    }

    [Fact]
    public void Skriver_wgs84_nar_longitude_er_annotert()
    {
        var utfall = new ImportRecordProcessor([], Matcher("Longitude"))
            .Process(Post(), Innstillinger);

        utfall.Observation.DynamicProperties.Should().Contain("\"GeodeticDatum\":\"Wgs84\"");
    }

    /// <summary>
    /// Er BARE usikkerheten annotert, lar Artskart 2 datumet stå — og skriver kildens
    /// verdi, ikke «Wgs84». Her er forskjellen mellom de to grenene.
    /// </summary>
    [Fact]
    public void Skriver_kildens_datum_nar_bare_usikkerheten_er_annotert()
    {
        var utfall = new ImportRecordProcessor([], Matcher("CoordinateUncertaintyInMeters"))
            .Process(Post("Wgs84 fra kilden"), Innstillinger);

        utfall.Observation.DynamicProperties.Should().Contain("\"GeodeticDatum\":\"Wgs84 fra kilden\"");
    }

    [Fact]
    public void Skriver_ingenting_nar_bare_usikkerheten_er_annotert_og_kilden_er_taus()
    {
        var utfall = new ImportRecordProcessor([], Matcher("CoordinateUncertaintyInMeters"))
            .Process(Post(datum: null), Innstillinger);

        (utfall.Observation.DynamicProperties ?? string.Empty)
            .Should().NotContain("\"GeodeticDatum\"");
    }

    /// <summary>
    /// Uten geometri-annotasjon skrives den ikke. Dette er vakten mot å legge nøkkelen
    /// på alle 611 630 postene som har et datum — Artskart 2 har den på 5 734.
    /// </summary>
    [Fact]
    public void Skriver_ingenting_nar_annotasjonen_ikke_rorer_geometri()
    {
        var utfall = new ImportRecordProcessor([], Matcher("ScientificName"))
            .Process(Post("ed50"), Innstillinger);

        (utfall.Observation.DynamicProperties ?? string.Empty)
            .Should().NotContain("\"GeodeticDatum\":");
    }

    [Fact]
    public void Skriver_ingenting_uten_annotasjoner()
    {
        var utfall = new ImportRecordProcessor([], annotations: null)
            .Process(Post("ed50"), Innstillinger);

        (utfall.Observation.DynamicProperties ?? string.Empty)
            .Should().NotContain("\"GeodeticDatum\":");
    }
}
