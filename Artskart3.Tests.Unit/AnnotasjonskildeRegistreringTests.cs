using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Infrastructure.DependencyInjection;
using Artskart3.Infrastructure.Import;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Hvilken annotasjonskilde beholderen gir, og at den i det hele tatt kan løses.
///
/// HVORFOR DETTE TRENGER EN TEST. Valget tas ved REGISTRERING og ikke ved oppslag, så en
/// feil her viser seg først når workeren starter — og da som en beholderfeil under
/// oppstart av en nattjobb, ikke som noe noen ser i en test. Det er også her de to
/// implementasjonene kan komme i veien for hverandre.
/// </summary>
public class AnnotasjonskildeRegistreringTests
{
    private static IAnnotationSource? Løs(ImportOptions? innstillinger)
    {
        var tjenester = new ServiceCollection();

        // Verten gjør dette; her må det sies eksplisitt. FileAnnotationSource tar en
        // ILogger i konstruktøren, så uten denne feiler oppslaget på riggen og ikke på
        // registreringen.
        tjenester.AddLogging();
        tjenester.AddImportServices(innstillinger);

        return tjenester.BuildServiceProvider().GetService<IAnnotationSource>();
    }

    private static AnnotationServiceOptions Konfigurert() => new() { ClientSecret = "hemmelig" };

    [Fact]
    public void Uten_konfigurasjon_registreres_ingen_kilde()
    {
        // Dagens drift: importen kjører uten annotasjoner, og det er ikke en feil.
        Løs(null).Should().BeNull();
        Løs(new ImportOptions()).Should().BeNull();
    }

    [Fact]
    public void Konfigurert_tjeneste_gir_den_levende_kilden()
    {
        Løs(new ImportOptions { AnnotationService = Konfigurert() })
            .Should().BeOfType<HttpAnnotationSource>();
    }

    /// <summary>
    /// Snapshotet vinner. Er begge satt, er det en paritetskjøring, og den levende
    /// tjenesten ville gjort målingen uetterrettelig — settet endrer seg mellom de to
    /// sidene, som kjører åtte timer fra hverandre.
    /// </summary>
    [Fact]
    public void Snapshotet_vinner_over_tjenesten()
    {
        var katalog = Directory.CreateTempSubdirectory();

        try
        {
            var kilde = Løs(new ImportOptions
            {
                AnnotationFixtureDirectory = katalog.FullName,
                AnnotationService = Konfigurert()
            });

            kilde.Should().BeOfType<FileAnnotationSource>();
        }
        finally
        {
            katalog.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Kilden MÅ være singleton. Globalsettet er 5 405 annotasjoner i 17 MB, og bufferet
    /// ligger i instansen — en transient registrering ville lastet det ned på nytt for
    /// hver av de 39 nodene uten at noe annet så galt ut.
    /// </summary>
    [Fact]
    public void Den_levende_kilden_er_singleton()
    {
        var tjenester = new ServiceCollection();

        // Verten gjør dette; her må det sies eksplisitt. FileAnnotationSource tar en
        // ILogger i konstruktøren, så uten denne feiler oppslaget på riggen og ikke på
        // registreringen.
        tjenester.AddLogging();
        tjenester.AddImportServices(new ImportOptions { AnnotationService = Konfigurert() });

        var beholder = tjenester.BuildServiceProvider();

        beholder.GetRequiredService<IAnnotationSource>()
            .Should().BeSameAs(beholder.GetRequiredService<IAnnotationSource>());

        beholder.GetRequiredService<IAnnotationTokenProvider>()
            .Should().BeSameAs(beholder.GetRequiredService<IAnnotationTokenProvider>(),
                "tokenbufferet deles bare hvis henteren er én instans");
    }
}
