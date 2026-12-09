using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Organizations;

/// <summary>Hva speilingen gjorde.</summary>
public sealed record OrganizationRefreshResult(
    string Kilde, int Read, int Added, int Changed, int Types, int ParentsSet);

/// <summary>
/// Speiler organisasjonsregisteret inn i <c>dbo.Organization</c>.
///
/// HVORFOR DET TRENGS. Importen avviser hver post hvis utgiveren ikke finnes, og den kan
/// ikke opprette en — se <see cref="OrganizationMirrorOptions"/>.
///
/// <c>ObservationCount</c> OG <c>SourceDatasetId</c> SPEILES IKKE. Den første er et
/// resultat av importen i vår base; den andre finnes ikke i kildetabellen.
///
/// UPSERT, ALDRI SLETTING. En organisasjon som forsvinner fra kilden blir stående:
/// <c>Observation.InstitutionOrgId</c> og <c>ObservationProject</c> peker på den.
///
/// ID-ENE BEVARES, og det er hele poenget. <c>Organization.Id</c> er en identity-kolonne,
/// så nye rader settes inn under <c>IDENTITY_INSERT</c>.
/// </summary>
public sealed class OrganizationRefreshService(
    IOrganizationSource kilde,
    ArtskartDbContext db,
    OrganizationMirrorOptions innstillinger,
    ILogger<OrganizationRefreshService> logger)
{
    /// <summary>
    /// Rader per INSERT-setning.
    ///
    /// IKKE ÉN AV GANGEN. Områdespeilingen setter inn én rad per rundtur fordi
    /// geometriene er store; her er radene små og det er 25 943 av dem. Én rundtur per
    /// rad ville vært 25 943 tur-retur til Azure. Ni parametere per rad mot grensen på
    /// 2 100 gir rom for 233 — 200 er valgt med margin.
    /// </summary>
    private const int RaderPerInnsetting = 200;

    /// <summary>Rader per UPDATE-setning i foreldrepasset. To parametere per rad.</summary>
    private const int RaderPerForeldreoppdatering = 500;

    public async Task<OrganizationRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        var iKilden = await kilde.CountAsync(cancellationToken);

        logger.LogInformation(
            "Speiler {Antall} organisasjoner fra {Kilde}", iKilden, kilde.Describe());

        if (iKilden == 0)
        {
            // TOM KILDE ER EN FEIL, IKKE ET TOMT REGISTER. Et tomt organisasjonsregister
            // gjør at importen avviser absolutt alt med InstitutionCodeNotKnown — målt
            // til 2 921 av 2 921 poster på node 387. Det skal ikke kunne skje stille.
            throw new InvalidOperationException(
                $"Organisasjonsregisteret i {kilde.Describe()} er tomt. Uten utgivere "
                + "avviser importen hver post med InstitutionCodeNotKnown; dette er en "
                + "feil i tilkoblingen, ikke et tomt register.");
        }

        var typer = await SpeilTyper(cancellationToken);

        int nye = 0, endrede = 0, lest = 0;
        var sisteId = 0;

        // FORELDRENE SAMLES OPP OG SETTES TIL SLUTT. Organization.ParentId peker på
        // Organization, og en forelder kan ha høyere Id enn barnet — 57 røtter mot
        // 25 886 barn. Settes ParentId ved innsetting, bryter fremmednøkkelen for hvert
        // barn som kommer før sin forelder. Topass gjør rekkefølgen irrelevant.
        var foreldre = new Dictionary<int, int?>();

        while (true)
        {
            var bunt = await kilde.ReadBatchAsync(
                sisteId, innstillinger.BatchSize, cancellationToken);

            if (bunt.Count == 0) break;

            lest += bunt.Count;
            sisteId = bunt[^1].Id;

            var ider = bunt.Select(x => x.Id).ToArray();

            var eksisterende = await db.Set<Organization>()
                .Where(x => ider.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

            var nyeDokumenter = new List<OrganizationDocument>();

            foreach (var dokument in bunt)
            {
                foreldre[dokument.Id] = dokument.ParentId;

                if (eksisterende.TryGetValue(dokument.Id, out var rad))
                {
                    Kopier(dokument, rad);

                    if (db.Entry(rad).State == EntityState.Modified) endrede++;
                }
                else
                {
                    nyeDokumenter.Add(dokument);
                    nye++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);

            if (nyeDokumenter.Count > 0)
            {
                await SettInnAsync(nyeDokumenter, cancellationToken);
            }

            db.ChangeTracker.Clear();

            logger.LogInformation("Speilet {Lest} av {Totalt} organisasjoner", lest, iKilden);
        }

        var satteForeldre = await SettForeldreAsync(foreldre, cancellationToken);

        logger.LogInformation(
            "Organisasjonene er speilet: {Lest} lest, {Nye} nye, {Endrede} endret, "
            + "{Typer} typer, {Foreldre} foreldrekoblinger satt.",
            lest, nye, endrede, typer, satteForeldre);

        return new OrganizationRefreshResult(
            kilde.Describe(), lest, nye, endrede, typer, satteForeldre);
    }

    /// <summary>
    /// Organisasjonstypene, som <c>Organization.OrganizationTypeId</c> peker på.
    ///
    /// FØRST, FØR ORGANISASJONENE. Fremmednøkkelen krever at typen finnes.
    /// <c>OrganizationType.Id</c> er IKKE en identity-kolonne, så den trenger ingen
    /// <c>IDENTITY_INSERT</c> — id-en settes rett.
    /// </summary>
    private async Task<int> SpeilTyper(CancellationToken cancellationToken)
    {
        var fraKilden = await kilde.ReadTypesAsync(cancellationToken);

        if (fraKilden.Count == 0) return 0;

        var eksisterende = await db.Set<OrganizationType>()
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var nå = DateTime.UtcNow;

        foreach (var dokument in fraKilden)
        {
            if (eksisterende.TryGetValue(dokument.Id, out var rad))
            {
                rad.Name = dokument.Name;
                rad.Description = dokument.Description;

                if (db.Entry(rad).State == EntityState.Modified) rad.UpdatedAt = nå;
            }
            else
            {
                db.Set<OrganizationType>().Add(new OrganizationType
                {
                    Id = dokument.Id,
                    Name = dokument.Name,
                    Description = dokument.Description,
                    CreatedAt = nå,
                    UpdatedAt = nå
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        return fraKilden.Count;
    }

    /// <summary>
    /// Setter inn nye organisasjoner med id-ene fra kilden, uten <c>ParentId</c>.
    ///
    /// FLERE RADER PER SETNING, se <see cref="RaderPerInnsetting"/>.
    /// </summary>
    private async Task SettInnAsync(
        List<OrganizationDocument> organisasjoner, CancellationToken cancellationToken)
    {
        foreach (var del in Del(organisasjoner, RaderPerInnsetting))
        {
            var verdier = new List<string>(del.Count);
            var parametere = new List<object?>(del.Count * 9);

            // NULL, IKKE DBNull.Value. EF Core har ingen typemapping for DBNull og
            // kaster «no store type mapping for properties of type DBNull» — den lager
            // DBNull-parameteren selv naar verdien er null.
            foreach (var o in del)
            {
                var n = parametere.Count;

                verdier.Add(
                    $"({{{n}}}, NULL, {{{n + 1}}}, {{{n + 2}}}, {{{n + 3}}}, {{{n + 4}}}, "
                    + $"{{{n + 5}}}, {{{n + 6}}}, {{{n + 7}}}, NULL, "
                    + "SYSUTCDATETIME(), SYSUTCDATETIME(), 0)");

                parametere.Add(o.Id);
                parametere.Add(o.ExternalId);
                parametere.Add(o.Code);
                parametere.Add(o.Name);
                parametere.Add(o.Description);
                parametere.Add(o.OrganizationTypeId);
                parametere.Add(o.DateCreated);
                parametere.Add(o.DateModified);
            }

            // SQL-EN BYGGES I EN LOKAL VARIABEL. Et interpolert streng-argument rett inn i
            // ExecuteSqlRawAsync utloeser EF1002, som er en byggefeil her. Bare
            // plassholderne {0}, {1} ... interpoleres; verdiene gaar som parametere.
            var sql =
                "SET IDENTITY_INSERT dbo.Organization ON; "
                + "INSERT INTO dbo.Organization "
                + "(Id, ParentId, ExternalId, Code, Name, Description, "
                + "OrganizationTypeId, DateCreated, DateModified, ObservationCount, "
                + "CreatedAt, UpdatedAt, IsDeleted) "
                + "VALUES " + string.Join(", ", verdier) + "; "
                + "SET IDENTITY_INSERT dbo.Organization OFF;";

            await db.Database.ExecuteSqlRawAsync(sql, parametere.ToArray()!);
        }
    }

    /// <summary>
    /// Foreldrepasset: setter <c>ParentId</c> når alle radene finnes.
    ///
    /// SKRIVER BARE DER DEN AVVIKER, slik at en uendret kjøring ikke rører 25 886 rader.
    /// </summary>
    private async Task<int> SettForeldreAsync(
        Dictionary<int, int?> foreldre, CancellationToken cancellationToken)
    {
        var medForelder = foreldre.Where(x => x.Value.HasValue).ToList();

        if (medForelder.Count == 0) return 0;

        var satte = 0;

        foreach (var del in Del(medForelder, RaderPerForeldreoppdatering))
        {
            var verdier = new List<string>(del.Count);
            var parametere = new List<object?>(del.Count * 2);

            foreach (var (id, forelder) in del)
            {
                var n = parametere.Count;

                verdier.Add($"({{{n}}}, {{{n + 1}}})");

                parametere.Add(id);
                parametere.Add(forelder!.Value);
            }

            var sql =
                "UPDATE o "
                + "SET ParentId = v.ParentId, UpdatedAt = SYSUTCDATETIME() "
                + "FROM dbo.Organization o "
                + "JOIN (VALUES " + string.Join(", ", verdier) + ") AS v(Id, ParentId) "
                + "ON v.Id = o.Id "
                + "WHERE o.ParentId IS NULL OR o.ParentId <> v.ParentId;";

            satte += await db.Database.ExecuteSqlRawAsync(sql, parametere.ToArray()!);
        }

        return satte;
    }

    /// <summary>
    /// Hvor mange utgivere MAALBASEN har.
    ///
    /// FINNES FOR AA KUNNE STOPPE IMPORTEN. Feiler speilingen mot et tomt register,
    /// avvises hver post med InstitutionCodeNotKnown og kjoringen ser vellykket ut i
    /// Hangfire. ImportJob spoer om dette tallet etter en feil og stopper paa 0.
    /// </summary>
    /// <param name="cancellationToken">Avbryter oppslaget.</param>
    public Task<int> CountInTargetAsync(CancellationToken cancellationToken) =>
        db.Set<Organization>().CountAsync(cancellationToken);

    /// <summary>Feltene kilden og entiteten deler. <c>Id</c> og <c>ParentId</c> er bevisst utenfor.</summary>
    private static void Kopier(OrganizationDocument fra, Organization til)
    {
        til.ExternalId = fra.ExternalId;
        til.Code = fra.Code;
        til.Name = fra.Name;
        til.Description = fra.Description;
        til.OrganizationTypeId = fra.OrganizationTypeId;
        til.DateCreated = fra.DateCreated;
        til.DateModified = fra.DateModified;
        til.UpdatedAt = DateTime.UtcNow;
    }

    private static IEnumerable<List<T>> Del<T>(IReadOnlyList<T> alle, int størrelse)
    {
        for (var i = 0; i < alle.Count; i += størrelse)
        {
            yield return [.. alle.Skip(i).Take(størrelse)];
        }
    }
}
