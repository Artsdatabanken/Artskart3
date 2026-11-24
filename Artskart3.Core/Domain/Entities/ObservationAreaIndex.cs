namespace Artskart3.Core.Domain.Entities;

/// <summary>
/// Denormalisert indekstabell for raske observasjon-til-entitet-oppslag.
/// EntityTypeId angir hvilken type entitet raden refererer til (se ObservationIndexEntityType).
/// EntityId er den numeriske IDen til entiteten (Area.Fid konvertert til int, eller Organization.Id).
/// </summary>
public class ObservationEntityIndex
{
    public int ObservationId { get; set; }
    public int EntityTypeId { get; set; }
    public int EntityId { get; set; }

    // Denormaliserte observasjonsattributter for rask filtrert telling
    public int TaxonGroupId { get; set; }
    public int? CategoryId { get; set; }
    public int? AlienSpeciesCategoryId { get; set; }
    public int BasisOfRecordId { get; set; }
    public int? CoordinatePrecisionInMeters { get; set; }

    /// <summary>
    /// Innsamlingsmåned, denormalisert fra Observation.
    ///
    /// Måneden ligger implisitt i DateTimeCollected, men DATEPART(month, ...) er
    /// ikke sargbart: columnstore må da levere alle 133 mill. rader ut av
    /// scanningen og beregne funksjonen per rad før filteret slår til. Målt på
    /// Oslo-utsnittet 4271 ms mot 1550 for et sargbart datointervall — og det
    /// til tross for at månedsfilteret slipper gjennom FÆRRE rader (50,3 mot
    /// 126,6 mill.). Estimatet bommet 40x, siden optimizeren ikke kan estimere
    /// en funksjon på en kolonne.
    ///
    /// Verdien er NULL nøyaktig når DateTimeCollected er NULL (958 912 rader),
    /// så kolonnen gir samme svar som før — verifisert til 22 688 357 treff for
    /// sommermånedene med begge formene. Dette er en ren ytelsesendring.
    /// </summary>
    public byte? MonthCollected { get; set; }

    /// <summary>
    /// Denormalisert fra Observation.LocationId.
    ///
    /// Uten den måtte lokasjonssøket joine tilbake til Observation bare for å få
    /// grupperingsnøkkelen, og aggregeringen falt ut av batch mode. Målt på
    /// Oslo-utsnittet: 11 166 ms via Observation, 5116 ms via indekstabellen med
    /// join, og 1415 ms for ren columnstore-aggregering med samme antall grupper.
    ///
    /// Kolonnen endres praktisk talt aldri etter import — en observasjon bytter
    /// ikke lokalitet — så vedlikeholdskostnaden er lav.
    /// </summary>
    public int? LocationId { get; set; }
    public DateTime? DateTimeCollected { get; set; }
    public byte RegistrationStatusId { get; set; }
    public bool HasMediaFiles { get; set; }
    public int? SpeciesTaxonId { get; set; }
    public int? GenusTaxonId { get; set; }
    public int? FamilyTaxonId { get; set; }

    /// <summary>
    /// Ordenen, eller nærmeste høyere takson når observasjonen ikke har noen orden
    /// (for eksempel bare bestemt til klasse). Uten det ville filtre på klasse og
    /// høyere, som gjøres om til ordener, ikke truffet slike observasjoner.
    /// NULL betyr derfor ikke «uten orden», men «uten takson over orden».
    /// </summary>
    public int? OrderTaxonId { get; set; }

    // CompleteFilter — lavselektive filtre som hører hjemme i columnstore.
    // Institusjon har 54 distinkte verdier (~1,13M rader per verdi), samling 1 908
    // (~32k), atferd 6. For alle tre ligger kostnaden i aggregeringen, ikke i å finne
    // radene, så de skal IKKE ha rowstore-indekser. Se kommentaren i DbContext.
    //
    // Datasett er bevisst ikke her — det er ikke 1:1 og ligger i ObservationProject.
    // Katalognummer er heller ikke her — det er tilnærmet unikt, og løses med seek
    // på ObservationId fra typeahead-endepunktet.
    public int? InstitutionOrgId { get; set; }
    public int? DatasetOrgId { get; set; }
    public byte? BehaviorId { get; set; }

    /// <summary>
    /// Denormalisert fra taggen AnnotatedChanges, som kolonnen med samme navn på
    /// Observation. Her for at områdetellingene skal slippe semi-joinen mot
    /// ObservationTags: den kostet 759-1000 ms på negasjonen, der alt annet
    /// columnstore-filter ligger under 10 ms.
    ///
    /// Som de andre lavselektive filterkolonnene: ingen rowstore-indeks, den
    /// betjenes av IX_OEI_Columnstore.
    /// </summary>
    public bool ChangedByAnnotation { get; set; }

    /// <summary>Denormalisert fra taggen Blocked. Se <see cref="ChangedByAnnotation"/>.</summary>
    public bool HiddenByAnnotation { get; set; }

    /// <summary>Denormalisert fra taggen Sensitive. Se <see cref="ChangedByAnnotation"/>.</summary>
    public bool Sensitive { get; set; }

    /// <summary>Denormalisert fra taggen UnsureIdentification. Se <see cref="ChangedByAnnotation"/>.</summary>
    public bool UncertainIdentification { get; set; }

    /// <summary>Denormalisert fra taggen Unspontaneus. Se <see cref="ChangedByAnnotation"/>.</summary>
    public bool Introduced { get; set; }
}
