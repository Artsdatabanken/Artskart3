using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Models;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Annotasjonsmatcheren og settertabellen. Fase 10, plan 4.11.
///
/// FELTNAVNLISTEN ER FAST, IKKE LEST FRA FIKSTUREN. Plan 4.11.4 lag 1 ber om en test mot
/// en fast liste, og det er riktig her: fiksturen er 34 MB og hentes lokalt med
/// <c>10-FrysAnnotasjoner.ps1</c>, så den kan ikke ligge i repoet. Listen under er de sju
/// navnene som faktisk forekom i 6 353 unike annotasjoner hentet 4. november 2026. Kommer
/// et nytt navn i produksjon, er testen rød — og det er hele poenget: i Artskart 2 er det
/// en logglinje ingen ser.
/// </summary>
public class AnnotationMatcherTests
{
    /// <summary>
    /// De distinkte <c>Field.Name</c>-verdiene i fiksturen, med antall forekomster.
    /// </summary>
    private static readonly string[] FeltnavnIProduksjon =
    [
        "Latitude",                      // 3 196
        "Longitude",                     // 3 196
        "CoordinateUncertaintyInMeters", // 3 165
        "ScientificName",                // 1 577
        "IdentificationQualifier",       //   295
        "ScientificNameAuthor",          //   292
        "EstablishmentMeans"             //    90
    ];

    [Fact]
    public void Settertabellen_dekker_alle_feltnavn_som_finnes_i_produksjon()
    {
        foreach (var navn in FeltnavnIProduksjon)
        {
            AnnotationFieldSetters.Kjenner(navn).Should().BeTrue(
                "annotasjoner i produksjon bruker feltet {0}, og et ukjent feltnavn "
                + "forkastes stille i Artskart 2", navn);
        }
    }

    /// <summary>
    /// Tabellen skal ikke være større enn den trenger. Et navn som ikke finnes i
    /// produksjon er en antakelse om tjenesten vi ikke har grunnlag for.
    /// </summary>
    [Fact]
    public void Settertabellen_har_ikke_flere_felt_enn_produksjon_bruker()
    {
        AnnotationFieldSetters.KjenteFeltnavn.Should().BeEquivalentTo(FeltnavnIProduksjon);
    }

    [Fact]
    public void Ukjent_feltnavn_gir_UkjentFelt_og_endrer_ingenting()
    {
        var record = new CacheRecord { ScientificName = "Bubo bubo" };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "DetteFinnesIkke", "", "noe", out var forrige, out var utfall);

        anvendt.Should().BeFalse();
        utfall.Should().Be(AnnotationSetResult.UkjentFelt);
        forrige.Should().BeNull();
        record.ScientificName.Should().Be("Bubo bubo");
    }

    /// <summary>
    /// Vakten: er posten endret siden annotasjonen ble laget, skal den ikke overskrives.
    /// </summary>
    [Fact]
    public void Endret_kilde_blokkerer_feltendringen()
    {
        var record = new CacheRecord { ScientificName = "Noe helt annet" };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "ScientificName", "Bubo bubo", "Bubo scandiacus", out _, out var utfall);

        anvendt.Should().BeFalse();
        utfall.Should().Be(AnnotationSetResult.KildenErEndret);
        record.ScientificName.Should().Be("Noe helt annet");
    }

    [Fact]
    public void Uendret_kilde_slipper_feltendringen_gjennom_og_gir_forrige_verdi()
    {
        var record = new CacheRecord { ScientificName = "Bubo bubo" };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "ScientificName", "Bubo bubo", "Bubo scandiacus", out var forrige, out var utfall);

        anvendt.Should().BeTrue();
        utfall.Should().Be(AnnotationSetResult.Anvendt);
        forrige.Should().Be("Bubo bubo", "den hører under _original_ i DynamicProperties");
        record.ScientificName.Should().Be("Bubo scandiacus");
    }

    /// <summary>
    /// Unntaket for lat/lon: står feltet på 0, skrives den nye verdien uansett hva
    /// annotasjonen oppgir som original. Artskart 2s oppførsel.
    /// </summary>
    [Fact]
    public void Koordinat_paa_null_overskrives_uansett_originalverdi()
    {
        var record = new CacheRecord { Latitude = 0 };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "Latitude", "stemmer ikke med noe", "69.4", out _, out var utfall);

        anvendt.Should().BeTrue();
        utfall.Should().Be(AnnotationSetResult.Anvendt);
        record.Latitude.Should().Be(69.4);
    }

    [Fact]
    public void Tom_presisjon_overskrives_uansett_originalverdi()
    {
        var record = new CacheRecord { CoordinateUncertaintyInMeters = null };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "CoordinateUncertaintyInMeters", "noe annet", "25", out _, out var utfall);

        anvendt.Should().BeTrue();
        record.CoordinateUncertaintyInMeters.Should().Be("25");
    }

    /// <summary>
    /// Koordinatene er <c>double</c> og tolkes invariant. Artskart 2 leser dem med
    /// trådkulturen og bytter komma til punktum før sammenligningen; her er det ett steg.
    /// </summary>
    [Fact]
    public void Koordinat_tolkes_invariant_uansett_traadkultur()
    {
        var record = new CacheRecord { Latitude = 69.4 };

        AnnotationFieldSetters.TrySett(
            record, "Latitude", "69.4", "60.25", out var forrige, out _).Should().BeTrue();

        forrige.Should().Be("69.4", "ikke 69,4");
        record.Latitude.Should().Be(60.25);
    }

    [Fact]
    public void Ugyldig_tallverdi_gir_UgyldigVerdi_og_endrer_ingenting()
    {
        var record = new CacheRecord { Latitude = 0 };

        var anvendt = AnnotationFieldSetters.TrySett(
            record, "Latitude", "", "ikke et tall", out _, out var utfall);

        anvendt.Should().BeFalse();
        utfall.Should().Be(AnnotationSetResult.UgyldigVerdi);
        record.Latitude.Should().Be(0);
    }

    // --- Matcheren ------------------------------------------------------------

    private static AnnotationDto Annotasjon(
        int id, string? proxyId = null, string? artsnavn = null, bool slettet = false,
        int opprettetDag = 1) =>
        new()
        {
            Id = id,
            IsDeleted = slettet,
            ScientificName = artsnavn,
            DatetimeCreated = new DateTime(2026, 1, opprettetDag),
            DatetimeChanged = new DateTime(2026, 1, opprettetDag),
            Observations = proxyId is null ? [] : [new AnnotationObservationDto { ObservationProxyId = proxyId }]
        };

    [Fact]
    public void Treffer_paa_proxyid_fra_begge_settene()
    {
        var matcher = new AnnotationMatcher(
            [Annotasjon(1, "post-a")],
            [Annotasjon(2, "post-a"), Annotasjon(3, "post-b")]);

        matcher.Match(new CacheRecord { Id = "post-a" })
            .Select(x => x.Id).Should().BeEquivalentTo([1, 2]);
    }

    /// <summary>
    /// En node med tom <c>GbifDataSetId</c> får HELE det globale settet som
    /// «datasettets annotasjoner» — målt på node 135, der de to svarene er identiske.
    /// Da må duplikatene bort, ellers anvendes hver annotasjon to ganger.
    /// </summary>
    [Fact]
    public void Samme_annotasjon_i_begge_settene_gir_ett_treff()
    {
        var felles = Annotasjon(7, "post-a");

        var matcher = new AnnotationMatcher([felles], [felles]);

        matcher.Match(new CacheRecord { Id = "post-a" })
            .Should().HaveCount(1).And.Subject.First().Id.Should().Be(7);
    }

    [Fact]
    public void Slettede_annotasjoner_er_borte()
    {
        var matcher = new AnnotationMatcher(
            [Annotasjon(1, "post-a", slettet: true)],
            [Annotasjon(2, "post-a", slettet: true)]);

        matcher.Match(new CacheRecord { Id = "post-a" }).Should().BeEmpty(
            "og det er nettopp derfor sletting ikke tilbakestiller noe - hull A6");
    }

    [Fact]
    public void Rekkefolgen_er_stigende_paa_opprettelsestid()
    {
        var matcher = new AnnotationMatcher(
            [Annotasjon(1, "post-a", opprettetDag: 20), Annotasjon(2, "post-a", opprettetDag: 5)],
            []);

        matcher.Match(new CacheRecord { Id = "post-a" })
            .Select(x => x.Id).Should().Equal(2, 1);
    }

    [Fact]
    public void Artsnavnfilteret_treffer_eksakt_navn()
    {
        var matcher = new AnnotationMatcher([], [Annotasjon(1, artsnavn: "Bubo bubo")]);

        matcher.Match(new CacheRecord { Id = "p", ScientificName = "Bubo bubo" })
            .Should().HaveCount(1);

        matcher.Match(new CacheRecord { Id = "p", ScientificName = "Bubo scandiacus" })
            .Should().BeEmpty();
    }

    /// <summary>
    /// Et delvis treff krever at <c>ScientificNameWithAuthorship</c> stemmer helt — ellers
    /// ville «Bubo bubo» truffet «Bubo bubo var. noe».
    /// </summary>
    [Fact]
    public void Delvis_navnetreff_krever_full_forfatterstreng()
    {
        var uten = Annotasjon(1, artsnavn: "Bubo bubo");
        var med = Annotasjon(2, artsnavn: "Bubo bubo");

        med.ScientificNameWithAuthorship = "Bubo bubo (L.)";

        var post = new CacheRecord { Id = "p", ScientificName = "Bubo bubo (L.)" };

        new AnnotationMatcher([], [uten]).Match(post).Should().BeEmpty();
        new AnnotationMatcher([], [med]).Match(post).Should().HaveCount(1);
    }

    [Fact]
    public void Datointervall_slipper_gjennom_en_post_uten_dato()
    {
        var a = Annotasjon(1);

        a.ObservationFromDate = new DateTime(2010, 1, 1);
        a.ObservationToDate = new DateTime(2015, 12, 31);

        new AnnotationMatcher([], [a]).Match(new CacheRecord { Id = "p" })
            .Should().HaveCount(1, "Artskart 2s dateRangeDefaultIfNoRecordDate er true");
    }

    [Fact]
    public void Datointervall_bygger_datoen_av_aar_maaned_dag()
    {
        var a = Annotasjon(1);

        a.ObservationFromDate = new DateTime(2012, 3, 1);

        var forTidlig = new CacheRecord { Id = "p", YearCollected = 2012 };
        var innenfor = new CacheRecord
        {
            Id = "p", YearCollected = 2012, MonthCollected = 6, DayCollected = 15,
        };

        new AnnotationMatcher([], [a]).Match(forTidlig).Should().BeEmpty(
            "bare ar oppgitt blir 1. januar, som er for fra-datoen");
        new AnnotationMatcher([], [a]).Match(innenfor).Should().HaveCount(1);
    }

    /// <summary>
    /// Datofilteret skal lese de tre Collected-feltene, ikke <c>Year</c>/<c>Month</c>/
    /// <c>Day</c>. Cachen fyller bare det forste paret, saa en port som leser det andre
    /// faar alltid null dato og slipper dermed ALT gjennom. Malt som 27 poster paa
    /// gullsett medium: seks navnekorreksjoner traff funn samlet inn etter at
    /// annotasjonen ble laget.
    /// </summary>
    [Fact]
    public void Datointervall_leser_Collected_feltene_og_ikke_Year()
    {
        var a = Annotasjon(1);

        // Formen til annotasjon 3857: «Juncus gerardii» fram til 12. november 2024.
        a.ObservationToDate = new DateTime(2024, 11, 12);

        var samletFor = new CacheRecord
        {
            Id = "biofokus/biofokus/155089", YearCollected = 2010, MonthCollected = 6, DayCollected = 14,
        };
        var samletEtter = new CacheRecord
        {
            Id = "biofokus/biofokus/797305", YearCollected = 2025, MonthCollected = 7, DayCollected = 14,
        };

        new AnnotationMatcher([], [a]).Match(samletFor).Should().HaveCount(1);
        new AnnotationMatcher([], [a]).Match(samletEtter).Should().BeEmpty(
            "funnet er samlet inn etter til-datoen, og Artskart 2 utelukker det");

        // Samme post, men datoen lagt i Year/Month/Day i stedet. Cachen gjor aldri dette;
        // staar den her, er det fordi filteret leser feil felt.
        var feilFelt = new CacheRecord { Id = "p", Year = 2025, Month = 7, Day = 14 };

        new AnnotationMatcher([], [a]).Match(feilFelt).Should().HaveCount(1,
            "uten YearCollected har posten ingen dato, og da er Artskart 2s standard true");
    }

    [Fact]
    public void Ugyldig_dato_i_kilden_slipper_gjennom_i_stedet_for_a_kaste()
    {
        var a = Annotasjon(1);

        a.ObservationFromDate = new DateTime(2012, 3, 1);

        var post = new CacheRecord
        {
            Id = "p", YearCollected = 2012, MonthCollected = 2, DayCollected = 31,
        };

        new AnnotationMatcher([], [a]).Match(post).Should().HaveCount(1);
    }

    [Fact]
    public void Fylkesfilteret_kan_inverteres()
    {
        var inni = Annotasjon(1);
        var utenfor = Annotasjon(2);

        inni.StateProvinces = ["Hedmark"];
        utenfor.StateProvinces = ["Hedmark"];
        utenfor.OutsideSelectedArea = true;

        var post = new CacheRecord { Id = "p", StateProvince = "Hedmark" };

        new AnnotationMatcher([], [inni]).Match(post).Should().HaveCount(1);
        new AnnotationMatcher([], [utenfor]).Match(post).Should().BeEmpty();
    }

    [Fact]
    public void PreservedSpecimen_kan_utelukkes()
    {
        var a = Annotasjon(1);

        a.ExcludePreservedSpecimen = true;

        new AnnotationMatcher([], [a])
            .Match(new CacheRecord { Id = "p", BasisOfRecord = "PreservedSpecimen" })
            .Should().BeEmpty();

        new AnnotationMatcher([], [a])
            .Match(new CacheRecord { Id = "p", BasisOfRecord = "HumanObservation" })
            .Should().HaveCount(1);
    }

    /// <summary>
    /// En datasettannotasjon uten observasjonsliste og uten filtre gjelder hele
    /// datasettet — den treffer altså hver post, uten at noe filter spørres.
    /// </summary>
    [Fact]
    public void Datasettannotasjon_uten_filtre_treffer_alt()
    {
        var matcher = new AnnotationMatcher([Annotasjon(1)], []);

        matcher.Match(new CacheRecord { Id = "hva-som-helst" }).Should().HaveCount(1);
    }

    /// <summary>
    /// Polygon, marine og terrestrial er ikke portert, og kjøringen må kunne si fra i
    /// stedet for å svare feil. Ingen annotasjon i fiksturen bruker dem.
    /// </summary>
    [Fact]
    public void Uporterte_filtre_lar_seg_oppdage()
    {
        var polygon = Annotasjon(1);
        var marin = Annotasjon(2);
        var vanlig = Annotasjon(3, "post-a");

        polygon.PolygonWkt = "POLYGON ((0 0, 1 0, 1 1, 0 0))";
        marin.Marine = true;   // null betyr «ikke oppgitt» i fiksturen; true er et reelt filter

        AnnotationMatcher.HarUportertFilter(polygon).Should().BeTrue();
        AnnotationMatcher.HarUportertFilter(marin).Should().BeTrue();
        AnnotationMatcher.HarUportertFilter(vanlig).Should().BeFalse();
    }
}
