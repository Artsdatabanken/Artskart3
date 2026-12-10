using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Leser maskeringsrutene fra <c>Maskeringsruter_4x4km</c>, <c>_8x8km</c> og
/// <c>_16x16km</c>.
///
/// HELE TABELLEN LESES, ÉN GANG PER STØRRELSE. 89 736 + 22 608 + 5 784 ruter — til
/// sammen under 120 000 rader — og <see cref="MaskingGridService"/> holder dem i et
/// søketre etterpå. Artskart 2 gjør ett SQL-oppslag med egen tilkobling per sensitiv
/// observasjon.
///
/// EGEN SCOPE PER KALL. Kilden kalles fra en singleton som lever lenger enn en
/// forespørsel, så den kan ikke holde på en injisert kontekst — den ville blitt
/// disponert under den. <see cref="IServiceScopeFactory"/> er mønsteret de andre
/// oppslagskildene bruker: <see cref="EfAreaGeometrySource"/>,
/// <see cref="EfCategoryLookup"/> og <see cref="EfOrganizationRegistry"/>.
///
/// IKKE <c>IDbContextFactory</c>. Den er ikke registrert noe sted — verken workeren
/// eller gullsettesten kaller <c>AddDbContextFactory</c> — så en konstruktør som ber om
/// den feiler ved oppløsning, ikke ved bruk. Det kostet en halv gullsettkjøring å finne.
/// </summary>
public sealed class EfMaskingGridSource : IMaskingGridSource
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EfMaskingGridSource> _logger;

    public EfMaskingGridSource(
        IServiceScopeFactory scopeFactory,
        ILogger<EfMaskingGridSource> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public IReadOnlyList<Geometry> LoadCells(int cellSizeKm)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IArtsKartDbContext>();

        // AsNoTracking: rutene er referansedata og skal aldri skrives tilbake. Uten det
        // ville endringssporeren holdt 118 000 geometrier i live.
        var ruter = cellSizeKm switch
        {
            4 => context.Set<Maskeringsruter4x4km>().AsNoTracking()
                        .Where(x => x.Shape != null).Select(x => x.Shape!).ToList(),
            8 => context.Set<Maskeringsruter8x8km>().AsNoTracking()
                        .Where(x => x.Shape != null).Select(x => x.Shape!).ToList(),
            16 => context.Set<Maskeringsruter16x16km>().AsNoTracking()
                         .Where(x => x.Shape != null).Select(x => x.Shape!).ToList(),
            _ => []
        };

        if (ruter.Count == 0)
        {
            // TOM TABELL ER FORVENTET, OG DET SKAL TEKSTEN SI.
            //
            // Rutenettet er en FORMEL, ikke et datasett: origo (-216 000, 6 326 000)
            // pluss cellestørrelsen. Målt mot kilden ligger alle 118 128 ruter i
            // Maskeringsruter_4x4km, _8x8km og _16x16km eksakt på det gitteret — 0 avvik
            // på alle tre størrelser. Tabellene bærer altså ingen informasjon
            // beregningen ikke har. De er Artskart 2s implementasjon, der A2 gjorde ett
            // SQL-oppslag per sensitiv observasjon.
            //
            // DEN GAMLE TEKSTEN VAR EN ADVARSEL OM «TILBAKEFALL», og den fikk en leser
            // til å spørre om vi hadde glemt å seede noe. Det hadde vi ikke. En advarsel
            // hver kjøring på en tilstand som er korrekt, lærer folk å overse advarsler.
            //
            // NÅR DET VILLE BETYDD NOE: hvis origo eller cellestørrelse endres som et
            // vedtak. Det er en konstant i MaskingGridService som må endres, ikke en
            // tabell som må fylles. Skal rutenettet derimot hentes fra Miljødirektoratet
            // slik verneområdene gjør, må det bygges en henting — ingenting oppdaterer
            // disse tabellene i dag.
            _logger.LogInformation(
                "Maskeringsrutenett {CelleKm} km: tabellen er tom, så maskeringen bruker "
                + "det beregnede rutenettet. Det er forventet — inndelingene er "
                + "identiske, så resultatet blir det samme.", cellSizeKm);
        }
        else
        {
            _logger.LogInformation(
                "Maskeringsrutenett {CelleKm} km: {Antall} ruter lastet.", cellSizeKm, ruter.Count);
        }

        return ruter;
    }
}
