using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Sensitivity;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Avgjørelsen om et funn er sensitivt. Port av Artskart 2s
/// <c>ProcessSensitiveObservations.SensitiveResult</c>, og rekkefølgen på sjekkene er
/// bevart med vilje — testene pinner den, siden den ikke er den man ville skrevet fra
/// grunnen.
/// </summary>
public class SensitivityEvaluatorTests
{
    private const int Hubro = 12345;

    private static ImportedObservation Funn(DateTime? samlet = null, string? datasett = null,
        params byte[] atferd)
    {
        var funn = new ImportedObservation
        {
            DateTimeCollected = samlet,
            DatasetId = datasett
        };

        foreach (var id in atferd) funn.BehaviorIds.Add(id);

        return funn;
    }

    private static SpeciesSensitivity Regel(
        int cellSize = 4,
        AccessCategory[]? kategorier = null,
        BreedingWindow? hekketid = null,
        SensitiveBehavior[]? atferd = null) =>
        new(Hubro, "Bubo bubo", cellSize, kategorier ?? [AccessCategory.A], hekketid, atferd);

    [Fact]
    public void Ingen_regel_og_usensitivt_datasett_gir_ikke_sensitiv()
    {
        var dom = SensitivityEvaluator.Evaluate(Funn(), null, datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
        dom.KreverRedigering.Should().BeFalse();
    }

    /// <summary>Et sensitivt datasett maskerer alt i det, også arter uten egen regel.</summary>
    [Fact]
    public void Ingen_regel_men_sensitivt_datasett_maskerer()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(datasett: "NINA-insekt"), null, datasetIsSensitive: true);

        dom.Action.Should().Be(SensitivityAction.Masker);
        dom.Reason.Should().Be("NINA-insekt");
        dom.NotificationCode.Should().Be(RecordNotificationCode.DatasetShouldBeMasked);
    }

    [Fact]
    public void Regel_uten_innsynskategori_gjelder_ikke()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(), Regel(kategorier: []), datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
    }

    [Fact]
    public void Kategori_A_maskerer_til_regelens_rutestorrelse()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(), Regel(cellSize: 8, kategorier: [AccessCategory.A]), datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Masker);
        dom.CellSizeKm.Should().Be(8);
        dom.Reason.Should().Be("Bubo bubo");
        dom.NotificationCode.Should().Be(RecordNotificationCode.RecordShouldBeMasked);
    }

    [Fact]
    public void Kategori_C_alene_skjuler()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(), Regel(kategorier: [AccessCategory.C]), datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Skjul);
        dom.NotificationCode.Should().Be(RecordNotificationCode.RecordShouldBeHidden);
    }

    /// <summary>Rutestørrelse 0 betyr «skjul helt», ikke «ingen maskering».</summary>
    [Fact]
    public void Rutestorrelse_null_skjuler()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(), Regel(cellSize: 0, kategorier: [AccessCategory.B]), datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Skjul);
    }

    [Fact]
    public void Funn_i_hekketiden_maskeres()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(samlet: new DateTime(2024, 4, 15)),
            Regel(hekketid: new BreedingWindow(3, 1, 6, 30)),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Masker);
    }

    /// <summary>Har regelen et hekkevindu og funnet ligger utenfor, gjelder den ikke.</summary>
    [Fact]
    public void Funn_utenfor_hekketiden_er_ikke_sensitivt()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(samlet: new DateTime(2024, 9, 15)),
            Regel(hekketid: new BreedingWindow(3, 1, 6, 30)),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
    }

    /// <summary>Uten dato kan vi ikke vite om funnet er i hekketiden. Da gjelder ikke regelen.</summary>
    [Fact]
    public void Funn_uten_dato_faller_utenfor_et_hekkevindu()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(samlet: null),
            Regel(hekketid: new BreedingWindow(3, 1, 6, 30)),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
    }

    /// <summary>
    /// HEKKETIDEN SLÅR ATFERDSSJEKKEN. Regelen krever en atferd funnet ikke har, men
    /// funnet er i hekketiden — da maskeres det likevel. Det er Artskart 2s rekkefølge,
    /// og den er verdt å pinne fordi den er lett å snu ved en opprydding.
    /// </summary>
    [Fact]
    public void Hekketiden_slaar_atferdskravet()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(samlet: new DateTime(2024, 4, 15), atferd: 2),
            Regel(hekketid: new BreedingWindow(3, 1, 6, 30),
                  atferd: [SensitiveBehavior.Reproductive]),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Masker);
    }

    [Fact]
    public void Regel_med_atferdskrav_gjelder_ikke_naar_funnet_har_annen_atferd()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(atferd: (byte)SensitiveBehavior.Feeding),
            Regel(atferd: [SensitiveBehavior.Reproductive]),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
    }

    [Fact]
    public void Regel_med_atferdskrav_gjelder_naar_atferden_stemmer()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(atferd: (byte)SensitiveBehavior.Reproductive),
            Regel(atferd: [SensitiveBehavior.Reproductive]),
            datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.Masker);
    }

    /// <summary>
    /// ET FUNN UTEN REGISTRERT ATFERD GÅR FRI når regelen krever en atferd. Artskart 2
    /// har en kommentar om nettopp det — «we assume that no behavior means not
    /// sensitive» — og det er en bevisst, men diskutabel, antakelse. Pinnet her så en
    /// framtidig endring blir et valg og ikke et uhell.
    /// </summary>
    [Fact]
    public void Funn_uten_atferd_gaar_fri_naar_regelen_krever_atferd()
    {
        var dom = SensitivityEvaluator.Evaluate(
            Funn(), Regel(atferd: [SensitiveBehavior.Reproductive]), datasetIsSensitive: false);

        dom.Action.Should().Be(SensitivityAction.IkkeSensitiv);
    }

    /// <summary>
    /// Faller regelen bort, men datasettet er sensitivt, maskeres funnet likevel. Begge
    /// utveiene fra regelen må lande på datasettsjekken.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Datasettet_fanger_opp_funn_regelen_slipper(bool utenforHekketid)
    {
        var regel = utenforHekketid
            ? Regel(hekketid: new BreedingWindow(3, 1, 6, 30))
            : Regel(atferd: [SensitiveBehavior.Reproductive]);

        var dom = SensitivityEvaluator.Evaluate(
            Funn(samlet: new DateTime(2024, 9, 15), datasett: "sensitivt"),
            regel,
            datasetIsSensitive: true);

        dom.Action.Should().Be(SensitivityAction.Masker);
        dom.Reason.Should().Be("sensitivt");
    }

    [Fact]
    public void Uavklart_er_standardverdien_og_krever_ikke_redigering()
    {
        default(SensitivityVerdict).Action.Should().Be(SensitivityAction.Uavklart);
        default(SensitivityVerdict).KreverRedigering.Should().BeFalse();
    }
}
