using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;

namespace Artskart3.Tests.Integration;

/// <summary>
/// Enkel stub som implementerer ITaxonHierarchyService.
/// Returnerer alltid TaxonRankId 22 (species) og tom barneliste.
/// </summary>
internal sealed class StubTaxonHierarchyService : ITaxonHierarchyService
{
    public int? GetTaxonRankId(int taxonId) => 22;

    public List<TaxonTreeNodeDto> GetChildren(int? parentTaxonId) => [];

    public List<TaxonAncestryDto> GetAncestries(IEnumerable<int> taxonIds) =>
        taxonIds.Select(id => new TaxonAncestryDto { Id = id, ParentIds = [] }).ToList();

    public List<int> GetDescendantSpeciesIds(int taxonId) => [];

    public List<int> GetDescendantIdsAtRank(int taxonId, int targetRankId) => [];

    /// <summary>
    /// Fast svar per rangnivå, uavhengig av taksonet. Nok til å vise at eksporten
    /// faktisk spør tjenesten om Rekke, Orden og Familie — testdatabasen har ikke
    /// et taksonhierarki å gå oppover i.
    /// </summary>
    public string? GetScientificNameAtRank(int taxonId, int rankId) => rankId switch
    {
        3 => "Chordata",
        11 => "Passeriformes",
        15 => "Paridae",
        _ => null
    };
}
