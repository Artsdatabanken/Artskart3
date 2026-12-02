using Artskart3.Core.Domain.Entities.Base;

namespace Artskart3.Core.Domain.Entities;

public partial class Observation : BaseEntity
{
    public string? ProxyId { get; set; }

    public DateTime DateLastModified { get; set; }

    public DateTime? DateTimeCollected { get; set; }

    public DateTime DateTimeRecordImported { get; set; }

    public DateTime DateTimeRecordProcessed { get; set; }

    public int NodeId { get; set; }

    public string? CatalogNumber { get; set; }

    // CompleteFilter — erstattet InstitutionId/InstitutionCode og CollectionCode.
    // Kodene som lå i strengkolonnene utledes nå fra Organization.Code.
    //
    // NULLABLE MED VILJE, selv om begge er målt 1:1 per observasjon (61 052 216
    // relasjoner av hver type, nøyaktig like mange som det finnes observasjoner).
    // Å gjøre dem NOT NULL krever ALTER COLUMN over 61M rader: en
    // size-of-data-operasjon under Sch-M-lås, som i tillegg feiler fordi kolonnene
    // er bundet av fremmednøkler, og som EF ville forsøkt å forberede med
    // «UPDATE ... SET = 0 WHERE IS NULL» — der 0 ikke er en gyldig Organization.Id
    // og dermed bryter selve fremmednøkkelen.
    //
    // Gevinsten er marginal; kostnaden er en migrasjon som ikke kan fullføre.
    // Datakvaliteten sikres i stedet av verifiseringen i BackfillAll. Skal det
    // strammes til senere, hører det hjemme i en egen migrasjon i et
    // vedlikeholdsvindu, med FK-ene droppet og lagt tilbake rundt endringen.
    public int? InstitutionOrgId { get; set; }

    public int? DatasetOrgId { get; set; }

    // Denormaliserte filterkolonner, speilet fra ObservationEntityIndex.
    //
    // De tre var allerede denormalisert på indekstabellen, men manglet her — så
    // områdetellingene filtrerte på en kolonne mens listevisningen utledet det
    // samme fra tagger, mediefiler og atferdstabellen, per rad, hver gang.
    //
    // Målt på et selektivt filter (RegistrationStatusId = 2, 0,32 % av tabellen):
    // 1548 ms med tagger mot 89 ms med kolonnen. Kostnaden lå i 193 510 oppslag
    // i klyngeindeksen, ikke i selve predikatet.
    //
    // VEDLIKEHOLD: kolonnene må oppdateres der kildene endres — tagger, medie-
    // filer og atferd. Gjør de ikke det, driver de stille fra hverandre, og
    // filtrene svarer feil uten at noe feiler.

    /// <summary>1 = funnet, 2 = ikke påvist (TagId 5), 3 = ikke gjenfunnet (TagId 6).</summary>
    public byte RegistrationStatusId { get; set; }

    /// <summary>Utledet av MediaFile. Erstatter MediaFiles.Any() i filtrene.</summary>
    public bool HasMediaFiles { get; set; }

    /// <summary>Verifisert 1:1 mot ObservationBehaviors. Null når observasjonen ikke har atferd.</summary>
    public byte? BehaviorId { get; set; }

    public int BasisOfRecordId { get; set; }

    public DateTime? DatetimeIdentified { get; set; }

    public int TaxonId { get; set; }

    public int MatchedScientificNameId { get; set; }

    public int TaxonGroupId { get; set; }

    public int? CategoryId { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public int? CoordinatePrecisionInMeters { get; set; }

    public int East { get; set; }

    public int North { get; set; }

    public int? LocationId { get; set; }

    public string? OccurrenceId { get; set; }

    public int HashCode { get; set; }

    public int ProcessEngineId { get; set; }

    public int? YearCollected { get; set; }

    public int? MonthCollected { get; set; }

    public bool HasErrors { get; set; }

    public bool HasAnnotations { get; set; }

    /// <summary>
    /// Denormalisert fra taggen AnnotatedChanges. Ikke det samme som
    /// <see cref="HasAnnotations"/>, som også teller annoteringer uten endring.
    /// </summary>
    public bool ChangedByAnnotation { get; set; }

    /// <summary>
    /// Denormalisert fra taggen Blocked. true = skjult av annotering. Taggen er kilden,
    /// ikke ObservationQualityTypeId = 3: en eldre Flag-annotering kan overskrive den
    /// verdien mens taggen står.
    /// </summary>
    public bool HiddenByAnnotation { get; set; }

    /// <summary>Denormalisert fra taggen Sensitive.</summary>
    public bool Sensitive { get; set; }

    /// <summary>
    /// Denormalisert fra taggen UnsureIdentification. true = artsbestemmelsen er
    /// USIKKER. Fravær av taggen regnes som sikker, slik gamle Artskart gjorde det
    /// (etiketten der var bokstavelig talt "Vis sikker artsbestemmelse").
    ///
    /// Ikke det samme som taggen Validated, som er ekspertvalidering og et eget
    /// begrep med eget filter i gamle Artskart.
    /// </summary>
    public bool UncertainIdentification { get; set; }

    /// <summary>
    /// Denormalisert fra taggen Unspontaneus. true = INNFØRT forekomst; fravær av
    /// taggen regnes som naturlig.
    ///
    /// Navnet følger domenet, ikke taggen: taggnavnet er feilstavet i både enum og
    /// Tag-tabellen, og vi bærer ikke den skrivefeilen inn i skjema og API. Samme
    /// frihet som ChangedByAnnotation, som heter noe annet enn taggen AnnotatedChanges.
    /// </summary>
    public bool Introduced { get; set; }

    /// <summary>
    /// Denormalisert fra taggen Validated (3). Ekspertvalidering — et eget begrep,
    /// ikke det motsatte av <see cref="UncertainIdentification"/>.
    ///
    /// Finnes utelukkende for eksporten. Ingen filterdimensjon bruker den, så den
    /// har ingen indeks — og taggen er lite selektiv (3 550 778 rader målt på 61M),
    /// så en filtrert indeks over 5,8 % av tabellen ville ikke betalt seg uansett.
    /// </summary>
    public bool Validated { get; set; }

    /// <summary>
    /// Denormalisert fra taggen Blocked (7) — «skjult av annotering» i gamle
    /// Artskart. Ikke det samme som <see cref="ChangedByAnnotation"/>: der er
    /// funnet endret, her er det skjult.
    ///
    /// Bare for eksporten, som <see cref="Validated"/>. 7 267 rader målt på 61M.
    ///
    /// MERK at AK3 ikke filtrerer på den. ObservationFacetType.Blocked finnes i
    /// enumen, men ingen kodesti bruker den, så skjulte funn kommer alltid med i
    /// søkeresultatet. Gamle Artskart har filteret. Egen sak.
    /// </summary>
    public bool Blocked { get; set; }

    /// <summary>
    /// Denormalisert fra taggen QualityIssue (8). 2 062 022 rader målt på 61M.
    ///
    /// IKKE FORVEKSLE MED <see cref="ObservationQualityTypeId"/>, som ser ut som
    /// den skulle vært kilden men ikke er det: 61 044 217 av 61 052 216 rader har
    /// den NULL, og de 7 999 som er satt fordeler seg på «Quality Issue» (737) og
    /// «Quality Issue - Hidden» (7 262). Gamle Artskart eksporterer taggen, ikke
    /// kolonnen, og taggen er den eneste som har data.
    ///
    /// Heller ikke det samme som <see cref="HasErrors"/>, som eksporten viser i
    /// en egen kolonne. HasErrors handler om valideringsfeil ved import — oftest
    /// manglende år i dateTimeCollected.
    /// </summary>
    public bool QualityIssue { get; set; }

    /// <summary>
    /// GBIF sin occurrence-nøkkel, grunnlaget for direktelenken til
    /// gbif.org/occurrence/{id}.
    ///
    /// DEKNINGEN ER DELVIS, OG DET KAN IKKE RETTES HER
    /// Nøkkelen finnes ikke som eget felt noe sted i datagrunnlaget. Gamle
    /// Artskart skriver den inn i Notes ved høsting (DarwinCoreProxyMap), og
    /// backfillen plukker den derfra: 4 726 044 av 61 052 216 rader (7,7 %). For
    /// resten finnes ingen gbifId, og den må hentes fra GBIF-API-et eller mappes
    /// inn av en importsti som ennå ikke er skrevet.
    ///
    /// <see cref="ProxyId"/> er IKKE et alternativ — den er bare
    /// <see cref="OccurrenceId"/> i små bokstaver, ikke en GBIF-nøkkel.
    /// </summary>
    public long? GbifId { get; set; }

    public int? ObservationQualityTypeId { get; set; }

    public virtual BasisOfRecord BasisOfRecord { get; set; } = null!;

    public virtual Category? Category { get; set; }

    public virtual Location? Location { get; set; }

    public virtual TaxonName MatchedScientificName { get; set; } = null!;

    public virtual ICollection<MediaFile> MediaFiles { get; set; } = new List<MediaFile>();

    public virtual ObservationDetail? ObservationDetail { get; set; }

    public virtual ICollection<ObservationError> ObservationErrors { get; set; } = new List<ObservationError>();

    public virtual ICollection<ObservationLink> ObservationLinkLinkedObservations { get; set; } = new List<ObservationLink>();

    public virtual ICollection<ObservationLink> ObservationLinkObservations { get; set; } = new List<ObservationLink>();

    public virtual ObservationQualityType? ObservationQualityType { get; set; }

    public virtual SensitiveObservationDatum? SensitiveObservationDatum { get; set; }

    public virtual Taxon Taxon { get; set; } = null!;

    public virtual ICollection<Behavior> Behaviors { get; set; } = new List<Behavior>();

    public virtual ICollection<Tag> Tags { get; set; } = new List<Tag>();

    public virtual ICollection<Taxon> Taxons { get; set; } = new List<Taxon>();
}
