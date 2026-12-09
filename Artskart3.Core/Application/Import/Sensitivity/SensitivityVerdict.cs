namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Hva som skal skje med et funn etter sensitivitetsvurderingen.
///
/// PÅKREVD FELT PÅ <c>ImportedObservation</c>, og det er mekanisme 1 av tre i kontrakten
/// i plan 4.10.5: ingen rad skal kunne nå <c>Observation</c> uten at en avgjørelse er
/// beregnet for den. Her er det kompilatoren som håndhever det — <see cref="Uavklart"/>
/// er standardverdien, og skrivesiden avviser den.
/// </summary>
public enum SensitivityAction
{
    /// <summary>
    /// Ingen avgjørelse er tatt. Skal aldri nå skrivesiden — en rad med denne verdien
    /// betyr at sensitivitetssteget ikke har kjørt, og publiseringen skal rulles tilbake.
    /// </summary>
    Uavklart = 0,

    /// <summary>Funnet er ikke sensitivt og skrives uendret.</summary>
    IkkeSensitiv = 1,

    /// <summary>
    /// Koordinat, presisjon og dato grovnes, og originalen bevares i
    /// <c>SensitiveObservationData</c>.
    /// </summary>
    Masker = 2,

    /// <summary>Funnet skal ikke være synlig i det hele tatt.</summary>
    Skjul = 3
}

/// <summary>
/// Avgjørelsen for ett funn, med det som trengs for å utføre den.
/// </summary>
/// <param name="Action">Hva som skal skje.</param>
/// <param name="CellSizeKm">
/// Rutestørrelsen funnet grovnes til, i kilometer. Bare meningsfull for
/// <see cref="SensitivityAction.Masker"/>.
/// </param>
/// <param name="Reason">
/// Artsnavnet eller datasett-id-en som utløste avgjørelsen. Bæres videre som
/// <c>ErrorContext</c> slik Artskart 2 gjør, så beslutningen kan spores i
/// avvisningsloggen.
/// </param>
/// <param name="FromDataset">
/// Kom avgjørelsen fra datasettet i stedet for en artsregel? Da melder Artskart 2
/// <c>DatasetShouldBeMasked</c> i stedet for <c>RecordShouldBeMasked</c>.
///
/// EGET FELT, IKKE UTLEDET. Første utkast utledet dette av at
/// <see cref="CellSizeKm"/> var 0 og <see cref="Reason"/> ikke tom — og det brøt for et
/// sensitivt datasett uten id, der <c>Reason</c> blir tom streng. En test fanget det.
/// </param>
public readonly record struct SensitivityVerdict(
    SensitivityAction Action,
    int CellSizeKm,
    string Reason,
    bool FromDataset = false)
{
    public static SensitivityVerdict IkkeSensitiv { get; } =
        new(SensitivityAction.IkkeSensitiv, 0, string.Empty);

    public static SensitivityVerdict Masker(int cellSizeKm, string reason) =>
        new(SensitivityAction.Masker, cellSizeKm, reason);

    public static SensitivityVerdict Skjul(string reason) =>
        new(SensitivityAction.Skjul, 0, reason);

    /// <summary>
    /// Hele datasettet er sensitivt. Ingen rutestørrelse følger av det — steget grovner
    /// til den minste tabellen.
    /// </summary>
    public static SensitivityVerdict MaskerHeleDatasettet(string datasetId) =>
        new(SensitivityAction.Masker, 0, datasetId, FromDataset: true);

    /// <summary>Krever denne avgjørelsen at koordinat, dato og lokalitet redigeres?</summary>
    public bool KreverRedigering => Action is SensitivityAction.Masker or SensitivityAction.Skjul;

    /// <summary>Varselkoden Artskart 2 fører på posten for samme avgjørelse.</summary>
    public RecordNotificationCode NotificationCode => Action switch
    {
        SensitivityAction.Masker when FromDataset => RecordNotificationCode.DatasetShouldBeMasked,
        SensitivityAction.Masker => RecordNotificationCode.RecordShouldBeMasked,
        SensitivityAction.Skjul => RecordNotificationCode.RecordShouldBeHidden,
        _ => RecordNotificationCode.Ok
    };
}
