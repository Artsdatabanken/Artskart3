using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Anvendelsen av annotasjoner. Fase 10, plan 4.11.
///
/// TESTENE FESTER OGSÅ HULLENE, ikke bare den riktige oppførselen. A1 (`return` i stedet
/// for `continue`) og presedensen på opprettelsestid er gjenskapt med vilje, og da må de
/// være dekket av test — ellers blir de «rettet» ved et uhell neste gang noen rydder.
/// </summary>
public class AnnotationApplierTests
{
    private static AnnotationDto Annotasjon(
        int id, int opprettetDag = 1, bool flagg = false, bool skjul = false,
        bool aksepter = true, params AnnotationFieldDto[] felter) =>
        new()
        {
            Id = id,
            DatetimeCreated = new DateTime(2026, 1, opprettetDag),
            DatetimeChanged = new DateTime(2026, 1, opprettetDag),
            Actions = new AnnotationActionsDto
            {
                FlagObservations = flagg,
                HideObservations = skjul,
                AcceptChanges = aksepter
            },
            Fields = [.. felter]
        };

    private static AnnotationFieldDto Felt(string navn, string? original, string? ny) =>
        new() { Name = navn, OriginalValue = original, NewValue = ny };

    private static (CacheRecord Record, ImportedObservation Funn, ImportContext Kontekst) Oppsett(
        string? artsnavn = "Bubo bubo") =>
        (new CacheRecord { Id = "post-a", ScientificName = artsnavn },
         new ImportedObservation(),
         new ImportContext());

    [Fact]
    public void Flagging_setter_kvalitetstype_tagg_og_annotasjonsid()
    {
        var (record, funn, kontekst) = Oppsett();

        var utfall = AnnotationApplier.Anvend([Annotasjon(42, flagg: true)], record, funn, kontekst);

        funn.ObservationQualityTypeId.Should().Be((int)ObservationQuality.QualityIssue);
        funn.HasTag(Tag.QualityIssue).Should().BeTrue();
        kontekst.DynamicProperties["_annotationIds"].Should().Be("42");

        funn.HasAnnotations.Should().BeFalse("ingen feltendring slo gjennom");
        funn.HasTag(Tag.AnnotatedChanges).Should().BeFalse();
        utfall.Single().Kind.Should().Be(AnnotationOutcomeKind.IngenEndring);
    }

    [Fact]
    public void Skjuling_setter_blokkert_og_skjult_kvalitetstype()
    {
        var (record, funn, kontekst) = Oppsett();

        AnnotationApplier.Anvend([Annotasjon(7, skjul: true)], record, funn, kontekst);

        funn.ObservationQualityTypeId.Should().Be((int)ObservationQuality.QualityIssueHidden);
        funn.HasTag(Tag.Blocked).Should().BeTrue();
        kontekst.DynamicProperties["_annotationIds"].Should().Be("7");
    }

    /// <summary>
    /// Den klassen er halve fiksturen — 1 620 flagg og 1 581 skjul av 6 353 — og den er
    /// grunnen til at `HasAnnotations` underteller som annotasjonsmarkør.
    /// </summary>
    [Fact]
    public void Flagg_og_skjul_setter_ikke_HasAnnotations()
    {
        var (record, funn, kontekst) = Oppsett();

        AnnotationApplier.Anvend(
            [Annotasjon(1, flagg: true, skjul: true)], record, funn, kontekst);

        funn.HasAnnotations.Should().BeFalse();
        kontekst.DynamicProperties["_annotationIds"].Should().Be("1",
            "samme id to ganger skal ikke dubleres");
    }

    [Fact]
    public void Feltendring_som_slaar_gjennom_setter_HasAnnotations_og_tag_9()
    {
        var (record, funn, kontekst) = Oppsett();

        var utfall = AnnotationApplier.Anvend(
            [Annotasjon(5, felter: Felt("ScientificName", "Bubo bubo", "Bubo scandiacus"))],
            record, funn, kontekst);

        record.ScientificName.Should().Be("Bubo scandiacus");
        funn.HasAnnotations.Should().BeTrue();
        funn.HasTag(Tag.AnnotatedChanges).Should().BeTrue();

        kontekst.DynamicProperties["_original_ScientificName"].Should().Be("Bubo bubo");
        kontekst.DynamicProperties["_annotationIds"].Should().Be("5");

        utfall.Single().Kind.Should().Be(AnnotationOutcomeKind.Anvendt);
        utfall.Single().FeltEndret.Should().Be(1);
    }

    [Fact]
    public void Feltendring_som_blokkeres_av_vakten_setter_ingenting()
    {
        var (record, funn, kontekst) = Oppsett(artsnavn: "Noe helt annet");

        var utfall = AnnotationApplier.Anvend(
            [Annotasjon(5, felter: Felt("ScientificName", "Bubo bubo", "Bubo scandiacus"))],
            record, funn, kontekst);

        record.ScientificName.Should().Be("Noe helt annet");
        funn.HasAnnotations.Should().BeFalse();
        kontekst.DynamicProperties.Should().NotContainKey("_annotationIds");
        utfall.Single().Kind.Should().Be(AnnotationOutcomeKind.IngenEndring);
    }

    /// <summary>
    /// Posten bærer navn pluss forfatter der annotasjonen bare oppgir navnet. Artskart 2
    /// prøver da én gang til med <c>ScientificNameWithAuthorship</c> som originalverdi.
    /// </summary>
    [Fact]
    public void Andre_forsok_paa_artsnavn_bruker_forfatterstrengen()
    {
        var (record, funn, kontekst) = Oppsett(artsnavn: "Bubo bubo (L.)");

        var a = Annotasjon(9, felter: Felt("ScientificName", "Bubo bubo", "Bubo scandiacus"));

        a.ScientificNameWithAuthorship = "Bubo bubo (L.)";

        AnnotationApplier.Anvend([a], record, funn, kontekst);

        record.ScientificName.Should().Be("Bubo scandiacus");
        funn.HasAnnotations.Should().BeTrue();
        kontekst.DynamicProperties["_original_ScientificName"].Should().Be("Bubo bubo (L.)");
    }

    /// <summary>
    /// HULL A1, GJENSKAPT MED VILJE. <c>AcceptChanges = false</c> gjør <c>return</c> i
    /// Artskart 2, ikke <c>continue</c> — så annotasjoner med lavere presedens behandles
    /// ikke i det hele tatt. Rettes den, endres resultatet for poster med flere
    /// annotasjoner, og det er et åpent punkt i plan 7.2.
    /// </summary>
    [Fact]
    public void AcceptChanges_usann_avbryter_hele_loekka()
    {
        var (record, funn, kontekst) = Oppsett();

        // Nyeste først: dag 20 behandles før dag 1.
        var utfall = AnnotationApplier.Anvend(
            [
                Annotasjon(1, opprettetDag: 1, flagg: true),
                Annotasjon(2, opprettetDag: 20, aksepter: false)
            ],
            record, funn, kontekst);

        utfall.Should().HaveCount(1, "den andre ble aldri behandlet");
        utfall.Single().AnnotationId.Should().Be(2);
        utfall.Single().Kind.Should().Be(AnnotationOutcomeKind.AvbrotResten);

        funn.HasTag(Tag.QualityIssue).Should().BeFalse(
            "annotasjon 1 flagger, men ble aldri naadd - det er hull A1");
    }

    /// <summary>
    /// Presedensen er NYESTE FØRST på opprettelsestid. Her setter begge samme felt, og
    /// den eldste vinner til slutt fordi den skriver sist — men bare fordi vakten til
    /// den tillater det.
    /// </summary>
    [Fact]
    public void Rekkefolgen_er_nyeste_forst_paa_opprettelsestid()
    {
        var (record, funn, kontekst) = Oppsett();

        var utfall = AnnotationApplier.Anvend(
            [
                Annotasjon(1, opprettetDag: 1, flagg: true),
                Annotasjon(2, opprettetDag: 20, flagg: true)
            ],
            record, funn, kontekst);

        utfall.Select(x => x.AnnotationId).Should().Equal(2, 1);
        kontekst.DynamicProperties["_annotationIds"].Should().Be("2|1",
            "AppendDynamicProperty foyer paa med loddrett strek, i behandlingsrekkefolgen");
    }

    /// <summary>
    /// Presedensen burde bygget på <c>DatetimeChanged</c>, ikke <c>DatetimeCreated</c> —
    /// hull A2. Testen fester dagens oppførsel: en annotasjon som er REDIGERT senere
    /// taper mot en som ble OPPRETTET senere.
    /// </summary>
    [Fact]
    public void Redigert_senere_taper_mot_opprettet_senere()
    {
        var (record, funn, kontekst) = Oppsett();

        var gammelMenRedigert = Annotasjon(1, opprettetDag: 1, flagg: true);

        gammelMenRedigert.DatetimeChanged = new DateTime(2026, 2, 28);

        var utfall = AnnotationApplier.Anvend(
            [gammelMenRedigert, Annotasjon(2, opprettetDag: 20, flagg: true)],
            record, funn, kontekst);

        utfall.Select(x => x.AnnotationId).Should().Equal([2, 1],
            "sorteringen ser ikke DatetimeChanged - det er hull A2");
    }

    /// <summary>
    /// Hashen skal IKKE røres. Artskart 2 regner den om så snart lista ikke er tom; her
    /// bæres kildens verdi videre. Bevisst avvik, se merknaden i AnnotationApplier.
    /// </summary>
    [Fact]
    public void Hashen_regnes_ikke_om()
    {
        var (record, funn, kontekst) = Oppsett();

        record.HashCode = 525299400;

        AnnotationApplier.Anvend(
            [Annotasjon(1, felter: Felt("ScientificName", "Bubo bubo", "Bubo scandiacus"))],
            record, funn, kontekst);

        record.HashCode.Should().Be(525299400,
            "Artskart 3 baerer kildens hash; Artskart 2 rekalkulerer. ForskjellerAK2OgAK3.md kap. 1e");
    }

    [Fact]
    public void Tom_liste_gjor_ingenting()
    {
        var (record, funn, kontekst) = Oppsett();

        AnnotationApplier.Anvend([], record, funn, kontekst).Should().BeEmpty();

        funn.HasAnnotations.Should().BeFalse();
        funn.ObservationQualityTypeId.Should().BeNull();
        kontekst.DynamicProperties.Should().BeEmpty();
    }

    [Fact]
    public void Felt_uten_ny_verdi_hoppes_over()
    {
        var (record, funn, kontekst) = Oppsett();

        AnnotationApplier.Anvend(
            [Annotasjon(1, felter: Felt("ScientificName", "Bubo bubo", null))],
            record, funn, kontekst);

        record.ScientificName.Should().Be("Bubo bubo");
        funn.HasAnnotations.Should().BeFalse();
    }
}
