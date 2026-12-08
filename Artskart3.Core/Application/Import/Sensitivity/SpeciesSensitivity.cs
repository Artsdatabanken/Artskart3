namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Én regel i Miljødirektoratets liste over sensitive arter. Port av Artskart 2s
/// <c>SpeciesSensitivity</c>.
/// </summary>
/// <param name="ScientificNameId">
/// Taksonets navne-id. Regelen slås opp på denne, ikke på navnestrengen.
/// </param>
/// <param name="ValidScientificName">
/// Navnet, som bæres videre som <c>ErrorContext</c> på avgjørelsen. Bare til sporing —
/// oppslaget bruker ikke navnet.
/// </param>
/// <param name="CellSize">
/// Rutestørrelsen i kilometer et maskert funn grovnes til. **0 betyr skjul helt**, ikke
/// «ingen maskering».
/// </param>
/// <param name="AccessCategories">
/// Innsynskategoriene. Tom liste betyr at arten ikke er sensitiv etter denne regelen.
/// </param>
/// <param name="BreedingWindow">
/// Hekkesesongen, hvis regelen bare gjelder i den. <c>null</c> betyr hele året.
/// </param>
/// <param name="Behaviors">
/// Atferdene regelen gjelder for. Tom liste betyr uansett atferd.
/// </param>
public sealed record SpeciesSensitivity(
    int ScientificNameId,
    string ValidScientificName,
    int CellSize,
    IReadOnlyList<AccessCategory> AccessCategories,
    BreedingWindow? BreedingWindow = null,
    IReadOnlyList<SensitiveBehavior>? Behaviors = null);
