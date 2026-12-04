using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Validation;
using System.Text.Json;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

public class ObservationDetailTextTests
{
    [Theory]
    [InlineData("2005-03-28/2005-04-03", null, "2005-03-28", "2005-04-03")]
    [InlineData("2005-03-28/2005-04-03", "00:00:00/00:00:00", "2005-03-28", "2005-04-03")]
    [InlineData("2012-08-28/2012-08-29", "10:35:00/12:00:00", "2012-08-28T10:35", "2012-08-29T12:00")]
    [InlineData("2006-05-27/2006-05-28", "3:25/08:15", "2006-05-27T03:25", "2006-05-28T08:15")]
    [InlineData("1966-01-01 00:00:00/1967-01-01 00:00:00", null, "1966-01-01", "1967-01-01")]
    [InlineData("2020-06-01T22:30/2020-06-02T06:00", "10:00/12:00", "2020-06-01T22:30", "2020-06-02T06:00")]
    [InlineData("1993-05/1993-06", "10:00/12:00", "1993-05", "1993-06")]
    [InlineData("1902/1918", null, "1902", "1918")]
    [InlineData("2004-6-15/2004-07-20", null, "2004-06-15", "2004-07-20")]
    [InlineData("2009-07-07/10", null, "2009-07-07", "2009-07-10")]
    [InlineData("2021-07-26/09-01", null, "2021-07-26", "2021-09-01")]
    [InlineData("1995-12-23/1996-01-01", null, "1995-12-23", "1996-01-01")]
    public void Period_ReadsIntervalsWithTheSourcePrecision(string eventDate, string? eventTime, string start, string end)
    {
        ObservationEventPeriod.Parse(eventDate, eventTime).Should().Be(new ObservationPeriodDto(start, end));
    }

    [Theory]
    [InlineData("2017-09-28/2017-09-28", "10:00:00/12:00:00")]
    [InlineData("2024-06-27T10:54Z/2024-06-27T10:58Z", null)]
    [InlineData("2024-06-27T23:30Z/2024-06-28T01:00Z", null)]
    [InlineData("2024-06-27T10:54+02:00/2024-06-29T10:58+02:00", null)]
    [InlineData("٢٠٢٤-٠٦-٢٧/٢٠٢٤-٠٦-٢٨", null)]
    [InlineData("２０２４-06-27/2024-06-28", null)]
    [InlineData("2013-09-26 09:00:00/18:00:00", null)]
    [InlineData("1900-07-09", null)]
    [InlineData("2009", null)]
    [InlineData("05.12.2019/06.12.2019", null)]
    [InlineData("2010-05-01/2009-05-01", null)]
    [InlineData("2010-02-30/2010-03-01", null)]
    [InlineData("2010-13/2011-01", null)]
    [InlineData("2010-01-01/2010-01-02/2010-01-03", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Period_IsOnlyGivenForAValidIntervalBetweenDifferentDates(string? eventDate, string? eventTime)
    {
        ObservationEventPeriod.Parse(eventDate, eventTime).Should().BeNull();
    }

    [Theory]
    [InlineData("Omtrent midt på sletta Activity: Display/Song. Validationstatus: Approved Documented", "Omtrent midt på sletta")]
    [InlineData("Hann matet utfløyet unge Activity: RecentlyFledgedYoung.", "Hann matet utfløyet unge")]
    [InlineData("Under stein Quantity: 1 Individuals ", "Under stein")]
    [InlineData("+2 dupl. http://www.gbif.org/occurrence/6176858420 Mangler koordinat - satt til kommunesenter basert på navn:Hvaler Østfold",
        "+2 dupl.")]
    [InlineData("Visual; boat http://www.gbif.org/occurrence/4011623085", "Visual; boat")]
    [InlineData("http://www.gbif.org/occurrence/5054738189Mangler koordinat/kommune  Oppland  Vaage sn", null)]
    [InlineData("I fjæra.Mangler år DateTimeCollected", "I fjæra.")]
    [InlineData("Det. Lynge", "Det. Lynge")]
    [InlineData("Hul eik. Veldig gammel og grov, mye lav.", "Hul eik. Veldig gammel og grov, mye lav.")]
    [InlineData("Mangler koordinat, men funnet ved bekken. Mangler år på etiketten.", "Mangler koordinat, men funnet ved bekken. Mangler år på etiketten.")]
    [InlineData("Under bark Veldig gammel DateLastModified: 01.01.1900 00:00:00 ", "Under bark")]
    [InlineData("rasteområde (Behavior: stationary, Activity: Staging)", "rasteområde (Behavior: stationary, Activity: Staging)")]
    [InlineData("Overvåking av vannforekomster. Comment NonValid dynamicProperties: \"{\"dataSheetURL\":https://vannmiljo.miljodirektoratet.no/\"",
        "Overvåking av vannforekomster.")]
    [InlineData("Comment NonValid dynamicProperties: \"{\"dataSheetURL\":https://vannmiljo.miljodirektoratet.no/\"", null)]
    [InlineData("Activity: Forage. Validationstatus: Approved Documented", null)]
    [InlineData("Mangler koordinat/kommuneMangler år DateTimeCollected", null)]
    [InlineData("Behavior ikke gjenkjent 'unknownorunrecorded'. ", null)]
    [InlineData("Sensitive observation, some data is hidden or masked", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Notes_KeepOnlyTheObserversOwnComment(string? notes, string? expected)
    {
        ObservationDetailText.ObserverNotes(notes).Should().Be(expected);
    }

    [Fact]
    public void Apply_SeparatesTheValidatorFromWhoIdentifiedTheSpecies()
    {
        var detail = Apply(identifiedBy: "Leif Galten Validator: Frode Falkenberg", properties: """{"IdentificationRemarks":"BIN based"}""");
        detail.IdentifiedBy.Should().Be("Leif Galten");
        detail.IdentificationRemarks.Should().Be("BIN based; Validator: Frode Falkenberg");

        detail = Apply(identifiedBy: "Validator: Andreas Winnem", properties: """{"IdentificationRemarks":"Validator: Andreas Winnem"}""");
        detail.IdentifiedBy.Should().BeNull();
        detail.IdentificationRemarks.Should().Be("Validator: Andreas Winnem");
    }

    [Fact]
    public void Apply_ReadsArtsobservasjonerHabitatAndSubstrateSeparately()
    {
        var detail = Apply(
            habitat: "Bjørke oreskog Substratbeskrivelse:Bjørkelåg",
            properties: """{"habitatRemark":"Bjørke oreskog","substrateRemark":"Bjørkelåg "}""");
        detail.Habitat.Should().Be("Bjørke oreskog");
        detail.Substrate.Should().Be("Bjørkelåg");

        detail = Apply(habitat: "Substratbeskrivelse:urskog", properties: """{"substrateRemark":"urskog"}""");
        detail.Habitat.Should().BeNull();
        detail.Substrate.Should().Be("urskog");

        detail = Apply(habitat: "Bjørke oreskog Substratbeskrivelse:Bjørkelåg", properties: """{"ContinentOcean":"Europe"}""");
        detail.Habitat.Should().Be("Bjørke oreskog");
        detail.Substrate.Should().Be("Bjørkelåg");

        detail = Apply(habitat: "; Oekologi: Kalklågurtbarskog, grunnlendt", properties: """{"ContinentOcean":"Europe"}""");
        detail.Habitat.Should().Be("Oekologi: Kalklågurtbarskog, grunnlendt");
        detail.Substrate.Should().BeNull();
    }

    [Theory]
    [InlineData("3", null, "3", null)]
    [InlineData("3", "Individuals", "3", null)]
    [InlineData("3", "individualCount", "3", null)]
    [InlineData("3", "INDIVIDUAL_COUNT", "3", null)]
    [InlineData("3", "NA", "3", null)]
    [InlineData("12", "Fruit-bodies", "12", "Fruit-bodies")]
    [InlineData("2", "Individuals (1=1 or 2, 2=more than 2, 3=Dominance)", "2", "Individuals (1=1 or 2, 2=more than 2, 3=Dominance)")]
    [InlineData("0.5", "individual per cubic metre", "0.5", "individual per cubic metre")]
    [InlineData("40", "\"% cover\"", "40", "% cover")]
    [InlineData(" ", "Plants", null, null)]
    public void Apply_KeepsTheQuantityTypeUnlessItMeansIndividuals(string count, string? type, string? expectedCount, string? expectedUnit)
    {
        var properties = type is null ? null : JsonSerializer.Serialize(new { OrganismQuantity = count, OrganismQuantityType = type });
        var detail = Apply(count: count, properties: properties);
        detail.Count.Should().Be(expectedCount);
        detail.CountUnit.Should().Be(expectedUnit);
    }

    [Fact]
    public void Apply_LeavesOutAQuantityTypeThatBelongsToNoOrganismQuantity()
    {
        var detail = Apply(count: "3", properties: """{"OrganismQuantityType":"% cover"}""");
        detail.Count.Should().Be("3");
        detail.CountUnit.Should().BeNull();
    }

    [Fact]
    public void Apply_HidesThePeriodAndHabitatOfAMaskedObservation()
    {
        const string properties = """
            {"EventDate":"2008-05-30/2008-06-01","EventTime":"19:00:00/19:00:00","Activity":"Call",
             "habitatRemark":"Under gammel eik ved bekken","substrateRemark":"eik"}
            """;
        var detail = Apply(habitat: "Under gammel eik ved bekken Substratbeskrivelse:eik", properties: properties);
        detail.Activity.Should().Be("Call");
        detail.CollectedPeriod.Should().Be(new ObservationPeriodDto("2008-05-30T19:00", "2008-06-01T19:00"));
        detail.Habitat.Should().Be("Under gammel eik ved bekken");
        detail.Substrate.Should().Be("eik");

        detail = Apply(habitat: "Under gammel eik ved bekken Substratbeskrivelse:eik", properties: properties, sensitive: true);
        detail.Activity.Should().Be("Call");
        detail.CollectedPeriod.Should().BeNull();
        detail.Habitat.Should().BeNull();
        detail.Substrate.Should().BeNull();
    }

    [Theory]
    [InlineData("Life Stage Remarks: none recorded;Source:Rosenberg")]
    [InlineData("""["gbifissue"]""")]
    [InlineData("""{"Activity":12,"EventDate":null}""")]
    public void Apply_IgnoresDynamicPropertiesThatAreNotAnObjectOfStrings(string properties)
    {
        var detail = Apply(properties: properties);
        detail.Activity.Should().BeNull();
        detail.CollectedPeriod.Should().BeNull();
    }

    [Fact]
    public void Apply_IgnoresDynamicPropertiesThatAreNotValidUtf16()
    {
        foreach (var properties in new[] { "{\"Activity\":\"x" + '\ud800' + "y\"}", """{"Activity":"x\ud800y"}""" })
        {
            var detail = Apply(properties: properties, notes: "Under stein");
            detail.Activity.Should().BeNull();
            detail.Notes.Should().Be("Under stein");
        }
    }

    private static ObservationDetailDto Apply(
        string? identifiedBy = null, string? count = null, string? notes = null, string? habitat = null,
        string? properties = null, bool sensitive = false)
    {
        var detail = new ObservationDetailDto();
        ObservationDetailText.Apply(detail, new ObservationDetailSource(identifiedBy, count, notes, habitat, properties), sensitive);
        return detail;
    }
}
