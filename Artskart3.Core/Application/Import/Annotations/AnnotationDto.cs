namespace Artskart3.Core.Application.Import.Annotations;

/// <summary>
/// Én annotasjon, slik annotasjonstjenesten svarer. Port av Artskart 2s
/// <c>AnnotationResponseDto</c>. Fase 10, plan 4.11.
///
/// FELTNAVNENE FØLGER TJENESTEN, ikke Artskart 3s navnekonvensjoner. DTO-en er en kontrakt
/// mot et API vi ikke eier, og en omdøping her er en stille feil der.
///
/// MÅLT MOT EN FROSSEN FIKSTUR, ikke lest ut av Artskart 2s klasse alene: 6 353 unike
/// annotasjoner hentet 4. november 2026 med <c>10-FrysAnnotasjoner.ps1</c>. Bare de
/// feltene fiksturen faktisk bruker er med — resten av tjenestens svar er utelatt med
/// vilje, for et felt vi ikke leser er et felt vi ikke kan ta feil av.
/// </summary>
public sealed class AnnotationDto
{
    public int Id { get; set; }

    /// <summary>
    /// Observasjonene annotasjonen peker konkret på. 6 333 av 6 353 har denne satt — det
    /// er dem Artskart 2s <c>ShouldTriggerImport</c> klarer å behandle. De 20 som er
    /// tomme er de rent filterbaserte, og det er dem hull A5 mister.
    /// </summary>
    public List<AnnotationObservationDto> Observations { get; set; } = [];

    public List<AnnotationFieldDto> Fields { get; set; } = [];

    public AnnotationActionsDto Actions { get; set; } = new();

    public bool IsDeleted { get; set; }

    /// <summary>
    /// Settes av Artskart 2 under kjøringen for å hoppe over en annotasjon som alt er
    /// behandlet. Den er ikke en del av tjenestens svar, men indekseren leser den
    /// (<c>!a.Skip</c>), så den må finnes.
    /// </summary>
    public bool Skip { get; set; }

    public DateTime DatetimeCreated { get; set; }

    public DateTime DatetimeChanged { get; set; }

    /// <summary>
    /// PRESEDENSEN BYGGER PÅ DEN FEIL FELTET I ARTSKART 2. <c>FilterAnnotations</c>
    /// sorterer stigende på <see cref="DatetimeCreated"/> og <c>ApplyAnnotations</c>
    /// synkende på samme felt — så en annotasjon som er REDIGERT senere taper mot en som
    /// ble opprettet senere. Plan 4.11.3 hull A2 sier sorteringen skal skje ett sted og
    /// på <see cref="DatetimeChanged"/>. Ikke rettet her ennå; se merknaden i
    /// <see cref="AnnotationMatcher"/>.
    /// </summary>
    public string? ScientificName { get; set; }

    public string? ScientificNameWithAuthorship { get; set; }

    public DateTime? ObservationFromDate { get; set; }

    public DateTime? ObservationToDate { get; set; }

    public string? PolygonWkt { get; set; }

    public List<string> StateProvinces { get; set; } = [];

    public bool ExcludePreservedSpecimen { get; set; }

    /// <summary>
    /// Inverterer fylkesfilteret: «alt UTENFOR de valgte fylkene». Satt på alle 6 353
    /// annotasjonene i fiksturen, så den må være med selv om de fleste har den usann.
    /// </summary>
    public bool OutsideSelectedArea { get; set; }

    /// <summary>
    /// NULLBAR, OG DET ER KONTRAKTEN. <c>null</c> betyr «ikke oppgitt», og Artskart 2s
    /// <c>ApplyMarineFilter</c> slipper da alt gjennom. I fiksturen er feltet null paa
    /// ALLE 6 353 annotasjoner — et forste utkast hadde det som <c>bool</c>, og hele
    /// lastingen kastet paa den forste raden.
    /// </summary>
    public bool? Marine { get; set; }

    /// <summary>Samme som <see cref="Marine"/>. Hull A8: begge filtrene er no-op i Artskart 2.</summary>
    public bool? Terrestrial { get; set; }

    public Guid? GbifDataSetId { get; set; }
}

/// <summary>En observasjon annotasjonen peker på, identifisert med <c>ProxyId</c>.</summary>
public sealed class AnnotationObservationDto
{
    public string? ObservationProxyId { get; set; }
}

/// <summary>
/// Ett felt annotasjonen vil endre.
///
/// <see cref="OriginalValue"/> ER EN VAKT, IKKE DOKUMENTASJON. Artskart 2 skriver bare
/// den nye verdien hvis postens nåværende verdi er lik <see cref="OriginalValue"/> — altså
/// hvis kilden ikke har endret seg siden annotasjonen ble laget. Tre unntak der den
/// skrives likevel: lat/lon som er «0», og tom
/// <c>CoordinateUncertaintyInMeters</c>.
/// </summary>
public sealed class AnnotationFieldDto
{
    public string? Name { get; set; }

    public string? OriginalValue { get; set; }

    public string? NewValue { get; set; }
}

/// <summary>
/// Hva annotasjonen skal gjøre.
///
/// MÅLT I FIKSTUREN: 1 620 har <see cref="FlagObservations"/>, 1 581 har
/// <see cref="HideObservations"/>, og 7 har <see cref="AcceptChanges"/> usann. De to
/// første til sammen er omtrent halvparten av settet — og det er nettopp den klassen som
/// setter <c>_annotationIds</c> og tag 7/8 uten å sette <c>HasAnnotations</c>, som
/// rekalkulerer hashen uten andre spor (kapittel 1e), og som under hull A6 aldri
/// tilbakestilles når annotasjonen slettes.
/// </summary>
public sealed class AnnotationActionsDto
{
    public bool FlagObservations { get; set; }

    public bool HideObservations { get; set; }

    /// <summary>
    /// Usann betyr «ikke anvend feltendringene». I Artskart 2 gjør den <c>return</c> og
    /// avbryter dermed HELE løkka, så senere annotasjoner på samme post hoppes stille
    /// over — hull A1, åpent punkt i plan 7.2. Gjelder 7 annotasjoner i fiksturen.
    /// </summary>
    public bool AcceptChanges { get; set; } = true;
}
