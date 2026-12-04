using System.Text.Json;
using System.Text.RegularExpressions;
using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Validation;

public sealed record ObservationDetailSource(
    string? IdentifiedBy,
    string? IndividualCount,
    string? Notes,
    string? Habitat,
    string? DynamicProperties);

/// <summary>Gamle Artskart har blandet flere DwC-felt inn i samme kolonne i ObservationDetails.</summary>
public static partial class ObservationDetailText
{
    private const string ValidatorPrefix = "Validator:";
    private const string SubstrateLabel = "Substratbeskrivelse:";

    private static readonly HashSet<string> NoCountUnit = new(StringComparer.OrdinalIgnoreCase)
    {
        "individuals", "individual", "individualCount", "individual_count", "NA",
    };

    public static void Apply(ObservationDetailDto detail, ObservationDetailSource source, bool sensitive)
    {
        var properties = ReadProperties(source.DynamicProperties);

        detail.Notes = ObserverNotes(source.Notes);

        var (identifiedBy, validator) = SplitValidator(source.IdentifiedBy);
        detail.IdentifiedBy = identifiedBy;
        var remarks = properties.GetValueOrDefault("IdentificationRemarks");
        detail.IdentificationRemarks = validator is null || remarks?.Contains(validator, StringComparison.Ordinal) == true
            ? remarks
            : string.Join("; ", new[] { remarks, validator }.OfType<string>());

        detail.Activity = properties.GetValueOrDefault("Activity");
        detail.Count = Text(source.IndividualCount);
        // Importen bytter IndividualCount med OrganismQuantity, som enheten hører til.
        var unit = properties.ContainsKey("OrganismQuantity") ? Text(properties.GetValueOrDefault("OrganismQuantityType")?.Trim('"')) : null;
        detail.CountUnit = detail.Count is not null && unit is not null && !NoCountUnit.Contains(unit) ? unit : null;

        // Maskerte funn: EventDate har eksakt dag, og importen skjuler Habitat, men ikke DynamicProperties.
        if (sensitive) return;

        detail.CollectedPeriod = ObservationEventPeriod.Parse(
            properties.GetValueOrDefault("EventDate"), properties.GetValueOrDefault("EventTime"));

        // Habitat-kolonnen for Artsobservasjoner er «{habitatRemark} Substratbeskrivelse:{substrateRemark}».
        var habitatRemark = properties.GetValueOrDefault("habitatRemark");
        var substrateRemark = properties.GetValueOrDefault("substrateRemark");
        if (habitatRemark is null && substrateRemark is null)
        {
            var parts = source.Habitat?.Split(SubstrateLabel, 2);
            habitatRemark = Text(parts?[0].Trim().Trim(';', ','));
            substrateRemark = parts is [_, var substrate] ? Text(substrate) : null;
        }
        detail.Habitat = habitatRemark;
        detail.Substrate = substrateRemark;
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
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            // Noen kilder har levert DynamicProperties som ikke er gyldig JSON eller UTF-16.
        }
        return properties;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Artsobservasjoner og importen i gamle Artskart legger dette etter observatørens kommentar.
    /// Andre kilder har «(Behavior: stationary, Activity: Staging)» inne i selve teksten.
    /// </summary>
    [GeneratedRegex(@"Activity: [\p{L}/]+\.(?=\s|$)|Validationstatus: |Quantity: [0-9]|Behavior: '|Behavior ikke gjenkjent|Mangler år (?:DateTimeCollected|DatetimeIdentified|DateLastModified)|Mangler koordinat(?: - satt til kommunesenter|/kommune)|Mangler BasisOfRecord|BasisOfRecord ikke gjenkjent|Veldig gammel (?:DateTimeCollected|DatetimeIdentified|DateLastModified):|(?:Comment )?NonValid dynamicProperties:|http://www\.gbif\.org/occurrence/[0-9]|Sensitive observation, some data is hidden or masked")]
    private static partial Regex GeneratedNoteText();
}
