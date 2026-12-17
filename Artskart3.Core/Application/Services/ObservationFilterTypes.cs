using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.Services;

/// <summary>
/// Filtertypene et filter bruker, som én sortert og kommaseparert nøkkel, f.eks. <c>county,period,taxon</c>.
/// Verdiene er ikke med, og standardverdier teller ikke. Uten filter er nøkkelen <see cref="None"/>.
/// </summary>
public static class ObservationFilterTypes
{
    public const string None = "none";

    /// <summary>Plass til alle typene samtidig.</summary>
    public const int MaxLength = 400;

    private static readonly (string Name, Func<IObservationFilter, bool> IsSet)[] Types =
        new (string Name, Func<IObservationFilter, bool> IsSet)[]
        {
            ("basisOfRecord", f => f.BasisOfRecordIds is { Length: > 0 }),
            ("behavior", f => f.BehaviorIds is { Length: > 0 }),
            ("cadastralUnit", f => f.CadastralUnitIds is { Length: > 0 }),
            ("catalogNumber", f => f.ObservationIds is { Length: > 0 }),
            ("category", f => f.CategoryIds is { Length: > 0 }),
            ("changedByAnnotation", f => f.ChangedByAnnotation != null),
            ("coordinatePrecision", f => f.CoordinatePrecision is { From: not null } or { To: not null }),
            ("county", f => f.CountyIds is { Length: > 0 }),
            ("customArea", f => !string.IsNullOrWhiteSpace(f.CustomAreaWkt)),
            ("dataset", f => f.DatasetOrgIds is { Length: > 0 }),
            ("excludeDatasets", f => f.ExcludeDatasets && f.DatasetOrgIds is { Length: > 0 }),
            ("excludeDescendantTaxa", f => !f.IncludeDescendantTaxa && f.TaxonIds is { Length: > 0 }),
            ("hiddenObservations", f => f.HiddenObservations != HiddenObservationFilter.Exclude),
            ("historicalArea", f => f.HistoricalAreaIds is { Length: > 0 }),
            ("introduced", f => f.Introduced != null),
            ("months", f => f.Period?.Months is { Length: > 0 }),
            ("municipality", f => f.MunicipalityIds is { Length: > 0 }),
            ("oceanArea", f => f.OceanAreaIds is { Length: > 0 }),
            ("organization", f => f.OrganizationIds is { Length: > 0 }),
            ("period", f => f.Period is { From: not null } or { To: not null }),
            ("project", f => f.ProjectOrgIds is { Length: > 0 }),
            ("registrationStatus", f => f.RegistrationStatusId != null),
            ("restrictedArea", f => f.RestrictedAreaIds is { Length: > 0 }),
            ("sensitive", f => f.Sensitive != null),
            ("taxon", f => f.TaxonIds is { Length: > 0 }),
            ("taxonGroup", f => f.TaxonGroupIds is { Length: > 0 }),
            ("uncertainIdentification", f => f.UncertainIdentification != null),
            ("withImages", f => f.WithImages != null),
        }
        .OrderBy(type => type.Name, StringComparer.Ordinal)
        .ToArray();

    public static IReadOnlyList<string> All { get; } = Types.Select(type => type.Name).ToArray();

    public static string Of(IObservationFilter? filter)
    {
        if (filter == null) return None;

        var used = Types.Where(type => type.IsSet(filter)).Select(type => type.Name).ToList();
        return used.Count == 0 ? None : string.Join(',', used);
    }
}
