using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Entities;
using Entities = Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Artskart3.Infrastructure.Persistence.Repositories;
using Artskart3.Infrastructure.Persistence.Services;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Kjører de EKTE byggeskriptene — Scripts/BuildAreaCountCache.sql og
/// Scripts/BuildLocationCountCache.sql — mot databasen, og leser resultatet med
/// de ekte tjenestene.
///
/// HVORFOR DENNE FINNES
/// De andre buffertestene bygger bufferen med C#-kode som speiler skriptene
/// (se BuildAsync i LocationCountCacheIntegrationTests). De beviser derfor at
/// LESEREN er enig med en C#-reimplementasjon — aldri at SKRIPTET er enig med
/// leseren. Det er to ulike påstander, og det er den siste som gjelder i
/// produksjon: der er det skriptene som bygger bufferen, kjørt av migrasjonen
/// BuildCountCaches.
///
/// Fikstur-oppsettet kjører EnsureCreatedAsync, ikke MigrateAsync, så
/// migrasjonene — BuildCountCaches inkludert — kjører ikke i testene. Uten denne
/// filen utføres skriptene aldri av noe som helst før en deploy.
///
/// Tre av kontrollene under er vakter skriptene nettopp har fått, og de er her
/// for å ikke bli borte igjen: at lokasjonsskriptet nekter å bygge på foreldede
/// bøtter, og at månedsinvarianten stopper bygget. Begge feilet tidligere stille,
/// med for korte lokasjonslister stemplet «Ready».
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class CountCacheScriptIntegrationTests : IAsyncLifetime
{
    private const string AreaScript = "Artskart3.Infrastructure.Scripts.BuildAreaCountCache.sql";
    private const string LocationScript = "Artskart3.Infrastructure.Scripts.BuildLocationCountCache.sql";
    private const string FacetScript = "Artskart3.Infrastructure.Scripts.BuildFacetCountCache.sql";

    private const int Kommune = (int)ObservationIndexEntityType.Municipality;
    private const int Fylke = (int)ObservationIndexEntityType.County;

    // Egen id-rekkevidde, klar av 97xxxx og 985xxx som de andre buffertestene bruker.
    private const int KommuneA = 986010;
    private const int KommuneB = 986011;
    private const int FylkeA = 986020;
    private const int TaksongruppeA = 986200;
    private const int TaksongruppeB = 986201;
    private const int ArtA = 986700;
    private const int ArtB = 986701;
    private const int LeverandoerA = 986600;
    private const int LeverandoerB = 986601;

    private const int Ost = 310_000;
    private const int Nord = 6_610_000;

    private readonly DatabaseFixture _db;
    private ArtskartDbContext _context = null!;
    private Location _l1 = null!;
    private Location _l2 = null!;

    public CountCacheScriptIntegrationTests(DatabaseFixture db) => _db = db;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(_db.ConnectionString, x =>
            {
                x.UseNetTopologySuite();

                // Skriptene bygger 13 ett-filter-dimensjoner og 78 par med markør,
                // og de oppdaterer statistikk til slutt. Lite datasett, men mange
                // setninger — standardtimeouten på 30 s er i knappeste laget.
                x.CommandTimeout(600);
            })
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        _context = new ArtskartDbContext(options);
        await SeedAsync();
        await SetMaskFlagsAsync(true);
        await ClearCacheAsync();
    }

    public async Task DisposeAsync()
    {
        await SetMaskFlagsAsync(false);
        await ClearCacheAsync();
        await _context.DisposeAsync();
    }

    /// <summary>
    /// Gir ett synlig funn et bilde, og annoterer det og det skjulte funnet, så
    /// maskefasettene har noe å telle. Fjernes etterpå, siden databasen deles med de andre
    /// testklassene.
    /// </summary>
    private async Task SetMaskFlagsAsync(bool on)
    {
        var rows = _context.Set<ObservationEntityIndex>().Where(i => i.EntityTypeId == Kommune);
        var visible = rows.Where(i => i.EntityId == KommuneB && i.TaxonGroupId == TaksongruppeB);
        var hidden = rows.Where(i => i.EntityId == KommuneA && i.HiddenByAnnotation);

        await visible.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.HasMediaFiles, on)
            .SetProperty(i => i.ChangedByAnnotation, on));
        await hidden.ExecuteUpdateAsync(s => s.SetProperty(i => i.ChangedByAnnotation, on));
    }

    // -----------------------------------------------------------------------
    // Skriptene bygger en buffer tjenestene godtar
    // -----------------------------------------------------------------------

    /// <summary>
    /// Skriptene bygger en buffer tjenestene godtar, og den gir NØYAKTIG det
    /// tellingen gir — for hver dimensjonsform bufferen støtter.
    ///
    /// ÉN TEST, OG DET ER MED VILJE. Dette var fire tester, én per tema, og det var
    /// penere å lese. Men hver av dem kjørte begge byggeskriptene, altså åtte
    /// skriptkjøringer med TRUNCATE, massive INSERT-er og UPDATE STATISTICS mot
    /// databasen hele samlingen deler. Det var nok til å velte en annen testklasse:
    /// SearchEndpointTests.GetAreaMarkers_WithZoomLevel2 gikk fra 900 ms til å henge
    /// forbi HttpClient-ens 100-sekundersgrense. Målt: hele samlingen passerte med
    /// fire skriptkjøringer og feilet reproduserbart med tolv.
    ///
    /// Bygget er altså delt framfor gjentatt. Deler man dette i flere [Fact] igjen,
    /// kommer den ustabiliteten tilbake — og den viser seg i en HELT ANNEN fil, som
    /// er den dyreste typen testfeil å finne.
    /// </summary>
    [Fact]
    public async Task Skriptbygget_buffer_godtas_og_stemmer_med_telling()
    {
        // Rekkefølgen er et krav, ikke en preferanse: både lokasjons- og
        // fasett-skriptet låner flerverdi-bøttene fra områdebufferen. Testes slik de
        // kjøres av RebuildCountCachesWithFacets.
        await RunAreaScriptAsync();
        await RunLocationScriptAsync();
        await RunFacetScriptAsync();

        // --- Tilstanden oppslaget krever ---------------------------------------
        var kilderader = await CountCacheSourceRows.ReadAsync(_context, CancellationToken.None);

        var omraade = await _context.Set<AreaCountCacheState>().AsNoTracking()
            .SingleAsync(s => s.Id == 1);

        omraade.Status.Should().Be("Ready");
        omraade.SchemaVersion.Should().Be(AreaCountCacheDimensions.SchemaVersion,
            "skriptets @SchemaVersion-literal må følge dimensjonsregisteret");
        omraade.SourceRows.Should().Be(kilderader);

        var lokasjon = await _context.Set<LocationCountCacheState>().AsNoTracking()
            .SingleAsync(s => s.Id == LocationCountCacheState.PointCacheId);

        lokasjon.Status.Should().Be("Ready");
        lokasjon.SchemaVersion.Should().Be(AreaCountCacheDimensions.SchemaVersion);
        lokasjon.SourceRows.Should().Be(kilderader);

        var fasett = await _context.Set<FacetCountCacheState>().AsNoTracking()
            .SingleAsync(s => s.Id == 1);

        fasett.Status.Should().Be("Ready");
        fasett.SchemaVersion.Should().Be(FacetCountCacheDimensions.SchemaVersion,
            "fasett-bufferen har sin EGEN versjon — fasettsettet kan endres uten at " +
            "områderegisteret gjør det");
        fasett.SourceRows.Should().Be(kilderader);

        // Tomme tabeller ville bestått alt over. Bufferen skal inneholde noe.
        (await _context.Set<AreaCountCacheLevel1>().CountAsync()).Should().BePositive();
        (await _context.Set<AreaCountCacheLevel2>().CountAsync()).Should().BePositive();
        (await _context.Set<LocationCountCacheLevel1>().CountAsync()).Should().BePositive();
        (await _context.Set<FacetCountCacheLevel0>().CountAsync()).Should().BePositive();
        (await _context.Set<FacetCountCacheLevel1>().CountAsync()).Should().BePositive();
        (await _context.Set<FacetCountCacheLevel2>().CountAsync()).Should().BePositive();

        // Dimensjon 12 og 13 er flerverdi, og lokasjonsskriptet slår bøttene opp i
        // denne tabellen. Mangler de, stopper det — men da ville vi feilet over.
        var dimensjoner = await _context.Set<AreaCountCacheBucketMember>().AsNoTracking()
            .Select(m => m.DimensionId).Distinct().ToListAsync();
        dimensjoner.Should().Contain([12, 13]);

        // --- Ufiltrert og enkeltverdi ------------------------------------------
        await AssertSameAsCountingAsync(new LocationSearchFilterDto());
        await AssertSameAsCountingAsync(new LocationSearchFilterDto { TaxonGroupIds = [TaksongruppeA] });
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            TaxonGroupIds = [TaksongruppeA, TaksongruppeB],
        });

        // --- Skjulte funn: maskebiten skriptene regner ut selv -------------------
        (await _context.Set<AreaCountCacheLevel1>().AnyAsync(r => r.Mask >= FilterMask.HiddenByAnnotation))
            .Should().BeTrue("uten biten i dataene ville disse sammenligningene ikke bevist noe");

        await AssertSameAsCountingAsync(new LocationSearchFilterDto { HiddenObservations = HiddenObservationFilter.Only });
        await AssertSameAsCountingAsync(new LocationSearchFilterDto { HiddenObservations = HiddenObservationFilter.Include });

        // --- Periode: den ene Range-dimensjonen --------------------------------
        //
        // Den er den eneste som bøttes på et UTREGNET uttrykk (år * 100 + måned) i
        // stedet for en kolonne slik den er, og dermed den eneste der skriptet og
        // filterstien kan lese to forskjellige ting. Det er nettopp det
        // månedsinvarianten under vokter.
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            Period = new PeriodDto { Months = [6] },
        });

        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            Period = new PeriodDto { From = 2024, To = 2024 },
        });

        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            Period = new PeriodDto { From = 2024, To = 2025, Months = [6, 9] },
        });

        // --- Koordinatpresisjon: den andre Range-dimensjonen -------------------
        //
        // Her ER bøtta kolonneverdien, så et intervall må treffe nøyaktig bøttene i
        // intervallet — og NULL-bøtta må holdes utenfor i BEGGE stiene. Oppslaget
        // utelukker NullBucket eksplisitt; tellingen utelukker NULL implisitt, fordi
        // NULL >= 50 er ukjent og ikke sant. To ulike grunner til samme utfall, og
        // det er den slags som går fra hverandre.

        // Lukket intervall: treffer 100-radene, ikke 25 og ikke 1000.
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { From = 50, To = 500 },
        });

        // Bare nedre grense: 100 og 1000, men ikke raden uten presisjon.
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { From = 50 },
        });

        // Bare øvre grense.
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { To = 100 },
        });

        // Et intervall ingen rad ligger i. Skal gi tomt, aldri ufiltrert.
        await AssertSameAsCountingAsync(new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { From = 5000, To = 9000 },
        });

        // --- Fasett-bufferen ---------------------------------------------------
        //
        // Samme påstand som over, men for fasett-tallene: bufferen skal gi NØYAKTIG
        // det en aggregering gir, bøtte for bøtte.
        //
        // Observasjon 0 har TO områderader (kommune og fylke), så en buffer som
        // teller indeksrader i stedet for observasjoner svarer 4 der den skal svare
        // 3 for taksongruppe A. Det er den feilen #obs-dedupliseringen finnes for.
        // Observasjon 1 er skjult og telles ikke i standardfilteret.

        // Tomt filter: nivå 1.
        await AssertFacetSameAsAggregationAsync("taxonGroup", new LocationSearchFilterDto());
        await AssertFacetSameAsAggregationAsync("category", new LocationSearchFilterDto());

        // Ett annet aktivt filter: nivå 2, paret (taksongruppe, periode).
        await AssertFacetSameAsAggregationAsync("taxonGroup", new LocationSearchFilterDto
        {
            Period = new PeriodDto { Months = [6] },
        });

        await AssertFacetSameAsAggregationAsync("taxonGroup", new LocationSearchFilterDto
        {
            HiddenObservations = HiddenObservationFilter.Only,
        });
        await AssertFacetSameAsAggregationAsync("taxonGroup", new LocationSearchFilterDto
        {
            HiddenObservations = HiddenObservationFilter.Include,
        });

        // Alle seks dimensjonene mot den ekte tellestien. Kommunefilteret holder radene fra
        // andre testklasser utenfor, og dekker i tillegg geografiparene i nivå 2.
        //
        // Hvert funn har én verdi i hver dimensjon, så summen skal være antallet funn. Uten
        // den kontrollen ville to tomme svar regnes som enige.
        foreach (var (hidden, observations) in new[]
                 {
                     (HiddenObservationFilter.Exclude, 5),
                     (HiddenObservationFilter.Only, 1),
                     (HiddenObservationFilter.Include, 6),
                 })
        {
            foreach (var facet in FacetCountCacheDimensions.All)
            {
                var filter = OwnMunicipalities(hidden);
                var fraBuffer = await FacetService().TryGetDimensionCountsAsync(facet, filter);
                var live = await WithoutCache().AggregateFacetCountsAsync(
                    new ResolvedFacetFilter(filter), facet, FilterMask.Select(filter));

                fraBuffer.Should().NotBeNull();
                fraBuffer!.Should().Equal(live, $"fasetten «{facet.Key}» med {hidden} må gi samme tall fra begge kildene");
                live.Values.Sum().Should().Be(observations, $"fasetten «{facet.Key}» med {hidden} skal telle alle funnene");
            }
        }

        // Statistikkens år leses fra periodebøttene, år * 100 + måned.
        foreach (var hidden in new[] { HiddenObservationFilter.Exclude, HiddenObservationFilter.Include })
        {
            var filter = OwnMunicipalities(hidden);
            var perioder = await FacetService().TryGetDimensionCountsAsync(FacetCountCacheDimensions.Period, filter);
            var live = await WithoutCache().AggregateYearCountsAsync(new ResolvedFacetFilter(filter));

            perioder.Should().NotBeNull();
            live.Should().NotBeEmpty();
            perioder!.GroupBy(p => p.Key / 100).ToDictionary(g => g.Key, g => g.Sum(p => p.Value))
                .Should().Equal(live, $"årene med {hidden} må gi samme tall fra begge kildene");
        }

        // Statistikkens arter og antall arter per dataleverandør, mot tellingene statistikken
        // gjør uten buffer. Filtrene treffer bare denne klassens rader: kommunene leses fra
        // geografiradene, dataleverandørene fra sine egne.
        foreach (var hidden in new[] { HiddenObservationFilter.Exclude, HiddenObservationFilter.Include })
        {
            foreach (var filter in new[]
                     {
                         OwnMunicipalities(hidden),
                         new LocationSearchFilterDto { OrganizationIds = [LeverandoerA, LeverandoerB], HiddenObservations = hidden },
                     })
            {
                var arter = await FacetService().TryGetSpeciesCountsAsync(filter);
                var live = await WithoutCache().AggregateSpeciesCountsAsync(new ResolvedFacetFilter(filter));

                arter.Should().NotBeNull();
                live.Should().NotBeEmpty();
                arter.Should().BeEquivalentTo(live, $"artene med {hidden} må gi samme tall fra begge kildene");
            }

            var leverandoerer = new LocationSearchFilterDto
            {
                OrganizationIds = [LeverandoerA, LeverandoerB],
                HiddenObservations = hidden,
            };
            var perLeverandoer = await FacetService().TryGetSpeciesPerInstitutionAsync(leverandoerer);
            var livePerLeverandoer = await WithoutCache().AggregateSpeciesPerInstitutionAsync(
                new ResolvedFacetFilter(leverandoerer));

            perLeverandoer.Should().NotBeNull();
            livePerLeverandoer.Should().NotBeEmpty();
            perLeverandoer.Should().Equal(livePerLeverandoer,
                $"antall arter per dataleverandør med {hidden} må gi samme tall fra begge kildene");
        }

        // Med en annen aktiv dimensjon enn dataleverandør kan bufferen ikke telle ulike arter
        // per dataleverandør.
        (await FacetService().TryGetSpeciesPerInstitutionAsync(OwnMunicipalities())).Should().BeNull();

        // Bufferen kan ikke svare på filtre som blir til lokasjoner, selv om den er klar.
        foreach (var filter in new[]
                 {
                     new LocationSearchFilterDto { CustomAreaWkt = "POLYGON ((0 0, 10 0, 10 10, 0 0))" },
                     new LocationSearchFilterDto { HistoricalAreaIds = [669] },
                 })
        {
            (await FacetService().TryGetDimensionCountsAsync(
                FacetCountCacheDimensions.FindDimension("taxonGroup")!, filter)).Should().BeNull();
            (await FacetService().TryGetMaskCountAsync(
                FacetCountCacheDimensions.FindMaskFacet("withImages")!, true, filter)).Should().BeNull();
        }

        // Egen dimensjon skal IKKE begrense: taksongruppefasetten med taksongruppe
        // valgt er fortsatt nivå 1, og tallene er de samme som for tomt filter.
        var medEgetValg = await FacetService().TryGetDimensionCountsAsync(
            FacetCountCacheDimensions.FindDimension("taxonGroup")!,
            new LocationSearchFilterDto { TaxonGroupIds = [TaksongruppeA] });

        var utenValg = await FacetService().TryGetDimensionCountsAsync(
            FacetCountCacheDimensions.FindDimension("taxonGroup")!,
            new LocationSearchFilterDto());

        // Begge må svare FØR de sammenlignes: to null-svar ville bestått en
        // sammenligning uten å ha rørt en bufferrad.
        medEgetValg.Should().NotBeNull();
        utenValg.Should().NotBeNull();

        medEgetValg.Should().Equal(utenValg,
            "tallet svarer på «hva får du hvis du velger denne», så brukerens eget " +
            "valg i samme gruppe skal ikke begrense");

        // Maskefasett: fem av de seks observasjonene er synlige, og én av dem har bilde.
        // Negasjonen er den som lett blir feil.
        (await MaskCountAsync("withImages", true)).Should().Be(1);
        (await MaskCountAsync("withImages", false)).Should().Be(4);

        // Ett synlig og ett skjult funn er annotert. Bare det synlige skal telles, uansett
        // hva som er valgt for skjulte funn.
        foreach (var hidden in Enum.GetValues<HiddenObservationFilter>())
        {
            (await MaskCountAsync("changedByAnnotation", true, hidden)).Should().Be(1, $"med {hidden}");
        }

        (await TotalAsync(OwnMunicipalities())).Should().Be(5);
        (await TotalAsync(OwnMunicipalities(HiddenObservationFilter.Include))).Should().Be(6);

        var medBilde = OwnMunicipalities();
        medBilde.WithImages = true;
        (await TotalAsync(medBilde)).Should().Be(1);

        var toFiltre = OwnMunicipalities();
        toFiltre.TaxonGroupIds = [TaksongruppeA];
        (await TotalAsync(toFiltre)).Should().BePositive();

        await AssertFacetCacheFollowsAreaCacheAsync(fasett.BuiltAt!.Value);
    }

    /// <summary>
    /// Bygges områdebufferen på nytt, er bøttene nummerert på nytt. Fasett-bufferen skal da
    /// ikke svare på områdefiltre, men fortsatt på filtre som ikke bruker bøttene.
    /// </summary>
    private async Task AssertFacetCacheFollowsAreaCacheAsync(DateTime facetBuiltAt)
    {
        var areaState = _context.Set<AreaCountCacheState>().Where(s => s.Id == 1);
        var areaBuiltAt = await areaState.Select(s => s.BuiltAt).SingleAsync();

        async Task AssertAnswersAreaFilterAsync(bool expected, string because)
        {
            var dimension = FacetCountCacheDimensions.FindDimension("taxonGroup")!;
            var mask = FacetCountCacheDimensions.FindMaskFacet("withImages")!;

            ((await FacetService().TryGetDimensionCountsAsync(dimension, OwnMunicipalities())) is not null)
                .Should().Be(expected, because);
            ((await FacetService().TryGetMaskCountAsync(mask, true, OwnMunicipalities())) is not null)
                .Should().Be(expected, because);
            (await FacetService().TryGetDimensionCountsAsync(dimension, new LocationSearchFilterDto()))
                .Should().NotBeNull("filteret bruker ikke bøttene");
        }

        await AssertAnswersAreaFilterAsync(true, "områdebufferen er klar og eldst");

        await areaState.ExecuteUpdateAsync(s => s.SetProperty(a => a.BuiltAt, facetBuiltAt.AddSeconds(1)));
        await AssertAnswersAreaFilterAsync(false, "områdebufferen er bygget etter fasett-bufferen");

        await areaState.ExecuteUpdateAsync(s => s
            .SetProperty(a => a.BuiltAt, areaBuiltAt)
            .SetProperty(a => a.Status, "Building"));
        await AssertAnswersAreaFilterAsync(false, "områdebufferen bygges");

        await areaState.ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Status, "Ready")
            .SetProperty(a => a.BuiltAt, (DateTime?)null));
        await AssertAnswersAreaFilterAsync(false, "tidspunktet mangler");

        await areaState.ExecuteUpdateAsync(s => s.SetProperty(a => a.BuiltAt, areaBuiltAt));
        await AssertAnswersAreaFilterAsync(true, "tilstanden er gjenopprettet");

        // Områdebufferen blir ferdig bygget mens fasett-skriptet kjører. Fasett-skriptet er
        // ferdig sist, så tidspunktene alene ville ikke avslørt det.
        const string marker = "RAISERROR('Toemmer fasett-bufferen...'";
        var building = () => RunScriptAsync(FacetScript, sql =>
        {
            sql.Should().Contain(marker);
            return sql.Replace(
                marker, "UPDATE dbo.AreaCountCacheState SET BuiltAt = SYSUTCDATETIME() WHERE Id = 1;\n" + marker);
        });

        // Skriptet kjøres av en migrasjon, så det avbryter med en melding, ikke en feil.
        await building.Should().NotThrowAsync();
        (await _context.Set<FacetCountCacheState>().AsNoTracking().Select(s => s.Status).SingleAsync())
            .Should().Be("Building");
    }

    private static LocationSearchFilterDto OwnMunicipalities(
        HiddenObservationFilter hidden = HiddenObservationFilter.Exclude) => new()
        {
            MunicipalityIds = [KommuneA.ToString(), KommuneB.ToString()],
            HiddenObservations = hidden,
        };

    /// <summary>Antallet fra bufferen, etter en kontroll av at den ekte tellestien er enig.</summary>
    private async Task<int?> MaskCountAsync(
        string facetKey, bool value, HiddenObservationFilter hidden = HiddenObservationFilter.Exclude)
    {
        var filter = OwnMunicipalities(hidden);
        var facet = FacetCountCacheDimensions.FindMaskFacet(facetKey)!;

        var fraBuffer = await FacetService().TryGetMaskCountAsync(facet, value, filter);
        var live = await WithoutCache().AggregateFacetTotalAsync(
            new ResolvedFacetFilter(filter),
            FacetCountCacheDimensions.SelectMask(facet, value, filter));

        fraBuffer.Should().Be(live);
        return fraBuffer;
    }

    /// <summary>Totalen fra bufferen, etter en kontroll av at den ekte tellestien er enig.</summary>
    private async Task<int?> TotalAsync(LocationSearchFilterDto filter)
    {
        var fraBuffer = await FacetService().TryGetTotalAsync(filter);
        var live = await WithoutCache().AggregateFacetTotalAsync(
            new ResolvedFacetFilter(filter), FilterMask.Select(filter));

        fraBuffer.Should().Be(live);
        return fraBuffer;
    }

    // -----------------------------------------------------------------------
    // Vaktene
    // -----------------------------------------------------------------------

    /// <summary>
    /// Lokasjonsskriptet kan kjøres alene — Scripts/README.md sier det — og
    /// bøttene det låner er områdebufferens. Er de bygget fra et eldre datasett,
    /// finner ikke en observasjon med nytt områdemedlemskap sin egen signatur
    /// igjen, den indre joinen slipper den, og lokasjonslisten blir for kort.
    /// Stemplet «Ready» med dagens radantall gikk ferskhetsvakten god for det.
    ///
    /// Her simuleres en import mellom de to skriptene: én ny indeksrad er nok til
    /// at radantallet ikke stemmer lenger.
    /// </summary>
    [Fact]
    public async Task Lokasjonsskriptet_nekter_aa_bygge_paa_foreldede_boetter()
    {
        await RunAreaScriptAsync();

        var ny = await NyIndeksradAsync();

        try
        {
            var feil = await Assert.ThrowsAsync<SqlException>(RunLocationScriptAsync);
            feil.Message.Should().Contain("foreldet");

            // Og den skal ikke ha stemplet noe som helst klart underveis.
            var tilstand = await _context.Set<LocationCountCacheState>().AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == LocationCountCacheState.PointCacheId);
            tilstand?.Status.Should().NotBe("Ready");
        }
        finally
        {
            _context.Set<ObservationEntityIndex>().Remove(ny);
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Månedsinvarianten: MonthCollected på indekstabellen er en vanlig kolonne
    /// fylt av en backfill, ikke en beregnet kolonne, og periodebøttene regnes av
    /// MONTH(DateTimeCollected) mens filterstien leser MonthCollected. Spriker de,
    /// svarer buffer og telling ulikt for samme filter.
    /// </summary>
    [Fact]
    public async Task Maanedsinvarianten_stopper_bygget()
    {
        var rad = await _context.Set<ObservationEntityIndex>()
            .FirstAsync(i => i.EntityId == KommuneA && i.MonthCollected != null);

        var riktig = rad.MonthCollected;
        rad.MonthCollected = (byte)(riktig == 1 ? 2 : 1);
        await _context.SaveChangesAsync();

        try
        {
            var feil = await Assert.ThrowsAsync<SqlException>(RunAreaScriptAsync);
            feil.Message.Should().Contain("MonthCollected");

            // Vakten står FØR Status settes til Building, så en buffer som
            // allerede var i orden skal ikke ha blitt slått av.
            var tilstand = await _context.Set<AreaCountCacheState>().AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == 1);
            tilstand?.Status.Should().NotBe("Building");
        }
        finally
        {
            rad.MonthCollected = riktig;
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// En måned uten dato er også et avvik, og det slår ut andre vei: bufferen
    /// legger raden i NULL-bøtta, som utelukkes, mens et månedsfilter teller den
    /// med. Dette er tilfellet forslaget om å bøtte på i.MonthCollected ville
    /// innført, og det er derfor invarianten voktes i stedet.
    /// </summary>
    [Fact]
    public async Task Maaned_uten_dato_stopper_ogsaa_bygget()
    {
        var rad = await _context.Set<ObservationEntityIndex>()
            .FirstAsync(i => i.EntityId == KommuneA && i.DateTimeCollected != null);

        var dato = rad.DateTimeCollected;
        rad.DateTimeCollected = null;
        await _context.SaveChangesAsync();

        try
        {
            var feil = await Assert.ThrowsAsync<SqlException>(RunAreaScriptAsync);
            feil.Message.Should().Contain("maaned uten dato");
        }
        finally
        {
            rad.DateTimeCollected = dato;
            await _context.SaveChangesAsync();
        }
    }

    // -----------------------------------------------------------------------
    // Oppsett
    // -----------------------------------------------------------------------

    private Task RunAreaScriptAsync() => RunScriptAsync(AreaScript);

    private Task RunLocationScriptAsync() => RunScriptAsync(LocationScript);

    private Task RunFacetScriptAsync() => RunScriptAsync(FacetScript);

    /// <summary>
    /// Leser skriptet fra samme innebygde ressurs som migrasjonen BuildCountCaches
    /// kjører, så testen kan ikke komme i utakt med det som faktisk deployes.
    /// </summary>
    private async Task RunScriptAsync(string ressurs, Func<string, string>? endre = null)
    {
        var assembly = typeof(CountCacheSourceRows).Assembly;

        await using var stream = assembly.GetManifestResourceStream(ressurs)
            ?? throw new InvalidOperationException(
                $"Fant ikke den innebygde ressursen '{ressurs}'.");

        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync();

        await _context.Database.ExecuteSqlRawAsync(endre?.Invoke(sql) ?? sql);
    }

    private SearchRepository WithCache() =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService(), null,
            new LocationCountCacheService(_context, new StubTaxonHierarchyService(),
                new StubAreaHierarchyService(), Options.Create(new LocationCountCacheOptions()),
                NullLogger<LocationCountCacheService>.Instance));

    private SearchRepository WithoutCache() =>
        new(_context, NullLogger<SearchRepository>.Instance, Options.Create(new PaginationOptions()),
            new StubAreaHierarchyService(), new StubTaxonHierarchyService(), new StubCadastralUnitService(), new StubCustomAreaService());

    /// <summary>
    /// Samme filter med og uten buffer skal gi identisk resultat, lokasjon for
    /// lokasjon.
    ///
    /// FØRST kontrolleres at bufferen i det hele tatt SVARER. Uten den sjekken er
    /// sammenligningen verdiløs: avviser bufferen filteret, faller BEGGE
    /// repositories tilbake til telling, de to svarene er like fordi de kommer fra
    /// samme kode, og testen er grønn uten å ha rørt en bufferrad. Et tomt svar er
    /// noe annet enn ingen svar — tom liste består, null gjør det ikke.
    /// </summary>
    private async Task AssertSameAsCountingAsync(LocationSearchFilterDto filter)
    {
        var fraBuffer = await CacheService().TryGetTopLocationsAsync(filter, 100_000);

        fraBuffer.Should().NotBeNull(
            "bufferen må svare på dette filteret, ellers sammenligner testen " +
            "tellingen med seg selv");

        var medBuffer = await WithCache().GetLocationsAsync(filter);
        var utenBuffer = await WithoutCache().GetLocationsAsync(filter);

        medBuffer.Select(x => (x.Id, x.ObservationCount)).OrderBy(x => x.Id)
            .Should().Equal(utenBuffer.Select(x => (x.Id, x.ObservationCount)).OrderBy(x => x.Id),
                "bufferen skal gi nøyaktig det tellingen gir, ikke omtrent");
    }

    private LocationCountCacheService CacheService() =>
        new(_context, new StubTaxonHierarchyService(), new StubAreaHierarchyService(),
            Options.Create(new LocationCountCacheOptions()),
            NullLogger<LocationCountCacheService>.Instance);

    private FacetCountCacheService FacetService() =>
        new(_context, new StubTaxonHierarchyService(), new StubAreaHierarchyService(),
            Options.Create(new FacetCountCacheOptions()),
            NullLogger<FacetCountCacheService>.Instance, WithoutCache());

    /// <summary>
    /// Fasett-tallene fra bufferen skal være identiske med en aggregering over
    /// indekstabellen, bøtte for bøtte.
    ///
    /// Aggregeringen teller DISTINKTE observasjoner per bøtte — ikke indeksrader.
    /// Det er hele poenget: observasjon 0 har to områderader, så en buffer som
    /// teller rader svarer én for mye for taksongruppe A.
    ///
    /// FØRST kontrolleres at bufferen i det hele tatt SVARER. Uten den sjekken er
    /// sammenligningen verdiløs — en buffer som avviser filteret gir null, og null
    /// mot en aggregering ville bare vist at testen ikke rørte en bufferrad.
    /// </summary>
    private async Task AssertFacetSameAsAggregationAsync(string facetKey, LocationSearchFilterDto filter)
    {
        var facet = FacetCountCacheDimensions.FindDimension(facetKey)!;

        var fraBuffer = await FacetService().TryGetDimensionCountsAsync(facet, filter);

        fraBuffer.Should().NotBeNull(
            $"bufferen må svare på fasetten «{facetKey}» for dette filteret, ellers " +
            "sammenligner testen ingenting");

        var aggregert = await AggregerAsync(facet.DimensionId, filter);

        fraBuffer!.Should().Equal(aggregert,
            "fasett-bufferen skal gi nøyaktig det aggregeringen gir, ikke omtrent");

        // OG den ekte fall-through-stien, ikke bare testens egen aggregering.
        //
        // Dette er invarianten som holder de to kildene sammen i produksjon: brukeren
        // skal ikke se tallet endre seg fordi filteret falt ut av bufferens dekning.
        // Testens AggregerAsync er et uavhengig grunnlag; denne er koden som faktisk
        // kjører, med egen dimensjon utelatt av ApplyAttributeFiltersToEntityIndex.
        var fraRepository = await WithoutCache().AggregateFacetCountsAsync(
            new ResolvedFacetFilter(filter), facet, FilterMask.Select(filter));

        fraRepository.Where(b => b.Value > 0).Should().Equal(aggregert,
            "aggregeringsstien og bufferen må svare likt, ellers endrer tallet seg når " +
            "filteret faller ut av bufferens dekning");
    }

    /// <summary>
    /// Aggregerer fasett-tallene for én dimensjon direkte fra indekstabellen, med
    /// filteret anvendt MINUS dimensjonen det regnes fasett for.
    ///
    /// Dekker bare de dimensjonene og filtrene testen over bruker. En generell
    /// reimplementasjon av filterstien her ville vært en ny kilde til feil, ikke et
    /// uavhengig sammenligningsgrunnlag.
    /// </summary>
    private async Task<Dictionary<int, int>> AggregerAsync(byte dimensionId, LocationSearchFilterDto filter)
    {
        var query = _context.Set<ObservationEntityIndex>().AsNoTracking();

        // Periodefilteret er det eneste andre filteret testen setter. Egen dimensjon
        // utelates ikke eksplisitt her: ingen av tilfellene setter både fasettens
        // egen dimensjon OG et periodefilter.
        if (filter.Period?.Months is { Length: > 0 } months)
        {
            var monthValues = months.Select(m => (byte)m).ToArray();
            query = query.Where(i => i.MonthCollected != null && monthValues.Contains(i.MonthCollected.Value));
        }

        query = filter.HiddenObservations switch
        {
            HiddenObservationFilter.Exclude => query.Where(i => !i.HiddenByAnnotation),
            HiddenObservationFilter.Only => query.Where(i => i.HiddenByAnnotation),
            _ => query,
        };

        if (dimensionId == FacetDimensionIds.Category)
        {
            var legacyAlienIds = await _context.Categories
                .Where(c => c.CategoryType.Name == "Fremmedart")
                .Select(c => c.Id)
                .ToListAsync();
            var observations = await query
                .Select(i => new { i.ObservationId, i.CategoryId, i.AlienSpeciesCategoryId })
                .ToListAsync();
            return observations
                .SelectMany(i => new[]
                {
                    (i.ObservationId, CategoryId: i.CategoryId is int id && !legacyAlienIds.Contains(id) ? id : (int?)null),
                    (i.ObservationId, CategoryId: i.AlienSpeciesCategoryId > 0 ? i.AlienSpeciesCategoryId : null)
                })
                .Where(i => i.CategoryId.HasValue)
                .Distinct()
                .GroupBy(i => i.CategoryId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        // Bøtta per observasjon. Distinct på paret gir COUNT(DISTINCT ObservationId)
        // per bøtte, siden hver observasjon har én verdi i dimensjonen.
        var par = dimensionId switch
        {
            7 => await query.Select(i => new { i.ObservationId, Bucket = (int?)i.TaxonGroupId })
                            .Distinct().ToListAsync(),
            _ => throw new NotSupportedException($"Aggregering for dimensjon {dimensionId} er ikke skrevet."),
        };

        // NULL-bøtta bygges ikke, så den skal heller ikke sammenlignes.
        return par
            .Where(x => x.Bucket.HasValue)
            .GroupBy(x => x.Bucket!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    private async Task ClearCacheAsync()
    {
        await _context.Set<AreaCountCacheLevel1>().ExecuteDeleteAsync();
        await _context.Set<AreaCountCacheLevel2>().ExecuteDeleteAsync();
        await _context.Set<AreaCountCacheBucketMember>().ExecuteDeleteAsync();
        await _context.Set<AreaCountCacheState>().ExecuteDeleteAsync();
        await _context.Set<LocationCountCacheLevel1>().ExecuteDeleteAsync();
        await _context.Set<LocationCountCacheState>().ExecuteDeleteAsync();
        await _context.Set<FacetCountCacheLevel0>().ExecuteDeleteAsync();
        await _context.Set<FacetCountCacheLevel1>().ExecuteDeleteAsync();
        await _context.Set<FacetCountCacheLevel2>().ExecuteDeleteAsync();
        await _context.Set<FacetCountCacheSpecies>().ExecuteDeleteAsync();
        await _context.Set<FacetCountCacheState>().ExecuteDeleteAsync();
    }

    /// <summary>
    /// En ekstra indeksrad, brukt for å flytte radantallet mellom de to skriptene.
    /// </summary>
    private async Task<ObservationEntityIndex> NyIndeksradAsync()
    {
        var mal = await _context.Set<ObservationEntityIndex>().AsNoTracking()
            .FirstAsync(i => i.EntityId == KommuneA);

        var ny = new ObservationEntityIndex
        {
            ObservationId = mal.ObservationId,
            EntityTypeId = Fylke,
            EntityId = FylkeA + 1,
            LocationId = mal.LocationId,
            TaxonGroupId = mal.TaxonGroupId,
            CategoryId = mal.CategoryId,
            SpeciesTaxonId = mal.SpeciesTaxonId,
            BasisOfRecordId = mal.BasisOfRecordId,
            RegistrationStatusId = mal.RegistrationStatusId,
            DateTimeCollected = mal.DateTimeCollected,
            MonthCollected = mal.MonthCollected,
        };

        _context.Set<ObservationEntityIndex>().Add(ny);
        await _context.SaveChangesAsync();
        return ny;
    }

    private async Task SeedAsync()
    {
        _l1 = await EnsureLocationAsync("script-cache-1", Ost, Nord);
        _l2 = await EnsureLocationAsync("script-cache-2", Ost + 2_000, Nord + 2_000);

        if (await _context.Set<ObservationEntityIndex>()
                .AnyAsync(i => i.EntityTypeId == Kommune && i.EntityId == KommuneA))
        {
            return;
        }

        var taxon = await _context.Set<Taxon>().OrderBy(t => t.Id).FirstAsync();
        var taxonName = await _context.Set<TaxonName>().OrderBy(t => t.Id).FirstAsync();
        var kategori = await _context.Set<Entities.Category>().OrderBy(c => c.Id).FirstAsync();
        var funntype = await _context.Set<Entities.BasisOfRecord>().OrderBy(b => b.Id).FirstAsync();

        // Datoene er valgt for å gi periodedimensjonen noe å skille på: to ulike år
        // og tre ulike måneder, pluss én observasjon uten dato i det hele tatt.
        // Datoene gir periodedimensjonen noe å skille på: to ulike år og tre ulike
        // måneder, pluss én observasjon uten dato. Presisjonen gjør det samme for
        // koordpresisjon — tre ulike verdier og én NULL, så både et lukket intervall,
        // et åpent og NULL-bøtta blir dekket.
        var rader = new (Location Lokasjon, DateTime? Dato, int Taksongruppe, int? Presisjon)[]
        {
            (_l1, new DateTime(2024, 6, 15), TaksongruppeA, 25),
            (_l1, new DateTime(2024, 6, 20), TaksongruppeA, 25),
            (_l1, new DateTime(2024, 9, 1),  TaksongruppeB, 100),
            (_l2, new DateTime(2025, 6, 10), TaksongruppeA, 1000),
            (_l2, new DateTime(2025, 3, 5),  TaksongruppeB, 100),
            (_l2, null,                      TaksongruppeA, null),
        };

        var obs = rader
            .Select(r => NewObservation(r.Lokasjon, r.Dato, taxon, taxonName, kategori, funntype))
            .ToArray();

        _context.Set<Observation>().AddRange(obs);
        await _context.SaveChangesAsync();

        for (var i = 0; i < obs.Length; i++)
        {
            // Første observasjon får to områderader — kommune OG fylke — slik at en
            // buffer som teller rader i stedet for observasjoner ville tatt feil.
            Rad(obs[i], Kommune, i < 3 ? KommuneA : KommuneB, rader[i].Dato, rader[i].Taksongruppe, rader[i].Presisjon, skjult: i == 1);

            if (i == 0)
            {
                Rad(obs[i], Fylke, FylkeA, rader[i].Dato, rader[i].Taksongruppe, rader[i].Presisjon);
            }
        }

        // Dimensjon 13 (prosjekt) er flerverdi, og lokasjonsskriptet stopper hvis
        // AreaCountCacheBucketMember mangler den. Uten minst én prosjektrad ville
        // #projbucket blitt tom, og ingen medlemmer skrevet.
        //
        // ProjectOrgId har fremmednøkkel til Organization, så id-en kan ikke
        // finnes opp — den må være en organisasjon som faktisk ligger der.
        _context.Set<ObservationProject>().Add(new ObservationProject
        {
            ObservationId = obs[0].Id,
            ProjectOrgId = await EnsureProsjektOrgIdAsync(),
        });

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// En organisasjon å henge prosjektraden på. Typen betyr ingenting her —
    /// skriptet bøtter på ProjectOrgId uansett — så en som finnes lånes, slik
    /// BranchedFilterIntegrationTests gjør: OrganizationType har ikke
    /// identity-nøkkel, og en ny rad ville kollidert med en annen testklasse.
    /// </summary>
    private async Task<int> EnsureProsjektOrgIdAsync()
    {
        const string navn = "Skriptbuffer-prosjekt";

        var funnet = await _context.Set<Organization>()
            .Where(o => o.Name == navn)
            .Select(o => o.Id)
            .FirstOrDefaultAsync();

        if (funnet != 0) return funnet;

        // Lån en type som finnes. Kjøres klassen alene, finnes ingen — da opprettes
        // én med EKSPLISITT id: OrganizationType har ikke identity-nøkkel, så en ny
        // rad ville fått id 0 og kollidert med en annen testklasse.
        var typeId = await _context.Set<Entities.OrganizationType>()
            .OrderBy(t => t.Id)
            .Select(t => t.Id)
            .FirstOrDefaultAsync();

        if (typeId == 0)
        {
            var nyType = new Entities.OrganizationType
            {
                Id = 986500,
                Name = "Skriptbuffer-type",
                Description = "Opprettet av CountCacheScriptIntegrationTests",
            };

            _context.Set<Entities.OrganizationType>().Add(nyType);
            await _context.SaveChangesAsync();
            typeId = nyType.Id;
        }

        var ny = new Organization
        {
            Name = navn,
            OrganizationTypeId = typeId,
            DateCreated = DateTime.UtcNow,
            DateModified = DateTime.UtcNow,
        };

        _context.Set<Organization>().Add(ny);
        await _context.SaveChangesAsync();
        return ny.Id;
    }

    private void Rad(
        Observation obs, int entityTypeId, int entityId,
        DateTime? dato, int taksongruppeId, int? presisjon, bool skjult = false) =>
        _context.Set<ObservationEntityIndex>().Add(new ObservationEntityIndex
        {
            ObservationId = obs.Id,
            EntityTypeId = entityTypeId,
            EntityId = entityId,
            LocationId = obs.LocationId,
            TaxonGroupId = taksongruppeId,
            CategoryId = obs.CategoryId,
            BasisOfRecordId = 986400,
            BehaviorId = (byte)(taksongruppeId == TaksongruppeA ? 1 : 2),
            InstitutionOrgId = taksongruppeId == TaksongruppeA ? LeverandoerA : LeverandoerB,

            // Funnet uten dato er ikke bestemt til art, så artsradene har noe å utelate.
            SpeciesTaxonId = dato is null ? null : taksongruppeId == TaksongruppeA ? ArtA : ArtB,
            RegistrationStatusId = 1,
            DateTimeCollected = dato,

            // MÅ følge datoen, se Maanedsinvarianten_stopper_bygget.
            MonthCollected = (byte?)dato?.Month,

            CoordinatePrecisionInMeters = presisjon,
            HiddenByAnnotation = skjult,
        });

    private static Observation NewObservation(
        Location lokasjon, DateTime? dato, Taxon taxon, TaxonName taxonName,
        Entities.Category kategori, Entities.BasisOfRecord funntype) => new()
        {
            DateLastModified = DateTime.UtcNow,
            DateTimeRecordImported = DateTime.UtcNow,
            DateTimeRecordProcessed = DateTime.UtcNow,
            DateTimeCollected = dato,
            NodeId = 1,
            BasisOfRecordId = funntype.Id,
            TaxonId = taxon.Id,
            MatchedScientificNameId = taxonName.Id,
            TaxonGroupId = taxon.TaxonGroupId,
            CategoryId = kategori.Id,
            Latitude = lokasjon.Latitude ?? 0,
            Longitude = lokasjon.Longitude ?? 0,
            CoordinatePrecisionInMeters = 25,
            East = lokasjon.East,
            North = lokasjon.North,
            LocationId = lokasjon.Id,
            HashCode = 0,
            ProcessEngineId = 1,
            HasAnnotations = false,
            HasErrors = false,
        };

    private async Task<Location> EnsureLocationAsync(string lookupId, int east, int north)
    {
        var funnet = await _context.Set<Location>().FirstOrDefaultAsync(l => l.LookupId == lookupId);
        if (funnet != null) return funnet;

        var ny = new Location
        {
            LookupId = lookupId,
            Latitude = 59.5 + east / 1_000_000.0,
            Longitude = 10.5 + north / 10_000_000.0,
            CoordinatePrecision = 25,
            East = east,
            North = north,
            Locality = lookupId,
            TimeStamp = DateTime.UtcNow,
            NodeId = 1,
            Geometry = null,
        };

        _context.Set<Location>().Add(ny);
        await _context.SaveChangesAsync();
        return ny;
    }
}
