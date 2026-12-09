using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Innkoblingen av annotasjoner i <see cref="ImportRecordProcessor"/>. Fase 10, plan 4.11.
///
/// DET LASTBÆRENDE ER REKKEFØLGEN: annotasjonene anvendes FØR stegene, så taksonomi- og
/// geometristeget ser den annoterte verdien. Kjørte de etter, ville posten blitt tolket på
/// kildens verdi og annotasjonen bare overskrevet resultatet halvveis. Det er den
/// egenskapen testene her fester.
/// </summary>
public class ImportRecordProcessorAnnotationTests
{
    private static readonly ImportRunSettings Settings = new()
    {
        NodeId = 43,
        ProcessEngineId = 7,
        ProcessedAt = new DateTime(2026, 11, 4, 9, 0, 0),
        ImportedAt = new DateTime(2026, 11, 4, 9, 0, 5)
    };

    /// <summary>Et steg som bare husker hva posten så ut som da det kjørte.</summary>
    private sealed class Speilsteg(ImportStepType type, Action<CacheRecord> husk) : IImportStep
    {
        public ImportStepType StepType => type;

        public ImportRecordResult ValidateAndImport(
            CacheRecord record, ImportedObservation observation, ImportContext context)
        {
            husk(record);

            return ImportRecordResult.Ok();
        }
    }

    private static AnnotationDto Annotasjon(
        int id, string proxyId, bool flagg = false, params AnnotationFieldDto[] felter) =>
        new()
        {
            Id = id,
            DatetimeCreated = new DateTime(2026, 1, 1),
            DatetimeChanged = new DateTime(2026, 1, 1),
            Actions = new AnnotationActionsDto { FlagObservations = flagg, AcceptChanges = true },
            Observations = [new AnnotationObservationDto { ObservationProxyId = proxyId }],
            Fields = [.. felter]
        };

    private static CacheRecord Post() => new()
    {
        Id = "post-a",
        ScientificName = "Bubo bubo",
        Latitude = 60.1,
        Longitude = 10.2,
        HashCode = 12345
    };

    [Fact]
    public void Stegene_ser_den_annoterte_verdien_ikke_kildens()
    {
        string? settAvSteget = null;

        var matcher = new AnnotationMatcher(
            [Annotasjon(1, "post-a",
                felter: new AnnotationFieldDto
                {
                    Name = "ScientificName",
                    OriginalValue = "Bubo bubo",
                    NewValue = "Bubo scandiacus"
                })],
            []);

        var prosessor = new ImportRecordProcessor(
            [new Speilsteg(ImportStepType.Pre, r => settAvSteget = r.ScientificName)],
            matcher);

        prosessor.Process(Post(), Settings);

        settAvSteget.Should().Be("Bubo scandiacus",
            "annotasjonen maa vaere anvendt foer taksonomisteget slaar opp navnet");
    }

    [Fact]
    public void Uten_matcher_roeres_posten_ikke()
    {
        string? settAvSteget = null;

        var prosessor = new ImportRecordProcessor(
            [new Speilsteg(ImportStepType.Pre, r => settAvSteget = r.ScientificName)]);

        var utfall = prosessor.Process(Post(), Settings);

        settAvSteget.Should().Be("Bubo bubo");
        utfall.Observation.HasAnnotations.Should().BeFalse();
        utfall.Observation.AnnotationOutcomes.Should().BeEmpty();
    }

    [Fact]
    public void Annotasjon_som_ikke_treffer_posten_gjor_ingenting()
    {
        var matcher = new AnnotationMatcher([Annotasjon(1, "en-annen-post", flagg: true)], []);

        var prosessor = new ImportRecordProcessor([], matcher);

        var utfall = prosessor.Process(Post(), Settings);

        utfall.Observation.AnnotationOutcomes.Should().BeEmpty();
        utfall.Observation.ObservationQualityTypeId.Should().BeNull();
    }

    [Fact]
    public void Utfallet_per_annotasjon_baeres_ut_paa_observasjonen()
    {
        var matcher = new AnnotationMatcher([Annotasjon(4711, "post-a", flagg: true)], []);

        var utfall = new ImportRecordProcessor([], matcher).Process(Post(), Settings);

        utfall.Observation.AnnotationOutcomes.Should().HaveCount(1);
        utfall.Observation.AnnotationOutcomes[0].AnnotationId.Should().Be(4711);
        utfall.Observation.AnnotationOutcomes[0].Kind.Should().Be(AnnotationOutcomeKind.IngenEndring);
        utfall.Observation.HasTag(Tag.QualityIssue).Should().BeTrue();
    }

    /// <summary>
    /// Sporene havner i <c>DynamicProperties</c>, som serialiseres etter at stegene er
    /// ferdige — så annotasjonens id og kildens verdi må være i konteksten fra før.
    /// </summary>
    [Fact]
    public void Sporene_naar_fram_til_den_serialiserte_kolonnen()
    {
        var matcher = new AnnotationMatcher(
            [Annotasjon(99, "post-a",
                felter: new AnnotationFieldDto
                {
                    Name = "ScientificName",
                    OriginalValue = "Bubo bubo",
                    NewValue = "Bubo scandiacus"
                })],
            []);

        var utfall = new ImportRecordProcessor([], matcher).Process(Post(), Settings);

        utfall.Observation.DynamicProperties.Should().NotBeNull();
        utfall.Observation.DynamicProperties.Should().Contain("\"_annotationIds\":\"99\"");
        utfall.Observation.DynamicProperties.Should().Contain("\"_original_ScientificName\":\"Bubo bubo\"");
    }

    /// <summary>
    /// En slettet post skal bare identifiseres. Annotasjonene skal ikke anvendes — det
    /// ville vært å tolke en post som er på vei ut.
    /// </summary>
    [Fact]
    public void Slettet_post_annoteres_ikke()
    {
        var matcher = new AnnotationMatcher([Annotasjon(1, "post-a", flagg: true)], []);

        var post = Post();

        post.IsDeleted = true;

        var utfall = new ImportRecordProcessor([], matcher).Process(post, Settings);

        utfall.Observation.AnnotationOutcomes.Should().BeEmpty();
        utfall.Observation.ObservationQualityTypeId.Should().BeNull();
    }

    [Fact]
    public void Hashen_baerer_kildens_verdi_ogsa_naar_annotasjoner_traff()
    {
        var matcher = new AnnotationMatcher(
            [Annotasjon(1, "post-a",
                felter: new AnnotationFieldDto
                {
                    Name = "ScientificName",
                    OriginalValue = "Bubo bubo",
                    NewValue = "Bubo scandiacus"
                })],
            []);

        var utfall = new ImportRecordProcessor([], matcher).Process(Post(), Settings);

        utfall.Observation.HashCode.Should().Be(12345,
            "Artskart 2 rekalkulerer her; Artskart 3 baerer kildens hash. Kap. 1e");
    }
}
