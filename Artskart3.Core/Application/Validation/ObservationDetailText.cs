using System.Text.Json;
using System.Text.RegularExpressions;
using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Validation;

public sealed record ObservationDetailSource(
    bool Sensitive,
    string? IdentifiedBy,
    string? IndividualCount,
    string? Notes,
    string? Habitat,
    string? DynamicProperties);

/// <summary>Gamle Artskart har blandet flere DwC-felt inn i samme kolonne i ObservationDetails.</summary>
public static partial class ObservationDetailText
{
    private const string ValidatorPrefix = "Validator:";

    private static readonly HashSet<string> NoCountUnit = new(StringComparer.OrdinalIgnoreCase)
    {
        "individuals", "individual", "individualCount", "individual_count", "NA",
    };

    public static void Apply(ObservationDetailDto detail, ObservationDetailSource source)
    {
        var properties = ReadProperties(source.DynamicProperties);

        var (identifiedBy, validator) = SplitValidator(source.IdentifiedBy);
        detail.IdentifiedBy = identifiedBy;
        var remarks = properties.GetValueOrDefault("IdentificationRemarks");
        detail.IdentificationRemarks = validator is null || remarks?.Contains(validator, StringComparison.Ordinal) == true
            ? remarks
            : string.Join("; ", new[] { remarks, validator }.OfType<string>());

        // EventDate har eksakt dag også når funndatoen er maskert.
        if (!source.Sensitive)
        {
            detail.CollectedPeriod = ObservationEventPeriod.Parse(
                properties.GetValueOrDefault("EventDate"), properties.GetValueOrDefault("EventTime"));
        }

        detail.Activity = properties.GetValueOrDefault("Activity");
        detail.Count = Text(source.IndividualCount);
        var unit = Text(properties.GetValueOrDefault("OrganismQuantityType")?.Trim('"'));
        detail.CountUnit = detail.Count is not null && unit is not null && !NoCountUnit.Contains(unit) ? unit : null;

        // Habitat-kolonnen for Artsobservasjoner er «{habitatRemark} Substratbeskrivelse:{substrateRemark}».
        var habitatRemark = properties.GetValueOrDefault("habitatRemark");
        var substrateRemark = properties.GetValueOrDefault("substrateRemark");
        detail.Habitat = habitatRemark is null && substrateRemark is null
            ? Text(source.Habitat?.Trim().Trim(';', ','))
            : habitatRemark;
        detail.Substrate = substrateRemark;

        detail.Notes = ObserverNotes(source.Notes);
    }

    public static string? ObserverNotes(string? notes)
    {
        if (notes is null) return null;
        var generated = GeneratedNoteText().Match(notes);
        return Text(generated.Success ? notes[..generated.Index] : notes);
    }

    /// <summary>Gamle Artskart la validatoren inn i IdentifiedBy («Ola Nordmann Validator: Kari Nordmann»).</summary>
    private static (string? IdentifiedBy, string? Validator) SplitValidator(string? identifiedBy)
    {
        var index = identifiedBy?.IndexOf(ValidatorPrefix, StringComparison.Ordinal) ?? -1;
        return index < 0
            ? (Text(identifiedBy), null)
            : (Text(identifiedBy![..index]), Text(identifiedBy[index..]));
    }

    private static Dictionary<string, string> ReadProperties(string? json)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return properties;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return properties;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String && Text(property.Value.GetString()) is { } value)
                    properties.TryAdd(property.Name, value);
            }
        }
        catch (JsonException)
        {
            // Noen kilder har levert DynamicProperties som ikke er gyldig JSON.
        }
        return properties;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Artsobservasjoner og importen i gamle Artskart legger dette etter observatørens kommentar.
    /// Andre kilder har «(Behavior: stationary, Activity: Staging)» inne i selve teksten.
    /// </summary>
    [GeneratedRegex(@"Activity: [\p{L}/]+\.(?=\s|$)|Validationstatus: |Quantity: \d|Behavior: '|Behavior ikke gjenkjent|Mangler år |Mangler koordinat|Mangler BasisOfRecord|BasisOfRecord ikke gjenkjent|Veldig gammel |(?:Comment )?NonValid dynamicProperties:|http://www\.gbif\.org/occurrence/\d|Sensitive observation, some data is hidden or masked")]
    private static partial Regex GeneratedNoteText();
}
