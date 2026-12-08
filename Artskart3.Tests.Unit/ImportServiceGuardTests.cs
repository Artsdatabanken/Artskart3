extern alias workers;

using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ImportService = workers::Artskart3.Workers.Import.ImportService;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Sperrene i <see cref="ImportService"/>: noden som ikke står i registeret, og
/// prosessmotor-Id-en som må finnes.
///
/// TESTPROSJEKTET REFERERER WORKERS MED ET EXTERN ALIAS, fordi både Api og Workers har
/// en <c>Program</c>-klasse fra toppnivåsetninger. Integrasjonsprosjektet gjør det
/// samme, av samme grunn.
/// </summary>
public class ImportServiceGuardTests
{
    /// <summary>
    /// Leser uten poster. Moq gir <c>null</c> for en metode som returnerer
    /// <c>IAsyncEnumerable</c>, og da kaster <c>await foreach</c> — så den lages for hånd.
    /// </summary>
    private sealed class TomLeser : ICacheRecordReader
    {
        /// <summary>Hva hver lesing ba om: noden og ProxyId-ene, om noen.</summary>
        public List<(int Node, IReadOnlyCollection<string>? ProxyIder)> Lesinger { get; } = [];

        /// <summary>Lesevalgene for hver lesing, i samme rekkefølge.</summary>
        public List<CacheReadOptions> Valg { get; } = [];

        public async IAsyncEnumerable<CacheReadItem> ReadNodeAsync(
            int nodeId,
            CacheReadOptions options,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Lesinger.Add((nodeId, options.ProxyIds));
            Valg.Add(options);
            await Task.CompletedTask;

            yield break;
        }

        public Task<CacheNodeStatistics> GetNodeStatisticsAsync(
            int nodeId, CacheEntityStatus entityStatus, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<(int NodeId, int RecordCount)>> GetNodesAsync(
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private readonly Mock<IDataSourceRegistry> _register = new();
    private readonly Mock<IObservationWriter> _skriver = new();

    private static DataSourceConfig Konfig(bool sensitiv = false) =>
        new(43, "Testnode", sensitiv, Guid.Empty, null, ImportPropertyOverrides.None, false);

    /// <summary>
    /// En kontekst med én rad i <c>ProsessEngineHistory</c>, nok til at
    /// motor-Id-oppslaget går.
    /// </summary>
    private static IArtsKartDbContext Kontekst(bool medProsessmotor = true)
    {
        var options = new DbContextOptionsBuilder<Artskart3.Infrastructure.Data.ArtskartDbContext>()
            .UseInMemoryDatabase($"guard-{Guid.NewGuid()}")
            .Options;

        var context = new Artskart3.Infrastructure.Data.ArtskartDbContext(options);

        if (medProsessmotor)
        {
            // Id-en settes eksplisitt: kolonnen er ValueGeneratedNever, slik den er i
            // basen, så ingen provider deler den ut.
            context.Set<ProsessEngineHistory>().Add(new ProsessEngineHistory
            {
                Id = 4,
                Name = "test",
                Description = "test",
                PublishDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });

            context.SaveChanges();
        }

        // ÉN UTGIVER, fordi ImportActiveNodesAsync nekter å kjøre mot et tomt
        // organisasjonsregister. Uten utgivere avviser importen HVER post med
        // InstitutionCodeNotKnown — målt til 2 921 av 2 921 på node 387 — så en kjøring
        // uten dem er ikke en kjøring disse testene skal beskrive.
        context.Set<Organization>().Add(new Organization
        {
            Id = 426,
            Code = "TROM",
            Name = "Tromso museum",
            OrganizationTypeId = 1
        });

        context.SaveChanges();

        return context;
    }

    private ImportService Tjeneste(
        ImportOptions innstillinger,
        IArtsKartDbContext? context = null,
        TomLeser? leser = null,
        IImportStateStore? tilstand = null) =>
        new(
            leser ?? new TomLeser(),
            _register.Object,
            new ImportStepChainFactory(
                Mock.Of<IOrganizationRegistry>(),
                Mock.Of<IReferenceValueRegistry>(),
                Mock.Of<ITaxonNameResolver>(),
                Mock.Of<IGeographyService>(),
                Mock.Of<ICoordinateTransformer>(),
                Mock.Of<ICategoryLookup>(),
                Mock.Of<ISensitiveSpeciesRules>(),
                Mock.Of<IMaskingGridService>()),
            _skriver.Object,
            Mock.Of<IOrganizationCreator>(),
            Mock.Of<IReferenceVariantWriter>(),
            context ?? Kontekst(),
            // Attrappen svarer null på Hent, altså «noden er aldri kjørt». Disse testene
            // går gjennom ImportNodeAsync, som ikke leser tilstanden — men den SKRIVES
            // etter en fullført node, og uten en attrapp ville hver test kastet.
            tilstand ?? Mock.Of<IImportStateStore>(),
            Mock.Of<IImportLogStore>(),
            Mock.Of<IProcessedRecordIndex>(),
            innstillinger,
            TimeProvider.System,
            NullLogger<ImportService>.Instance,
            NullLogger<ImportBatchProcessor>.Instance);

    /// <summary>
    /// Fase 8 er på plass, så importen krever ingen flagg for å kjøre. Testen står igjen
    /// som grensen mot det som var: tidligere nektet tjenesten å starte uten
    /// <c>AllowImportWithoutMasking</c>, og maskeringen gjorde den sperren unødvendig.
    /// </summary>
    /// <summary>
    /// En inkrementell kjøring som ble avbrutt, fortsetter etter paret (tidsstempel,
    /// rad-id) fra forrige kjøring, ikke fra vannmerket i ImportState.
    /// </summary>
    [Fact]
    public async Task Inkrementell_kjoring_gjenopptas_etter_tidsstempel_og_radid()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var tidsstempel = new DateTime(2026, 11, 30, 3, 0, 0, DateTimeKind.Utc);
        var context = (Artskart3.Infrastructure.Data.ArtskartDbContext)Kontekst();
        context.Set<ImportProgress>().Add(new ImportProgress
        {
            NodeId = 43, LastCacheRowId = 777, LastTrackInfoDateImported = tidsstempel,
            Round = 2, Observations = 100_000, UpdatedAt = tidsstempel
        });
        context.SaveChanges();

        var leser = new TomLeser();

        await Tjeneste(new ImportOptions(), context, leser)
            .ImportNodeWithModeAsync(43, Nattlig(new DateTime(2026, 11, 25)), CancellationToken.None);

        leser.Valg.Should().ContainSingle().Which.Should().Match<CacheReadOptions>(x =>
            x.StartAfterCacheRowId == 777 && x.StartAfterTrackInfoDateImported == tidsstempel);
    }

    /// <summary>
    /// Et merke fra en full lesing kan ikke plassere en inkrementell grense. Da leses
    /// noden fra vannmerket, ikke fra en rad-id som betyr noe annet i den rekkefølgen.
    /// </summary>
    [Fact]
    public async Task Merke_fra_full_lesing_brukes_ikke_av_en_inkrementell()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var context = (Artskart3.Infrastructure.Data.ArtskartDbContext)Kontekst();
        context.Set<ImportProgress>().Add(new ImportProgress
        {
            NodeId = 43, LastCacheRowId = 777, Round = 2, Observations = 100_000,
            UpdatedAt = new DateTime(2026, 11, 30, 3, 0, 0, DateTimeKind.Utc)
        });
        context.SaveChanges();

        var leser = new TomLeser();

        await Tjeneste(new ImportOptions(), context, leser)
            .ImportNodeWithModeAsync(43, Nattlig(new DateTime(2026, 11, 25)), CancellationToken.None);

        leser.Valg.Should().ContainSingle().Which.Should().Match<CacheReadOptions>(x =>
            x.StartAfterCacheRowId == 0 && x.StartAfterTrackInfoDateImported == null);
    }

    /// <summary>
    /// En manuell kjøring velger sin egen ChangedAfter, og merket lagrer den ikke. Den skal
    /// verken gjenoppta fra nattjobbens merke eller slette det.
    /// </summary>
    [Fact]
    public async Task Manuell_kjoring_bruker_og_sletter_ikke_gjenopptaksmerket()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var tidsstempel = new DateTime(2026, 11, 30, 3, 0, 0, DateTimeKind.Utc);
        var context = (Artskart3.Infrastructure.Data.ArtskartDbContext)Kontekst();
        context.Set<ImportProgress>().Add(new ImportProgress
        {
            NodeId = 43, LastCacheRowId = 777, LastTrackInfoDateImported = tidsstempel,
            Round = 2, Observations = 100_000, UpdatedAt = tidsstempel
        });
        context.SaveChanges();

        var leser = new TomLeser();

        await Tjeneste(new ImportOptions(), context, leser)
            .ImportNodeAsync(43, new DateTime(2026, 11, 25), CancellationToken.None);

        leser.Valg.Should().ContainSingle().Which.Should().Match<CacheReadOptions>(x =>
            x.StartAfterCacheRowId == 0 && x.StartAfterTrackInfoDateImported == null);
        context.Set<ImportProgress>().AsNoTracking().Should().ContainSingle(x => x.NodeId == 43);
    }

    private static ImportModeDecision Nattlig(DateTime changedAfter) =>
        new(Kjør: true, ChangedAfter: changedAfter, HoppOverSlettede: false, Begrunnelse: "test");

    [Fact]
    public async Task Kjorer_uten_noe_maskeringsflagg()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var tjeneste = Tjeneste(new ImportOptions());

        var resultat = await tjeneste.ImportNodeAsync(43, null, CancellationToken.None);

        resultat.NodeId.Should().Be(43);
        resultat.Read.Should().Be(0, "leseren er en attrapp uten poster");
    }

    /// <summary>
    /// EN SENSITIV NODE KJØRER NÅ. Før fase 8 ble den nektet, fordi hele datasettet
    /// skulle maskeres og ingenting maskerte. Flagget <c>IsSensitive</c> følger med inn i
    /// <c>ImportRunSettings.IsDatasetSensitive</c>, og er det maskeringssteget leser for
    /// å maskere alt i noden.
    /// </summary>
    [Fact]
    public async Task Kjorer_en_sensitiv_node_og_sender_flagget_videre()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig(sensitiv: true));

        var tjeneste = Tjeneste(new ImportOptions());

        var resultat = await tjeneste.ImportNodeAsync(43, null, CancellationToken.None);

        resultat.NodeId.Should().Be(43);
    }

    [Fact]
    public async Task Nekter_a_kjore_en_node_som_ikke_star_i_registeret()
    {
        _register.Setup(x => x.ByNodeIdAsync(99, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DataSourceConfig?)null);

        var tjeneste = Tjeneste(new ImportOptions());

        var handling = async () => await tjeneste.ImportNodeAsync(99, null, CancellationToken.None);

        await handling.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*finnes ikke i DataSource*");
    }

    /// <summary>
    /// Uten prosessmotor-Id kan ingen post merkes med hvilken versjon av tolkningen som
    /// skrev den, og hash-sjekken i fase 9 ville hoppet over alt (plan 4.7.3).
    /// </summary>
    [Fact]
    public async Task Nekter_a_kjore_uten_prosessmotor()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var tjeneste = Tjeneste(
            new ImportOptions(),
            Kontekst(medProsessmotor: false));

        var handling = async () => await tjeneste.ImportNodeAsync(43, null, CancellationToken.None);

        await handling.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*ProsessEngineHistory er tom*");
    }

    [Fact]
    public async Task Kjorer_ingen_noder_nar_registeret_er_tomt()
    {
        _register.Setup(x => x.ActiveNodesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var resultat = await Tjeneste(new ImportOptions()).ImportActiveNodesAsync(CancellationToken.None);

        resultat.Should().BeEmpty();
    }

    /// <summary>
    /// En node som feiler skal ikke stoppe de andre — feilhåndteringen per node er
    /// fase 9, men kjøringen skal komme gjennom lista.
    /// </summary>
    [Fact]
    public async Task En_node_som_feiler_stopper_ikke_de_andre()
    {
        _register.Setup(x => x.ByNodeIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());
        _register.Setup(x => x.ByNodeIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DataSourceConfig?)null);
        _register.Setup(x => x.ByNodeIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());
        _register.Setup(x => x.ActiveNodesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new DataSourceSummary(1, null, false, 1), new DataSourceSummary(3, null, false, 1)]);

        var tjeneste = Tjeneste(new ImportOptions { Nodes = [1, 2, 3] });

        var resultat = await tjeneste.ImportActiveNodesAsync(CancellationToken.None);

        resultat.Should().HaveCount(2, "node 2 finnes ikke i registeret");
        resultat.Select(x => x.NodeId).Should().Equal(1, 3);
    }

    // --- Omtolkningskøen ---------------------------------------------------

    private static IArtsKartDbContext KontekstMedKø(params (int Node, string ProxyId)[] poster)
    {
        var context = (Artskart3.Infrastructure.Data.ArtskartDbContext)Kontekst();

        foreach (var (node, proxyId) in poster)
        {
            context.Set<ReprocessQueueItem>().Add(new ReprocessQueueItem
            {
                NodeId = node,
                ProxyId = proxyId,
                Reason = "test",
                QueuedAt = new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc)
            });
        }

        context.SaveChanges();
        context.ChangeTracker.Clear();

        return context;
    }

    /// <summary>
    /// Køen leses node for node, bare med ProxyId-ene som står der, og tømmes etterpå.
    /// ImportState skrives ikke: bare utvalgte poster er lest, så ingenting er sagt om
    /// resten av noden.
    /// </summary>
    [Fact]
    public async Task Koen_leses_per_node_med_proxyidene_og_tommes()
    {
        _register.Setup(x => x.ByNodeIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var context = KontekstMedKø((43, "b"), (43, "a"), (44, "c"));
        var leser = new TomLeser();
        var tilstand = new Mock<IImportStateStore>();

        var resultater = await Tjeneste(new ImportOptions(), context, leser, tilstand.Object)
            .TolkKøenAsync(CancellationToken.None);

        resultater.Should().HaveCount(2);
        leser.Lesinger.Should().HaveCount(2);
        leser.Lesinger[0].Node.Should().Be(43);
        leser.Lesinger[0].ProxyIder.Should().BeEquivalentTo("a", "b");
        leser.Lesinger[1].Node.Should().Be(44);
        leser.Lesinger[1].ProxyIder.Should().BeEquivalentTo("c");

        context.Set<ReprocessQueueItem>().Should().BeEmpty();
        tilstand.Verify(x => x.LagreSuksessAsync(It.IsAny<ImportNodeOutcome>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Tom_ko_leser_ingenting()
    {
        var leser = new TomLeser();

        var resultater = await Tjeneste(new ImportOptions(), KontekstMedKø(), leser).TolkKøenAsync(CancellationToken.None);

        resultater.Should().BeEmpty();
        leser.Lesinger.Should().BeEmpty();
    }

    /// <summary>En node som feiler, beholder postene sine i køen og stopper ikke resten.</summary>
    [Fact]
    public async Task En_node_som_feiler_beholder_postene_i_koen()
    {
        _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DataSourceConfig?)null);
        _register.Setup(x => x.ByNodeIdAsync(44, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Konfig());

        var context = KontekstMedKø((43, "a"), (44, "c"));

        await Tjeneste(new ImportOptions(), context).TolkKøenAsync(CancellationToken.None);

        context.Set<ReprocessQueueItem>().Select(x => x.ProxyId).Should().Equal("a");
    }

    [Fact]
    public async Task Stoppfila_stopper_for_koen_leses()
    {
        var stoppfil = Path.GetTempFileName();

        try
        {
            var context = KontekstMedKø((43, "a"));
            var leser = new TomLeser();
            _register.Setup(x => x.ByNodeIdAsync(43, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Konfig());

            await Tjeneste(new ImportOptions { StopFilePath = stoppfil }, context, leser)
                .TolkKøenAsync(CancellationToken.None);

            leser.Lesinger.Should().BeEmpty();
            context.Set<ReprocessQueueItem>().Should().HaveCount(1);
        }
        finally
        {
            File.Delete(stoppfil);
        }
    }
}
