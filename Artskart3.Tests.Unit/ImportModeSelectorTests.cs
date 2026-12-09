using Artskart3.Core.Application.Import;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Modusvalget er logikken som avgjør om en nattlig kjøring leser noen tusen poster
/// eller 64 millioner. Den er ren, så den kan festes helt i tester.
/// </summary>
public class ImportModeSelectorTests
{
    private static ImportNodeState Tilstand(
        ImportUpdateMode modus = ImportUpdateMode.Ordinary,
        DateTime? vannmerke = null,
        int feil = 0) =>
        new(43, modus, vannmerke, feil);

    private static readonly DateTime IGår = new(2026, 11, 25, 2, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Node_uten_rad_er_forste_import()
    {
        var valg = ImportModeSelector.Velg(null, tvungetHoppOverSlettede: false);

        valg.Kjør.Should().BeTrue();
        valg.ChangedAfter.Should().BeNull("hele noden må leses");
        valg.HoppOverSlettede.Should().BeTrue(
            "ingen rad i index kan være utdatert, så en slettemerket post kan ikke slette noe");
    }

    [Fact]
    public void Node_uten_vannmerke_er_ogsa_forste_import()
    {
        var valg = ImportModeSelector.Velg(Tilstand(), tvungetHoppOverSlettede: false);

        valg.ChangedAfter.Should().BeNull();
        valg.HoppOverSlettede.Should().BeTrue();
    }

    /// <summary>
    /// Den nattlige kjøringen. Det viktigste enkelttilfellet i hele klassen: uten
    /// vannmerket her ville hver natt vært en full reimport av alle aktive noder.
    /// </summary>
    [Fact]
    public void Node_med_vannmerke_leses_inkrementelt()
    {
        var valg = ImportModeSelector.Velg(Tilstand(vannmerke: IGår), tvungetHoppOverSlettede: false);

        valg.Kjør.Should().BeTrue();
        valg.ChangedAfter.Should().Be(IGår);
    }

    /// <summary>
    /// Speilbildet av «første import»: nå FINNES det rader som kan være utdaterte, og
    /// det er de slettemerkede postene som skal fjerne dem. Hopper vi over dem,
    /// utføres sletting aldri — stille, og uten at noe radtall ser galt ut.
    /// </summary>
    [Fact]
    public void Inkrementell_lesing_tar_alltid_med_slettemerkede()
    {
        var valg = ImportModeSelector.Velg(Tilstand(vannmerke: IGår), tvungetHoppOverSlettede: true);

        valg.HoppOverSlettede.Should().BeFalse(
            "overstyringen skal ikke kunne stanse sletting");
    }

    [Fact]
    public void Reindeksering_leser_alt_inkludert_slettemerkede()
    {
        var valg = ImportModeSelector.Velg(
            Tilstand(ImportUpdateMode.ReIndex, vannmerke: IGår),
            tvungetHoppOverSlettede: false);

        valg.Kjør.Should().BeTrue();
        valg.ChangedAfter.Should().BeNull("en reindeksering leser hele noden på nytt");
        valg.HoppOverSlettede.Should().BeFalse("det er de slettemerkede som fjerner rader");
    }

    [Theory]
    [InlineData(ImportUpdateMode.Disabled)]
    [InlineData(ImportUpdateMode.Deleted)]
    [InlineData(ImportUpdateMode.ErrorDisabled)]
    public void Deaktiverte_kilder_kjores_ikke(ImportUpdateMode modus)
    {
        var valg = ImportModeSelector.Velg(Tilstand(modus, vannmerke: IGår), false);

        valg.Kjør.Should().BeFalse();
        valg.Begrunnelse.Should().NotBeEmpty("loggen skal si hvorfor noden ble hoppet over");
    }

    [Fact]
    public void Overstyringen_virker_pa_forste_import_av_en_node_med_rad()
    {
        // Riggen nullstiller en node og importerer den på nytt. Da står raden igjen uten
        // vannmerke, og flagget skal fortsatt kunne slå inn.
        var valg = ImportModeSelector.Velg(Tilstand(), tvungetHoppOverSlettede: true);

        valg.HoppOverSlettede.Should().BeTrue();
    }

    [Fact]
    public void Begrunnelsen_skiller_de_tre_tilfellene()
    {
        var første = ImportModeSelector.Velg(null, false).Begrunnelse;
        var inkrementell = ImportModeSelector.Velg(Tilstand(vannmerke: IGår), false).Begrunnelse;
        var reindeks = ImportModeSelector.Velg(Tilstand(ImportUpdateMode.ReIndex), false).Begrunnelse;

        første.Should().NotBe(inkrementell);
        inkrementell.Should().NotBe(reindeks);
        reindeks.Should().NotBe(første);
    }
}

/// <summary>
/// Feiltellingen. Regelen er arvet fra Artskart 2 og er rarere enn den ser ut, så den
/// står festet her framfor i en kommentar.
/// </summary>
public class ImportStateRulesTests
{
    [Fact]
    public void Fire_feil_deaktiverer_ikke()
    {
        var (teller, modus) = ImportStateRules.EtterFeil(3, ImportUpdateMode.Ordinary);

        teller.Should().Be(4);
        modus.Should().Be(ImportUpdateMode.Ordinary);
    }

    [Fact]
    public void Femte_feil_deaktiverer()
    {
        var (teller, modus) = ImportStateRules.EtterFeil(4, ImportUpdateMode.Ordinary);

        teller.Should().Be(5);
        modus.Should().Be(ImportUpdateMode.ErrorDisabled);
    }

    [Fact]
    public void Tiende_feil_deaktiverer_ogsa()
    {
        var (_, modus) = ImportStateRules.EtterFeil(9, ImportUpdateMode.ErrorDisabled);

        modus.Should().Be(ImportUpdateMode.ErrorDisabled);
    }

    /// <summary>
    /// Importen skal ikke overskrive et menneskes valg med sitt eget.
    /// </summary>
    [Theory]
    [InlineData(ImportUpdateMode.Disabled)]
    [InlineData(ImportUpdateMode.Deleted)]
    public void Manuell_deaktivering_beholdes(ImportUpdateMode modus)
    {
        var (teller, resultat) = ImportStateRules.EtterFeil(4, modus);

        teller.Should().Be(5, "telleren går likevel opp");
        resultat.Should().Be(modus);
    }

    [Fact]
    public void Suksess_nullstiller_en_vanlig_teller()
    {
        ImportStateRules.EtterSuksess(3).Should().Be(0);
    }

    /// <summary>
    /// DETTE ER DEN RARE DELEN, og den er portert med vilje. Står telleren på nøyaktig
    /// fem, ble kilden nettopp deaktivert, og én vellykket kjøring skal ikke viske ut
    /// sporet. Noen må se på årsaken og sette <c>UpdateMode</c> tilbake selv.
    /// </summary>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(15)]
    public void Suksess_nullstiller_ikke_nar_telleren_star_pa_en_grense(int teller)
    {
        ImportStateRules.EtterSuksess(teller).Should().Be(teller);
    }
}
