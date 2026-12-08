using Artskart3.Core.Application.Taxonomy;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Taxonomy;

/// <summary>
/// Speiler taksonomien fra Artskart 2s dokumentlager inn i Artskart 3s SQL Server.
///
/// FULL REFRESH, IKKE INKREMENTELT. Artskart 2 har to veier: en masselast
/// (<c>TaxonImporter.AddTaxons</c>) og en hendelsesvask
/// (<c>TaxonomyMaintenanceService.ProcessTaxonChanges</c>) med vannmerke i
/// <c>TaxonomyState</c>. Vasken gjør to jobber samtidig — den oppdaterer taksonomien OG
/// re-matcher eksisterende observasjoner. Her gjøres bare den første: 180 000 taksoner
/// er billig å lese om, så vannmerket, hendelsesstrømmen og batchene på 128 er ikke
/// portert. Observasjonene rettes etterpå av <c>TaxonomyObservationUpdater</c>, med
/// settet av endrede taksoner herfra.
///
/// UPSERT, ALDRI HARDSLETTING. Det finnes fremmednøkler <c>Observation → Taxon</c> og
/// <c>Observation → TaxonName</c>, så rader kan ikke slettes og settes inn på nytt.
/// Artskart 2 sier det samme om sine egne data: «Taxon is kept for history - in case
/// records still points towards it». Et takson kilden har slettet, merkes med
/// <c>IsDeleted</c>, og rader som er borte fra kilden blir stående.
///
/// RANGENE KOMMER IKKE FRA RAVENDB. Artskart 2 fyller <c>TaxonRank</c> fra sin egen
/// <c>Category</c>-enum, og <see cref="TaxonomicCategory"/> er den samme listen.
/// </summary>
public sealed class TaxonomyRefreshService
{
    /// <summary>
    /// Taksonene denne kjøringen rørte: lagt til eller endret, de som mistet et navn, og de
    /// som fikk andre egenskaper (kategorien kan da endre seg).
    ///
    /// HVA DE BRUKES TIL. En taksonomiendring rører verken cachens hash eller
    /// prosessmotor-id-en, så importen ville ikke sett de postene som nå har foreldet
    /// taksonkobling. <c>TaxonomyObservationUpdater</c> retter postene på disse taksonene,
    /// slik Artskart 2s <c>TaxonomyMaintenanceService.UpdateObservations</c> gjør.
    /// </summary>
    private readonly HashSet<int> _endrede = [];

    private readonly ITaxonomySource _kilde;
    private readonly ArtskartDbContext _db;
    private readonly TaxonomyOptions _innstillinger;
    private readonly ILogger<TaxonomyRefreshService> _logger;
    private readonly TimeProvider _klokke;

    public TaxonomyRefreshService(
        ITaxonomySource kilde,
        ArtskartDbContext db,
        TaxonomyOptions innstillinger,
        ILogger<TaxonomyRefreshService> logger,
        TimeProvider? klokke = null)
    {
        _kilde = kilde;
        _db = db;
        _innstillinger = innstillinger;
        _logger = logger;
        _klokke = klokke ?? TimeProvider.System;
    }

    public async Task<TaxonomyRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        var start = _klokke.GetUtcNow();

        // Tjenesten er scoped, men å nullstille her gjør den trygg å kalle to ganger på
        // samme instans — ellers ville andre kjøring arvet første kjørings endringer.
        _endrede.Clear();

        _logger.LogInformation("Speiler taksonomien fra {Kilde}", _kilde.Describe());

        var ranger = await OppdaterRanger(cancellationToken);
        var grupper = await OppdaterGrupper(cancellationToken);
        var (taksoner, navn, populærnavn, egenskaper) = await OppdaterTaksoner(cancellationToken);

        var resultat = new TaxonomyRefreshResult(
            _kilde.Describe(), ranger, grupper, taksoner, navn, populærnavn, egenskaper,
            _klokke.GetUtcNow() - start, [.. _endrede]);

        _logger.LogInformation(
            "Taksonomien er speilet: {Ranger} ranger, {Grupper} grupper, {Taksoner} taksoner, "
            + "{Navn} navn, {Populaernavn} populærnavn, {Egenskaper} egenskaper på {Sekunder} s",
            resultat.Ranks, resultat.Groups, resultat.Taxa, resultat.Names,
            resultat.PopularNames, resultat.Properties,
            Math.Round(resultat.Elapsed.TotalSeconds, 1));

        _logger.LogInformation(
            "{Antall} taksoner ble lagt til eller endret.", resultat.ChangedTaxonIds.Count);

        return resultat;
    }

    /// <summary>
    /// Rangene fra enumen. <c>NotSet</c> tas med, slik Artskart 2 gjør — den har en
    /// egen rad der også.
    /// </summary>
    private async Task<int> OppdaterRanger(CancellationToken cancellationToken)
    {
        var eksisterende = await _db.TaxonRanks.ToDictionaryAsync(x => x.Id, cancellationToken);
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var antall = 0;

        foreach (var rang in Enum.GetValues<TaxonomicCategory>())
        {
            var navn = rang.ToString().ToLowerInvariant();

            if (eksisterende.TryGetValue((int)rang, out var rad))
            {
                if (rad.Name == navn) continue;

                rad.Name = navn;
                rad.UpdatedAt = nå;
            }
            else
            {
                _db.TaxonRanks.Add(new TaxonRank { Id = (int)rang, Name = navn, CreatedAt = nå, UpdatedAt = nå });
            }

            antall++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        return antall;
    }

    private async Task<int> OppdaterGrupper(CancellationToken cancellationToken)
    {
        var fraKilden = await _kilde.ReadSpeciesGroupsAsync(cancellationToken);
        var eksisterende = await _db.TaxonGroups.ToDictionaryAsync(x => x.Id, cancellationToken);
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var antall = 0;

        foreach (var gruppe in fraKilden)
        {
            var navn = gruppe.PresentationName ?? string.Empty;

            if (eksisterende.TryGetValue(gruppe.Id, out var rad))
            {
                if (rad.Name == navn) continue;

                rad.Name = navn;
                rad.UpdatedAt = nå;
            }
            else
            {
                _db.TaxonGroups.Add(new TaxonGroup { Id = gruppe.Id, Name = navn, CreatedAt = nå, UpdatedAt = nå });
            }

            antall++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        return antall;
    }

    /// <summary>
    /// Taksonene med navn, populærnavn og egenskaper, i bunter.
    ///
    /// TAKSONET MÅ SKRIVES FØR BARNA. <c>TaxonName</c>, <c>TaxonPopularName</c> og
    /// <c>TaxonProperty</c> har alle fremmednøkkel til <c>Taxon</c>, så bunten lagres i
    /// to omganger.
    /// </summary>
    private async Task<(int Taksoner, int Navn, int Populærnavn, int Egenskaper)> OppdaterTaksoner(
        CancellationToken cancellationToken)
    {
        var bunt = new List<TaxonInfoDocument>(_innstillinger.BatchSize);
        int taksoner = 0, navn = 0, populærnavn = 0, egenskaper = 0;

        var slettede = new List<int>();

        await foreach (var dokument in _kilde.ReadTaxaAsync(cancellationToken))
        {
            // SLETTEDE TAKSONER SKAL IKKE INN. Målt mot Artskart 2s fasit: den har 0
            // taksoner med IsDeleted og 0 navn som peker på et slettet takson, mens
            // dokumentlageret har 43 949 slettede av 196 767.
            //
            // Og det er ikke kosmetikk. Et slettet taksons dokument lister også sine
            // navn, og et navn kan stå under både det gamle og det nye taksonet. Tas de
            // slettede med, overskriver de navnet med sitt eget takson, sin egen
            // Accepted og sin egen navnestreng — og da peker oppslaget en observasjon mot
            // et takson som ikke finnes lenger. Første kjøring uten dette filteret ga
            // 16 402 navn mot slettede taksoner, og ALLE 13 170 navnestreng-avvikene,
            // ALLE 4 608 Accepted-avvikene og ALLE 15 486 taksonavvikene mot Artskart 2
            // lå på nettopp dem.
            //
            // Rader som alt står i basen blir stående, men merkes slettet under.
            if (dokument.IsDeleted && _innstillinger.SkipDeletedTaxa)
            {
                slettede.Add(dokument.Id);
                continue;
            }

            bunt.Add(dokument);

            if (bunt.Count < _innstillinger.BatchSize) continue;

            var tall = await SkrivBunt(bunt, cancellationToken);
            taksoner += tall.Taksoner;
            navn += tall.Navn;
            populærnavn += tall.Populærnavn;
            egenskaper += tall.Egenskaper;

            _logger.LogInformation("Speilet {Antall} taksoner", taksoner);

            bunt.Clear();
        }

        if (bunt.Count > 0)
        {
            var tall = await SkrivBunt(bunt, cancellationToken);
            taksoner += tall.Taksoner;
            navn += tall.Navn;
            populærnavn += tall.Populærnavn;
            egenskaper += tall.Egenskaper;
        }

        if (slettede.Count > 0)
        {
            var merket = await MerkSlettede(slettede, cancellationToken);

            _logger.LogInformation(
                "Hoppet over {Antall} slettede taksoner, slik Artskart 2s indeks ikke har dem. "
                + "{Merket} som stod i basen, er merket slettet.",
                slettede.Count, merket);
        }

        return (taksoner, navn, populærnavn, egenskaper);
    }

    /// <summary>
    /// Merker taksoner kilden har slettet. Bare taksonraden: navnene, populærnavnene og
    /// egenskapene til et slettet dokument skrives ikke, se <see cref="OppdaterTaksoner"/>.
    /// </summary>
    private async Task<int> MerkSlettede(List<int> slettede, CancellationToken cancellationToken)
    {
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var merket = 0;

        foreach (var bunt in slettede.Chunk(_innstillinger.BatchSize))
        {
            merket += await _db.Taxons
                .Where(x => bunt.Contains(x.Id) && !x.IsDeleted)
                .ExecuteUpdateAsync(x => x
                    .SetProperty(t => t.IsDeleted, true)
                    .SetProperty(t => t.DeletedAt, nå)
                    .SetProperty(t => t.UpdatedAt, nå), cancellationToken);
        }

        return merket;
    }

    private async Task<(int Taksoner, int Navn, int Populærnavn, int Egenskaper)> SkrivBunt(
        List<TaxonInfoDocument> bunt,
        CancellationToken cancellationToken)
    {
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var ider = bunt.Select(x => x.Id).ToArray();

        var eksisterende = await _db.Taxons
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        foreach (var dokument in bunt)
        {
            if (eksisterende.TryGetValue(dokument.Id, out var rad))
            {
                TaxonomyMapping.Apply(rad, dokument, nå);

                // ENDRINGSSPORINGEN AVGJØR, IKKE EN SAMMENLIGNING VI SKRIVER SELV.
                // `Apply` setter alle feltene uansett; bare EF vet om noen av dem
                // faktisk fikk en ny verdi. Et eget feltoppgjør her ville måttet
                // vedlikeholdes i takt med `Apply` og stille gått ut av synk.
                if (ErEndret(rad)) _endrede.Add(dokument.Id);
            }
            else
            {
                var ny = new Taxon { Id = dokument.Id, CreatedAt = nå };
                TaxonomyMapping.Apply(ny, dokument, nå);
                _db.Taxons.Add(ny);

                // ET NYTT TAKSON TELLER OGSÅ. Artskart 2 begrunner det selv: «try rematch
                // for species and subspecies - where only genus or species has been
                // matched before». En post som bare nådde slekten kan nå nå arten.
                _endrede.Add(dokument.Id);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        var navn = await SkrivNavn(bunt, nå, cancellationToken);
        var populærnavn = await SkrivPopulærnavn(bunt, ider, nå, cancellationToken);
        var egenskaper = await SkrivEgenskaper(bunt, ider, nå, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        _db.ChangeTracker.Clear();

        return (bunt.Count, navn, populærnavn, egenskaper);
    }

    /// <summary>
    /// Navnene upsertes på <c>ScientificNameId</c> — Artsnavnebasens id, som er
    /// <c>TaxonName.Id</c> i indeksen og ikke en autogenerert nøkkel.
    /// </summary>
    private async Task<int> SkrivNavn(
        List<TaxonInfoDocument> bunt, DateTime nå, CancellationToken cancellationToken)
    {
        var fraKilden = bunt
            .SelectMany(t => t.ScientificNames.Select(n => (Takson: t.Id, Navn: n)))
            .GroupBy(x => x.Navn.ScientificNameId)
            .Select(g => g.First())
            .ToList();

        var ider = fraKilden.Select(x => x.Navn.ScientificNameId).ToArray();

        var eksisterende = await _db.TaxonNames
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        foreach (var (takson, navn) in fraKilden)
        {
            if (eksisterende.TryGetValue(navn.ScientificNameId, out var rad))
            {
                // DET GAMLE TAKSONET MÅ MED, IKKE BARE DET NYE. Flytter et navn seg fra
                // ett takson til et annet, er det postene som peker på det GAMLE som nå
                // står med feil `TaxonId` — nettopp Artskart 2s `errorInTaxonid`. Leses
                // verdien etter `Apply`, er den overskrevet.
                var forrigeTakson = rad.TaxonId;

                TaxonomyMapping.Apply(rad, navn, takson, nå);

                if (ErEndret(rad))
                {
                    _endrede.Add(takson);

                    // Et navn uten takson har ingen poster som peker feil.
                    if (forrigeTakson is { } forrige) _endrede.Add(forrige);
                }
            }
            else
            {
                var ny = new TaxonName { Id = navn.ScientificNameId, CreatedAt = nå };
                TaxonomyMapping.Apply(ny, navn, takson, nå);
                _db.TaxonNames.Add(ny);

                _endrede.Add(takson);
            }
        }

        return fraKilden.Count;
    }

    /// <summary>
    /// Populærnavn og egenskaper erstattes i sin helhet for taksonene i bunten.
    ///
    /// DET ER TRYGT HER, i motsetning til for taksoner og navn: ingenting peker på disse
    /// to tabellene. Fremmednøklene går bare ut, til <c>Taxon</c>. Da er sletting og ny
    /// innsetting både enklere og riktigere enn å gjette på en naturlig nøkkel —
    /// <c>TaxonProperty</c> har ingen.
    ///
    /// ARTSKART 2 FILTRERER BORT POPULÆRNAVN UTEN SPRÅK. Bevart.
    /// </summary>
    private async Task<int> SkrivPopulærnavn(
        List<TaxonInfoDocument> bunt, int[] ider, DateTime nå, CancellationToken cancellationToken)
    {
        await _db.TaxonPopularNames
            .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
            .ExecuteDeleteAsync(cancellationToken);

        var nye = bunt
            .SelectMany(t => t.PopularNames
                .Where(p => p.language is not null)
                .Select(p => TaxonomyMapping.ToPopularName(p, t.Id, nå)))
            .ToList();

        _db.TaxonPopularNames.AddRange(nye);

        return nye.Count;
    }

    /// <summary>
    /// Egenskapene erstattes som populærnavnene. Endres prefiks, kontekst eller tagg, kan
    /// kategorien på postene endre seg, så taksonet regnes som endret.
    /// </summary>
    private async Task<int> SkrivEgenskaper(
        List<TaxonInfoDocument> bunt, int[] ider, DateTime nå, CancellationToken cancellationToken)
    {
        var før = (await _db.TaxonProperties
                .AsNoTracking()
                .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
                .Select(x => new { TaxonId = x.TaxonId!.Value, x.Prefix, x.Context, x.Tag })
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.TaxonId, x => Kategorinøkkel(x.Prefix, x.Context, x.Tag));

        foreach (var takson in bunt)
        {
            var etter = takson.TaxonTags.Select(x => Kategorinøkkel(x.Prefix, x.Context, x.Tag));

            if (!før[takson.Id].Order(StringComparer.Ordinal)
                    .SequenceEqual(etter.Order(StringComparer.Ordinal)))
            {
                _endrede.Add(takson.Id);
            }
        }

        await _db.TaxonProperties
            .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
            .ExecuteDeleteAsync(cancellationToken);

        var nye = bunt
            .SelectMany(t => t.TaxonTags.Select(m => TaxonomyMapping.ToProperty(m, t.Id, nå)))
            .ToList();

        _db.TaxonProperties.AddRange(nye);

        return nye.Count;
    }

    /// <summary>
    /// Om raden fikk en ny verdi. <c>Apply</c> setter <c>UpdatedAt</c> hver gang, så er
    /// det den eneste endringen, settes raden tilbake til uendret. Ellers ville hvert takson
    /// regnes som endret på hver kjøring.
    /// </summary>
    private bool ErEndret(object rad)
    {
        var oppføring = _db.Entry(rad);
        if (oppføring.State != EntityState.Modified) return false;

        if (oppføring.Properties.Any(x => x.IsModified && x.Metadata.Name != nameof(Taxon.UpdatedAt))) return true;

        oppføring.State = EntityState.Unchanged;
        return false;
    }

    // Tom og null er det samme, fordi mappingen lagrer null som tom streng.
    private static string Kategorinøkkel(string? prefiks, string? kontekst, string? tagg) =>
        string.Join('\u001f', prefiks ?? string.Empty, kontekst ?? string.Empty, tagg ?? string.Empty);
}

/// <param name="Source">Hvor dataene kom fra, til bokføring.</param>
/// <param name="Ranks">Ranger lagt til eller endret.</param>
/// <param name="Groups">Artsgrupper lagt til eller endret.</param>
/// <param name="Taxa">Taksoner speilet.</param>
/// <param name="Names">Vitenskapelige navn speilet.</param>
/// <param name="PopularNames">Populærnavn skrevet.</param>
/// <param name="Properties">Taksonegenskaper skrevet.</param>
/// <param name="Elapsed">Tiden speilingen tok.</param>
/// <param name="ChangedTaxonIds">
/// Taksonene som ble lagt til eller endret, pluss de som mistet et navn til et annet
/// takson.
///
/// SKILLER SEG FRA <paramref name="Taxa"/>: den teller alt som ble SPEILET, altså hele
/// settet hver gang. Dette er bare det som faktisk fikk en ny verdi — tomt på en kjøring
/// der ingenting er endret i Artskart 2.
/// </param>
public sealed record TaxonomyRefreshResult(
    string Source,
    int Ranks,
    int Groups,
    int Taxa,
    int Names,
    int PopularNames,
    int Properties,
    TimeSpan Elapsed,
    IReadOnlyList<int> ChangedTaxonIds);
