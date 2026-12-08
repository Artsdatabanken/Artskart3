using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Organizations;

/// <summary>Hva aliasspeilingen gjorde.</summary>
public sealed record OrganizationAliasRefreshResult(
    string Kilde, int Institusjoner, int Nye, int Konflikter, int UtenOrganisasjon);

/// <summary>
/// Speiler institusjonsaliasene inn i <c>dbo.OrganizationAlias</c>.
///
/// HVORFOR DET ER KRITISK. <c>ImportRecordIdStep</c> slår opp
/// <c>PublisherByAlias(kode) ?? PublisherByCode(kode)</c>. Mangler et alias, treffer
/// ingen av de to, og postene fra den koden avvises med
/// <c>InstitutionCodeNotKnown</c> — de blir ikke feilplassert, de blir borte. Stille
/// datatap i en mengde ingen ser på.
///
/// MATCHES PÅ KODE BLANT UTGIVERE, ikke på <c>RId</c>. Målt i kilden: 57 rader har
/// <c>OrganizationTypeId = 1</c>, alle har en kode, og ingen av kodene er dupliserte —
/// så oppslaget er entydig. Koden alene ville ikke vært nok: <c>TROM</c> finnes to
/// ganger, som utgiver (Id 426, type 1) og som datasettet under den (Id 15566, type 2),
/// og aliaset skal peke på utgiveren.
///
/// UPSERT, ALDRI SLETTING. Et alias som forsvinner fra Raven blir stående — det er
/// nettopp en HISTORISK kode, og kildedata med den koden finnes fortsatt.
/// </summary>
public sealed class OrganizationAliasRefreshService(
    IInstitutionAliasSource kilde,
    ArtskartDbContext db,
    ILogger<OrganizationAliasRefreshService> logger)
{
    /// <summary>Utgivertypen, slik <c>EfOrganizationRegistry</c> definerer den.</summary>
    private const int UtgiverType = 1;

    /// <summary><c>OrganizationAlias.Alias</c> er <c>nvarchar(100)</c>.</summary>
    private const int MaksLengde = 100;

    /// <summary>
    /// Hvor mange aliaser MAALBASEN har.
    ///
    /// FINNES FOR AA KUNNE STOPPE IMPORTEN. Feiler speilingen mot en tom aliastabell,
    /// kan vi ikke skille «ingen aliaser trengs» fra «aliasene mangler» — og i det andre
    /// tilfellet forsvinner poster stille. Staar det aliaser der fra foer, er en feilet
    /// speiling kurant.
    /// </summary>
    /// <param name="cancellationToken">Avbryter oppslaget.</param>
    public Task<int> CountInTargetAsync(CancellationToken cancellationToken) =>
        db.Set<OrganizationAlias>().CountAsync(cancellationToken);

    public async Task<OrganizationAliasRefreshResult> RefreshAsync(
        CancellationToken cancellationToken)
    {
        var utgivere = await db.Set<Organization>()
            .AsNoTracking()
            .Where(x => x.OrganizationTypeId == UtgiverType
                        && x.Code != null && x.Code != "")
            .Select(x => new { x.Id, x.Code })
            .ToListAsync(cancellationToken);

        if (utgivere.Count == 0)
        {
            // INGEN UTGIVERE BETYR AT ORGANISASJONSSPEILINGEN IKKE HAR KJØRT. Da er det
            // ingenting å henge aliasene på, og å melde «0 nye» ville skjult det.
            throw new InvalidOperationException(
                "Fant ingen utgivere (OrganizationTypeId = 1) med kode i basen. "
                + "Organisasjonsspeilingen må kjøre før aliasene.");
        }

        var organisasjonPåKode = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var utgiver in utgivere)
        {
            organisasjonPåKode[utgiver.Code!.Trim()] = utgiver.Id;
        }

        logger.LogInformation(
            "Speiler aliaser for {Antall} utgivere fra {Kilde}",
            organisasjonPåKode.Count, kilde.Describe());

        var institusjoner = await kilde.ReadAsync(
            [.. organisasjonPåKode.Keys], cancellationToken);

        // ALIAS ER UNIK PÅ TVERS AV ORGANISASJONER — IX_OrganizationAlias_Alias er
        // unik. Derfor holdes et oppslag alias -> organisasjon, slik at en kollisjon kan
        // logges og hoppes over framfor å velte hele kjøringen paa en SqlException.
        var eksisterende = await db.Set<OrganizationAlias>()
            .AsNoTracking()
            .ToDictionaryAsync(x => x.Alias, x => x.OrganizationId,
                StringComparer.OrdinalIgnoreCase, cancellationToken);

        int nye = 0, konflikter = 0, utenOrganisasjon = 0;

        foreach (var institusjon in institusjoner)
        {
            if (!organisasjonPåKode.TryGetValue(institusjon.Code.Trim(), out var organisasjonId))
            {
                utenOrganisasjon++;

                continue;
            }

            foreach (var rått in institusjon.Aliases)
            {
                var alias = rått.Trim();

                if (alias.Length == 0 || alias.Length > MaksLengde)
                {
                    if (alias.Length > MaksLengde)
                    {
                        logger.LogWarning(
                            "Aliaset «{Alias}» for {Kode} er lengre enn {Maks} tegn og hoppes over.",
                            alias, institusjon.Code, MaksLengde);
                    }

                    continue;
                }

                if (eksisterende.TryGetValue(alias, out var eierId))
                {
                    if (eierId == organisasjonId) continue;

                    konflikter++;

                    logger.LogWarning(
                        "Aliaset «{Alias}» er alt knyttet til organisasjon {Eier}, men "
                        + "{Kode} (organisasjon {Ny}) oppgir det også. Beholder den "
                        + "eksisterende — IX_OrganizationAlias_Alias er unik.",
                        alias, eierId, institusjon.Code, organisasjonId);

                    continue;
                }

                db.Set<OrganizationAlias>().Add(new OrganizationAlias
                {
                    OrganizationId = organisasjonId,
                    Alias = alias
                });

                eksisterende[alias] = organisasjonId;
                nye++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        logger.LogInformation(
            "Aliasene er speilet: {Institusjoner} institusjoner, {Nye} nye aliaser, "
            + "{Konflikter} konflikter, {Uten} uten organisasjon.",
            institusjoner.Count, nye, konflikter, utenOrganisasjon);

        return new OrganizationAliasRefreshResult(
            kilde.Describe(), institusjoner.Count, nye, konflikter, utenOrganisasjon);
    }
}
