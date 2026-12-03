namespace Artskart3.Core.Application.Services.Interfaces;

/// <summary>
/// Fremmedartskategoriene, holdt i minnet så søket ikke må slå dem opp i databasen
/// for hver forespørsel.
/// </summary>
public interface IAlienSpeciesCategoryLookup
{
    /// <summary>Alle fremmedartskategoriene, med kategori-id som nøkkel.</summary>
    IReadOnlyDictionary<int, AlienSpeciesCategoryInfo> Categories { get; }
}

public sealed record AlienSpeciesCategoryInfo(string Name, string Code);
