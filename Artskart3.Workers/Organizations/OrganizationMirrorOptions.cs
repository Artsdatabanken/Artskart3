namespace Artskart3.Workers.Organizations;

/// <summary>
/// Oppsett for speilingen av organisasjonsregisteret.
///
/// HVORFOR DEN MÅTTE LAGES. Importen kan ikke opprette en utgiver. <c>ImportRecordIdStep</c>
/// slår opp <c>PublisherByAlias(kode) ?? PublisherByCode(kode)</c>, og finner den ingen,
/// avvises posten med <c>InstitutionCodeNotKnown</c> — det finnes ingen
/// opprettelsesvei. <c>IOrganizationCreator</c> lager bare DATASETT under en utgiver som
/// alt eksisterer, ikke utgiveren selv.
///
/// Målt på en tom base: node 387 ga 2 921 avviste poster og 0 importerte, alle med
/// <c>InstitutionCodeNotKnown</c> og kontekst «TROM». Registeret er altså en
/// forutsetning på samme måte som områdene, ikke noe importen bygger opp underveis.
///
/// KILDEN ER EN EKSISTERENDE ARTSKART 3-INDEKS, samme base som områdene leses fra, og av
/// samme grunn: id-ene må bevares. <c>observation.InstitutionOrgId</c> lagrer
/// organisasjons-id-en, så nye identity-verdier ville koblet observasjonene til feil
/// utgiver.
///
/// MIDLERTIDIG, som områdespeilingen. Den varige kilden hører til steget der RavenDB
/// fjernes — registeret vedlikeholdes i dag i Artskart 2.
/// </summary>
public sealed class OrganizationMirrorOptions
{
    public const string SectionName = "OrganizationMirror";

    /// <summary>
    /// Hvor mange organisasjoner som leses og skrives per runde.
    ///
    /// STØRRE ENN FOR OMRÅDENE. 25 943 rader uten geometri er små, så 1 000 er ingen
    /// belastning — til sammenligning bærer 4 224 områder 82 MB.
    /// </summary>
    public int BatchSize { get; init; } = 1000;

    /// <summary>
    /// Kjør speilingen som et steg i den nattlige importen.
    ///
    /// AV SOM STANDARD, samme begrunnelse som de tre andre speilingene: paritetsriggen
    /// har sine egne registre i gullbasene, og en speiling midt i en måling ville flyttet
    /// grunnlaget.
    /// </summary>
    public bool RefreshBeforeImport { get; init; }
}
