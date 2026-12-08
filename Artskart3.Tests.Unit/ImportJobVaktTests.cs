extern alias workers;

using System.Reflection;
using FluentAssertions;
using Hangfire;
using Microsoft.Extensions.Logging;
using ImportJob = workers::Artskart3.Workers.Import.ImportJob;
using ImportService = workers::Artskart3.Workers.Import.ImportService;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Vaktene rundt den nattlige importen: advarselen når <c>Import:Nodes</c> holder
/// aktive noder utenfor, og at Hangfire ikke prøver jobben på nytt av seg selv.
/// </summary>
public class ImportJobVaktTests
{
    [Fact]
    public void Overstyring_som_utelater_aktive_noder_gir_advarsel()
    {
        var logger = new Fangstlogger();

        ImportService.AdvarOmNodeoverstyring([1010], [1010, 459, 68], logger);

        logger.Advarsler.Should().ContainSingle()
            .Which.Should().Contain("2 av 3 aktive noder hoppes over");
    }

    [Fact]
    public void Overstyring_som_dekker_alle_aktive_noder_gir_ingen_advarsel()
    {
        var logger = new Fangstlogger();

        ImportService.AdvarOmNodeoverstyring([459, 68, 9999], [459, 68], logger);

        logger.Advarsler.Should().BeEmpty();
    }

    [Fact]
    public void Importjobben_prover_ikke_pa_nytt_av_seg_selv()
    {
        var metode = typeof(ImportJob).GetMethod(nameof(ImportJob.ExecuteAsync))!;

        metode.GetCustomAttribute<AutomaticRetryAttribute>()
            .Should().NotBeNull()
            .And.Subject.As<AutomaticRetryAttribute>().Attempts.Should().Be(0);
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
