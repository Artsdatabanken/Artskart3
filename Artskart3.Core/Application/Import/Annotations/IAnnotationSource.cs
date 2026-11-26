namespace Artskart3.Core.Application.Import.Annotations;

/// <summary>
/// Hvor annotasjonene kommer fra. Fase 10, plan 4.11.
///
/// TO NIVÅER, SLIK ARTSKART 2 HENTER DEM. De globale er de filterbaserte —
/// <c>GetForDataset(null)</c> — og datasettets er <c>GetForDataset(id)</c>. Begge går til
/// samme endepunkt i tjenesten, men de behandles ulikt av matcheren, så de holdes atskilt
/// hele veien.
///
/// TO IMPLEMENTASJONER ER MENINGEN: én som leser et frosset snapshot fra disk, og én som
/// kaller tjenesten. Riggen skal bruke den første, for tjenesten er levende — de to
/// gullsettsidene kjører åtte timer fra hverandre, og en annotasjon lagt til i mellomtiden
/// ville gitt et avvik som ikke har noe med porten å gjøre.
/// </summary>
public interface IAnnotationSource
{
    /// <summary>
    /// De globale, filterbaserte annotasjonene. Hentes én gang per kjøring, ikke per node.
    /// </summary>
    IReadOnlyList<AnnotationDto> LoadGlobal();

    /// <summary>
    /// Annotasjonene for én node.
    ///
    /// EN NODE UTEN <c>GbifDataSetId</c> FÅR HELE DET GLOBALE SETTET. Målt på node 135,
    /// der <c>GetForDataset(00000000-…)</c> svarer identisk med <c>GetForDataset(null)</c>
    /// — 5 405 annotasjoner i begge. Matcheren fjerner duplikatene, så det er dobbelt
    /// arbeid og ikke dobbel anvendelse, men kilden skal ikke skjule det.
    /// </summary>
    IReadOnlyList<AnnotationDto> LoadForNode(int nodeId);
}
