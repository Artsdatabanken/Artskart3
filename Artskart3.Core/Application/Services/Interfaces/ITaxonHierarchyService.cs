using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Services.Interfaces;

/// <summary>
/// Oppstartslastet oppslag for taksonhierarki.
/// Data lastes fra Taxon-tabellen og holdes i minne, oppdateres periodisk.
/// </summary>
public interface ITaxonHierarchyService
{
    /// <summary>
    /// Returnerer TaxonRankId for et gitt taxonId, eller null hvis ukjent.
    /// Brukes for å bestemme hvilken kolonne i ObservationTaxonHierarchy som skal spørres.
    /// </summary>
    int? GetTaxonRankId(int taxonId);

    /// <summary>
    /// Returnerer direkte barn av en gitt taxon som trenoder.
    /// Hvis parentTaxonId er null, returneres rotnodene (kingdom-nivå).
    /// Filtrerer til kun taxoner med observasjoner eller som finnes i landet.
    /// </summary>
    List<TaxonTreeNodeDto> GetChildren(int? parentTaxonId);

    /// <summary>
    /// Returnerer foreldrekjeden (id-er fra rotnivå til nærmeste forelder) for hvert oppgitt taxonId.
    /// Ukjente taxonId-er får en tom kjede. Filtreres ikke på observasjonsantall.
    /// </summary>
    List<TaxonAncestryDto> GetAncestries(IEnumerable<int> taxonIds);

    /// <summary>
    /// Returnerer alle etterkommere på art-nivå (rang 22) for et gitt taxonId.
    /// Brukes for å konvertere høyere-rangs filter til SpeciesTaxonId-oppslag.
    /// </summary>
    List<int> GetDescendantSpeciesIds(int taxonId);

    /// <summary>
    /// Taksonet selv og alle etterkommere med rang <paramref name="lowestRankId"/> eller
    /// høyere (lavere rang-id). For orden (11) er det verdiene ObservationEntityIndex
    /// kan ha i OrderTaxonId for observasjoner under taksonet.
    /// </summary>
    List<int> GetTaxonIdsDownToRank(int taxonId, int lowestRankId);

    /// <summary>
    /// Vitenskapelig navn på taksonet selv eller på nærmeste forfader på et gitt
    /// rangnivå. Null når hierarkiet ikke har noe på nivået.
    ///
    /// Taksonet selv teller med: er funnet bestemt til familie, er familien
    /// taksonets eget navn, ikke en forfaders.
    ///
    /// Eksporten bruker dette for Familie (15), Orden (11) og Rekke (3) i stedet
    /// for tabellen ObservationTaxonHierarchy, som bare ble fylt én gang i
    /// migrasjon 20260702113806 og ikke har noen oppdateringssti — se merknaden i
    /// ImportJob. Oppslaget her leser samme Taxon-data som resten av tjenesten og
    /// er dermed like ferskt som den periodiske innlastingen.
    /// </summary>
    string? GetScientificNameAtRank(int taxonId, int rankId);
}
