namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Innsynskategoriene i Miljødirektoratets regelverk for sensitive arter. Avgjør om et
/// funn kan vises maskert eller må skjules helt.
/// </summary>
public enum AccessCategory
{
    /// <summary>Åpnet maskert innsyn. Funnet vises, men grovnet til en rute.</summary>
    A,

    /// <summary>Passordbeskyttet innsyn for bestemte brukere.</summary>
    B,

    /// <summary>Begrenset innsyn, gitt av Miljødirektoratet. Funnet skjules.</summary>
    C
}
