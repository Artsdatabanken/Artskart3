using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Models;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Hopp over uendrede poster. Fase 9, speiling av Artskart 2
/// <c>RecordsProcessor.cs:180-192</c>.
///
/// TRE LEDD SOM ALLE MÅ HOLDE, og det tredje er det som gjør de to første trygge:
/// annotasjonstjenesten er levende, så en annotasjon kan endre posten uten at cachens
/// hash rører seg. Hvert ledd har sin egen test, for en sjekk som feiler i retning «hopp
/// over» er stille — raden blir bare stående som den var.
/// </summary>
public class HoppOverUendretTests
{
    private const int Motor = 7;
    private const int Hash = 12345;

    private static readonly DateTime SistFullført = new(2026, 11, 20, 3, 0, 0, DateTimeKind.Utc);

    private static ImportRunSettings Innstillinger(DateTime? sistFullført = null) => new()
    {
        NodeId = 43,
        ProcessEngineId = Motor,
        ProcessedAt = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc),
        ImportedAt = new DateTime(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc),
        LastFinished = sistFullført ?? SistFullført
    };

    private static CacheRecord Post(int hash = Hash) => new()
    {
        Id = "post-a",
        OccurrenceID = "urn:katalog:post-a",
        ScientificName = "Bubo bubo",
        Latitude = 60.1,
        Longitude = 10.2,
        HashCode = hash
    };

    /// <summary>Et oppslag som svarer med én kjent post.</summary>
    private sealed class Oppslag(int hash = Hash, int motor = Motor) : IProcessedRecordLookup
    {
        public int Count => 1;

        public ProcessedRecordInfo? Finn(string? occurrenceId) =>
            occurrenceId == "urn:katalog:post-a"
                ? new ProcessedRecordInfo(occurrenceId, "o/post-a", hash, motor)
                : null;
    }

    private static AnnotationMatcher Matcher(DateTime opprettet, DateTime endret) =>
        new([], [new AnnotationDto
        {
            Id = 1,
            DatetimeCreated = opprettet,
            DatetimeChanged = endret
        }]);

    private static ImportRecordStatus Kjør(
        IProcessedRecordLookup? oppslag,
        CacheRecord? post = null,
        ImportRunSettings? innstillinger = null,
        AnnotationMatcher? matcher = null) =>
        new ImportRecordProcessor([], matcher)
            .Process(post ?? Post(), innstillinger ?? Innstillinger(), oppslag)
            .Status;

    [Fact]
    public void Hopper_over_nar_alle_tre_ledd_holder()
    {
        Kjør(new Oppslag()).Should().Be(ImportRecordStatus.Unchanged);
    }

    /// <summary>Cachen er endret. Dette er leddet som gjør hele mekanismen nyttig.</summary>
    [Fact]
    public void Hopper_ikke_over_nar_hashen_er_endret()
    {
        Kjør(new Oppslag(hash: 99999)).Should().NotBe(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// Raden ble skrevet av en annen tolkningsversjon. Dette er hele mekanismen bak
    /// <c>ProsessEngineHistory</c>: bumpes den, faller alle poster gjennom her.
    /// </summary>
    [Fact]
    public void Hopper_ikke_over_nar_motoren_er_en_annen()
    {
        Kjør(new Oppslag(motor: Motor - 1)).Should().NotBe(ImportRecordStatus.Unchanged);
    }

    [Fact]
    public void Hopper_ikke_over_nar_en_annotasjon_er_ny()
    {
        var ny = SistFullført.AddHours(1);

        Kjør(new Oppslag(), matcher: Matcher(opprettet: ny, endret: ny))
            .Should().NotBe(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// EN REDIGERT ANNOTASJON HAR GAMMEL <c>DatetimeCreated</c>. Sjekkes bare
    /// opprettelsestiden, glipper nettopp de annotasjonene noen har rettet siden i går —
    /// og posten blir stående med den gamle verdien.
    /// </summary>
    [Fact]
    public void Hopper_ikke_over_nar_en_annotasjon_er_endret_etterpa()
    {
        Kjør(new Oppslag(), matcher: Matcher(
                opprettet: SistFullført.AddDays(-30),
                endret: SistFullført.AddHours(1)))
            .Should().NotBe(ImportRecordStatus.Unchanged);
    }

    [Fact]
    public void Hopper_over_nar_annotasjonen_er_eldre_enn_forrige_kjoring()
    {
        Kjør(new Oppslag(), matcher: Matcher(
                opprettet: SistFullført.AddDays(-30),
                endret: SistFullført.AddDays(-20)))
            .Should().Be(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// Uten oppslag gjøres ingen sjekk. Det er slik ReIndex og RetryTaxons får tolket alt
    /// om, og det tilsvarer Artskart 2s <c>ReprocessNoHash</c>.
    /// </summary>
    [Fact]
    public void Hopper_ikke_over_uten_oppslag()
    {
        Kjør(null).Should().NotBe(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// Noden er aldri fullført, så annotasjonenes alder kan ikke måles mot noe. Da er
    /// tredje ledd blindt, og ingenting skal hoppes over.
    /// </summary>
    [Fact]
    public void Hopper_ikke_over_nar_noden_aldri_er_fullfort()
    {
        var innstillinger = new ImportRunSettings
        {
            NodeId = 43,
            ProcessEngineId = Motor,
            ProcessedAt = SistFullført,
            ImportedAt = SistFullført,
            LastFinished = null
        };

        Kjør(new Oppslag(), innstillinger: innstillinger)
            .Should().NotBe(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// Posten finnes ikke i index. Et tomt treff betyr «kan ikke hoppes over», og det
    /// dekker også dubletter, som oppslaget utelater med vilje.
    /// </summary>
    [Fact]
    public void Hopper_ikke_over_nar_posten_ikke_finnes_i_index()
    {
        var post = Post();
        post.OccurrenceID = "urn:katalog:ukjent";

        Kjør(new Oppslag(), post).Should().NotBe(ImportRecordStatus.Unchanged);
    }

    [Fact]
    public void Hopper_ikke_over_en_post_uten_occurrenceid()
    {
        var post = Post();
        post.OccurrenceID = null;

        Kjør(new Oppslag(), post).Should().NotBe(ImportRecordStatus.Unchanged);
    }

    /// <summary>
    /// En slettet post skal fjernes uansett hva index har. Sjekken ligger etter
    /// slettegrenen i <c>Process</c>, så den kan ikke komme i veien — men det er verdt en
    /// test, for en slettet post som ble hoppet over ville blitt stående for alltid.
    /// </summary>
    [Fact]
    public void Rorer_ikke_en_slettet_post()
    {
        var post = Post();
        post.IsDeleted = true;

        Kjør(new Oppslag(), post).Should().Be(ImportRecordStatus.DeletedWithoutIdentity);
    }

    // --- Modusvalget ------------------------------------------------------

    /// <summary>
    /// ReIndex og RetryTaxons finnes for å tolke om. Ble hashen trodd der, ville en
    /// reindeks hoppet over alt og sett ut som en kjøring som gikk fint på to minutter.
    /// </summary>
    [Theory]
    [InlineData(ImportUpdateMode.ReIndex)]
    [InlineData(ImportUpdateMode.RetryTaxons)]
    public void Modusene_som_skal_tolke_om_stoler_ikke_pa_hashen(ImportUpdateMode modus)
    {
        var valg = ImportModeSelector.Velg(
            new ImportNodeState(43, modus, new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc), 0),
            tvungetHoppOverSlettede: false);

        valg.StolPåHash.Should().BeFalse();
    }

    [Fact]
    public void Den_nattlige_kjoringen_stoler_pa_hashen()
    {
        var valg = ImportModeSelector.Velg(
            new ImportNodeState(43, ImportUpdateMode.Ordinary,
                new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc), 0),
            tvungetHoppOverSlettede: false);

        valg.StolPåHash.Should().BeTrue();
    }
}
