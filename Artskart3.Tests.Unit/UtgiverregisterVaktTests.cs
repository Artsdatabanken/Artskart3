extern alias workers;

using FluentAssertions;
using Microsoft.Extensions.Logging;
using ImportService = workers::Artskart3.Workers.Import.ImportService;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Vakten som nekter import når utgiverregisteret er tomt.
///
/// HVORFOR DEN FINNES. <c>ImportRecordIdStep</c> slår opp utgiveren på
/// institusjonskoden, og importen kan ikke opprette en —
/// <c>IOrganizationCreator</c> lager bare datasett under en utgiver som alt eksisterer.
/// Er registeret tomt, avvises HVER post med <c>InstitutionCodeNotKnown</c>, kjøringen
/// bruker full tid, og Hangfire melder «Succeeded».
///
/// Målt: node 387 ga 0 importerte og 2 921 avviste poster fordi
/// <c>OrganizationMirror:RefreshBeforeImport</c> ikke var satt. Det tok tre kjøringer å
/// finne, nettopp fordi ingenting feilet.
/// </summary>
public class UtgiverregisterVaktTests
{
    [Fact]
    public void Tomt_utgiverregister_kaster()
    {
        var handling = () => ImportService.KrevUtgivere(0);

        handling.Should().Throw<InvalidOperationException>();
    }

    /// <summary>
    /// MELDINGEN MÅ VÆRE HANDLINGSRETTET. Den som møter denne feilen midt i en nulldag
    /// skal se hva som mangler, ikke bare at noe er tomt — det var nettopp mangelen på
    /// en slik melding som kostet tre kjøringer.
    /// </summary>
    [Fact]
    public void Meldingen_navngir_oppsettet_som_mangler()
    {
        var handling = () => ImportService.KrevUtgivere(0);

        handling.Should().Throw<InvalidOperationException>()
            .Which.Message.Should()
                .Contain("OrganizationMirror:RefreshBeforeImport").And
                .Contain("InstitutionCodeNotKnown");
    }

    [Fact]
    public void Utgivere_i_basen_slipper_gjennom()
    {
        var handling = () => ImportService.KrevUtgivere(57);

        handling.Should().NotThrow();
    }

    /// <summary>
    /// TOMT ALIASREGISTER ADVARES OM, MEN STOPPER IKKE. Da forsvinner bare postene med en
    /// historisk kode, ikke alle — kjøringen er delvis nyttig, i motsetning til en uten
    /// utgivere. Det fatale tilfellet dekkes av <c>ImportJob.SpeilAliasene</c>, som
    /// kaster når speilingen feiler mot en tom tabell.
    /// </summary>
    [Fact]
    public void Tomt_aliasregister_advarer_uten_a_kaste()
    {
        var logger = new Fangstlogger();

        var handling = () => ImportService.AdvarOmTommeAliaser(57, 0, logger);

        handling.Should().NotThrow();
        logger.Advarsler.Should().ContainSingle()
            .Which.Should().Contain("Aliasregisteret er tomt");
    }

    [Fact]
    public void Aliaser_i_basen_gir_ingen_advarsel()
    {
        var logger = new Fangstlogger();

        ImportService.AdvarOmTommeAliaser(57, 134, logger);

        logger.Advarsler.Should().BeEmpty();
    }

    private sealed class Fangstlogger : ILogger
    {
        public List<string> Advarsler { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Advarsler.Add(formatter(state, exception));
        }
    }
}
