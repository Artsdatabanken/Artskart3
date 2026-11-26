using Artskart3.Core.Application.Import.Helpers;
using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.Import.Models;

/// <summary>
/// Én observasjon under bygging, i minnet. Motsvarer Artskart 2s <c>Observation</c>
/// slik den ser ut mens importtaskene jobber på den — før noe skrives.
///
/// EN REN MODELL, IKKE EN ENTITET. Den speiler <c>Observation</c>,
/// <c>ObservationDetail</c> og barnetabellene, men er ikke sporet av EF. Fase 6
/// oversetter den til staging-tabeller; derfor er det heller ingen navigasjons-
/// egenskaper her, bare ID-er og lister.
///
/// FELT SOM IKKE FINNES I ARTSKART 3s SKJEMA LENGER ER LIKEVEL MED:
/// <see cref="InstitutionCode"/> og <see cref="CollectionCode"/> ble fjernet fra
/// <c>Observation</c> av <c>CleanupCompleteFilterSchema</c>, men importen trenger dem
/// underveis — oppslaget går på kode, og en avvist post lagrer kodene i
/// <c>RejectedRecord</c>.
///
/// FELT SOM BEREGNES AV DATABASEN SKAL IKKE SETTES: <c>YearCollected</c> og
/// <c>MonthCollected</c> er beregnede kolonner (<c>datepart</c> av
/// <see cref="DateTimeCollected"/>) i Artskart 3, og finnes derfor ikke her.
/// </summary>
public class ImportedObservation
{
    // --- Identitet og opphav ------------------------------------------------

    /// <summary>
    /// Forretningsnøkkelen, satt av <c>DarwinCoreHelper.CleanDarwinCoreId</c>. Dette er
    /// det som binder posten til en eventuelt eksisterende observasjon.
    /// </summary>
    public string? ProxyId { get; set; }

    public string? OccurrenceId { get; set; }

    public string? CatalogNumber { get; set; }

    public int NodeId { get; set; }

    /// <summary>Institusjonens kanoniske kode, ikke kildens. Brukes til oppslag og i avviste poster.</summary>
    public string? InstitutionCode { get; set; }

    /// <summary>Samlingens kode. Tom verdi i kilden settes lik institusjonskoden.</summary>
    public string? CollectionCode { get; set; }

    /// <summary><c>Organization.Id</c> for type 1 (Publisher).</summary>
    public int? InstitutionOrgId { get; set; }

    /// <summary><c>Organization.Id</c> for type 2 (Dataset).</summary>
    public int? DatasetOrgId { get; set; }

    /// <summary>
    /// <c>Organization.Id</c> for type 3 (Project), én rad per prosjekt i
    /// <c>ObservationProject</c>. Artskart 2 skrev disse som
    /// <c>OrganizationRelation</c>-rader; tabellen finnes ikke lenger.
    /// </summary>
    public List<int> ProjectOrgIds { get; } = [];

    // --- Klassifisering ----------------------------------------------------

    public int BasisOfRecordId { get; set; }

    /// <summary>
    /// Atferd. Artskart 2 tillater flere per observasjon, men det er målt 1:1 — og
    /// <c>Observation.BehaviorId</c> i Artskart 3 har bare plass til én. Listen bærer
    /// alle, kolonnen får den som velges. Hva som skal skje når en post har to er et
    /// åpent spørsmål (plan 7.2 punkt 6).
    /// </summary>
    public List<byte> BehaviorIds { get; } = [];

    public int? CategoryId { get; set; }

    public int? ObservationQualityTypeId { get; set; }

    /// <summary>1 = funnet, 2 = <c>Tag.Absent</c>, 3 = <c>Tag.NotRecovered</c>.</summary>
    public byte RegistrationStatusId { get; set; } = 1;

    public HashSet<Tag> Tags { get; } = [];

    // --- Taksonomi ----------------------------------------------------------

    public int TaxonId { get; set; }

    public int MatchedScientificNameId { get; set; }

    public int TaxonGroupId { get; set; }

    /// <summary>Hele <c>TaxonIdHiarchy</c> for taksonet — én rad per nivå i <c>ObservationTaxons</c>.</summary>
    public List<int> TaxonIds { get; } = [];

    // --- Posisjon -----------------------------------------------------------

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public int East { get; set; }

    public int North { get; set; }

    public int? CoordinatePrecisionInMeters { get; set; }

    /// <summary>
    /// Omrisset fra <c>footprintWKT</c>, som tekst. Mellomlager på vei til lokalitetens
    /// geometri — i Artskart 2 er dette <c>Observation.Geometry</c>, en
    /// <c>[NotMapped]</c>-egenskap som aldri lagres på observasjonen.
    /// </summary>
    public string? GeometryWkt { get; set; }

    /// <summary>
    /// Lokaliteten posten hører til. Deles på tvers av observasjoner og skrives først
    /// — <c>LocationId</c> settes når den er lagret (fase 6).
    /// </summary>
    public ImportedLocation? Location { get; set; }

    public int? LocationId { get; set; }

    // --- Datoer -------------------------------------------------------------

    public DateTime DateLastModified { get; set; }

    public DateTime? DateTimeCollected { get; set; }

    public DateTime? DatetimeIdentified { get; set; }

    public DateTime DateTimeRecordImported { get; set; }

    public DateTime DateTimeRecordProcessed { get; set; }

    // --- Tilstand -----------------------------------------------------------

    /// <summary>Hashen fra cache-kolonnen, båret uendret gjennom importen.</summary>
    public int HashCode { get; set; }

    public int ProcessEngineId { get; set; }

    public bool HasErrors { get; set; }

    public bool HasAnnotations { get; set; }

    /// <summary>
    /// Hva som skjedde med hver annotasjon som traff posten. Plan 4.11.4 lag 4.
    ///
    /// IKKE EN KOLONNE. Den skrives ikke til basen — den er rapportering, slik at
    /// kjøringen kan si «annotasjon 4711 traff 83 poster og endret 12» uten at noen må
    /// lese logger. Artskart 2 logger utfallet per post og glemmer det.
    ///
    /// Tom betyr at ingen annotasjon traff. <see cref="HasAnnotations"/> er noe annet:
    /// den er sann bare når en FELTENDRING slo gjennom, og halve annotasjonssettet
    /// flagger eller skjuler uten å endre et felt.
    /// </summary>
    public IReadOnlyList<Annotations.AnnotationOutcome> AnnotationOutcomes { get; set; } = [];

    /// <summary>
    /// Denormalisert kolonne på <c>Observation</c> i Artskart 3. Utledet og ikke
    /// settbar: kommentaren i <c>Observation.cs</c> advarer om at kolonnene må
    /// oppdateres der kildene endres, ellers driver de stille fra hverandre og
    /// filtrene svarer feil uten at noe feiler. Da er det tryggere at den ikke kan
    /// settes feil — særlig fordi maskeringen i fase 8 kan komme til å fjerne
    /// mediefiler.
    /// </summary>
    public bool HasMediaFiles => MediaFiles.Count > 0;

    // --- ObservationDetail --------------------------------------------------

    public string? DatasetId { get; set; }

    public string? DatasetName { get; set; }

    public string? Collector { get; set; }

    public string? IndividualCount { get; set; }

    /// <summary>
    /// Fritekst flere steg skriver til. <c>ImportSimpleProperties</c> kopierer
    /// <c>record.Notes</c> hit, og <c>ImportCheckValidDates</c> legger til etterpå.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Lengdegrensen for <see cref="Notes"/>, lik kolonnen i begge indeksbasene
    /// (<c>ObservationDetails.Notes NVARCHAR(3500)</c>). Se <see cref="AppendNotes"/>
    /// for hvorfor den håndheves i koden og ikke bare av databasen.
    /// </summary>
    public const int NotesMaksLengde = 3500;

    public string? IdentifiedBy { get; set; }

    public string? Locality { get; set; }

    public string? Habitat { get; set; }

    public string? Sex { get; set; }

    public string? DateTimeCollectedStr { get; set; }

    /// <summary>Lagres som én <c>"|"</c>-joinet streng, og kolonnen er <c>NOT NULL</c>.</summary>
    public List<string> AssociatedReferences { get; } = [];

    public string? CollectingMethod { get; set; }

    public string? RecordNumber { get; set; }

    public string? FieldNumber { get; set; }

    public string? MeasurementMethod { get; set; }

    public string? GeoreferenceRemarks { get; set; }

    public string? Preparations { get; set; }

    public string? OtherCatalogNumbers { get; set; }

    public string? RelatedResourceId { get; set; }

    public string? RelationshipOfResource { get; set; }

    public string? TypeStatus { get; set; }

    public string? EventTime { get; set; }

    public int? MaximumElevationInMeters { get; set; }

    public int? MinimumElevationInMeters { get; set; }

    public string? VerbatimDepth { get; set; }

    /// <summary>
    /// Satt helt til slutt, av kjeden: ordboken i <see cref="ImportContext"/>, sortert
    /// på nøkkel og serialisert til JSON.
    /// </summary>
    public string? DynamicProperties { get; set; }

    // --- Barnetabeller ------------------------------------------------------

    public List<ImportedObservationError> Errors { get; } = [];

    public List<ImportedMediaFile> MediaFiles { get; } = [];

    public List<ImportedObservationLink> Links { get; } = [];

    /// <summary>De umaskerte verdiene for en sensitiv observasjon.</summary>
    public ImportedSensitiveData? SensitiveData { get; set; }

    /// <summary>
    /// Sensitivitetsavgjørelsen for posten.
    ///
    /// MEKANISME 1 AV TRE I KONTRAKTEN (plan 4.10.5): ingen rad skal kunne nå
    /// <c>Observation</c> uten at en avgjørelse er beregnet. Standardverdien er
    /// <c>Uavklart</c>, og skrivesiden avviser den — har sensitivitetssteget ikke
    /// kjørt, stopper publiseringen i stedet for å slippe gjennom en umaskert post.
    /// </summary>
    public SensitivityVerdict Sensitivity { get; set; }

    // --- Hjelpere stegene bruker -------------------------------------------

    /// <summary>
    /// Legger til en referanse hvis den ikke står der fra før. Artskart 2 bruker
    /// <c>Union</c>, som er ordinal og skiller mellom store og små bokstaver — to
    /// URL-er som bare avviker i bokstavstørrelse blir altså to referanser.
    /// </summary>
    public void AddAssociatedReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return;
        if (AssociatedReferences.Contains(reference, StringComparer.Ordinal)) return;

        AssociatedReferences.Add(reference);
    }

    /// <summary>
    /// Erstatter referanselisten. Finnes fordi <c>ImportSimpleProperties</c> gjør
    /// nettopp det for GBIF-nodene 40 og 211 — og dermed kaster det
    /// <c>ImportMedia</c> har lagt inn.
    /// </summary>
    public void ReplaceAssociatedReferences(params string[] references)
    {
        AssociatedReferences.Clear();
        AssociatedReferences.AddRange(references);
    }

    public void AddTag(Tag tag) => Tags.Add(tag);

    public void RemoveTag(Tag tag) => Tags.Remove(tag);

    public bool HasTag(Tag tag) => Tags.Contains(tag);

    /// <summary>
    /// Legger på en feilrad og setter <see cref="HasErrors"/>. Posten avvises ikke av
    /// dette — en observasjon med <c>HasErrors</c> importeres, men er merket.
    /// </summary>
    public void AddError(
        RecordValidationCode validationCode,
        string? errorContext = null,
        int? annotationId = null)
    {
        HasErrors = true;
        Errors.Add(new ImportedObservationError
        {
            ValidationCode = validationCode,
            ErrorContext = errorContext,
            AnnotationId = annotationId
        });
    }

    /// <summary>
    /// Føyer tekst på <see cref="Notes"/> uten skilletegn, slik Artskart 2 gjør med
    /// <c>+=</c>. Hvert kallsted bærer sin egen avstand — meldingene i
    /// <c>ImportCheckValidDates</c> har mellomrom bakerst, og de glir derfor sammen med
    /// det som sto der fra før. Det er dagens tekst i 61 millioner rader.
    ///
    /// KUTTER ETTER HVERT TILLEGG, og det er en bevisst felles endring i begge motorene.
    ///
    /// Fram til 15. november 2026 kuttet ingen av dem her, og da sprengte node 40
    /// grensen: en post fikk en advarsel føyd på en <c>Notes</c> som alt var nær 3 500
    /// tegn. Artskart 2 har <c>[MaxLength(3500)]</c> på feltet, men
    /// <c>EFIndexContextFactory</c> slår av valideringen, så verdien gikk rett til SQL
    /// Server — som avviste den. Begge motorene feilet altså noden, A2 på én <c>INSERT</c>
    /// og A3 på hele bunten gjennom <c>SqlBulkCopy</c>. 3,7 millioner poster lot seg
    /// ikke måle på grunn av én verdi.
    ///
    /// HER OG IKKE ETTER STEGKJEDEN, fordi dette er det ene stedet verdien kan vokse
    /// forbi grensen. Hvor kuttet står gir forøvrig samme resultat: når strengen først
    /// er kuttet er den <c>P + "..."</c> der <c>P</c> er de 3 497 første tegnene, og et
    /// nytt tillegg kutter til <c>P + "..."</c> igjen — <c>P</c> er en prefiks av hele
    /// konkatenasjonen uansett. Artskart 2 kutter på de samme tre stedene.
    /// </summary>
    public void AppendNotes(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;

        Notes = ImportValueHelper.DotLeft(Notes + text, NotesMaksLengde);
    }
}
