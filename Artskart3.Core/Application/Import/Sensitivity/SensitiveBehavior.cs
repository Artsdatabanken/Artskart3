namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Atferdene en regel kan være betinget av. Verdiene er <c>Behavior.Id</c> i basen, og
/// de hoppet over 5 — det er ikke en utelatelse her.
/// </summary>
public enum SensitiveBehavior
{
    Moving = 1,
    Feeding = 2,
    Dead = 3,
    Stationary = 4,
    Reproductive = 6,
    PossibleReproductive = 7
}
