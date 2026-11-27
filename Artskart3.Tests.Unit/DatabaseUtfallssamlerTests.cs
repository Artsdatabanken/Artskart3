extern alias workers;

using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using DatabaseUtfallssamler = workers::Artskart3.Workers.Import.DatabaseUtfallssamler;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Avvisningsloggen. Den finnes fordi en avvist post som ingen kan slå opp er stille
/// datatap, så testene her handler om at raden blir gjenfinnbar — ikke om tellinger.
/// </summary>
public class DatabaseUtfallssamlerTests
{
    private static readonly DateTime Naa = new(2026, 11, 27, 2, 0, 0, DateTimeKind.Utc);

    private static IArtsKartDbContext Kontekst() =>
        new Artskart3.Infrastructure.Data.ArtskartDbContext(
            new DbContextOptionsBuilder<Artskart3.Infrastructure.Data.ArtskartDbContext>()
                .UseInMemoryDatabase($"utfall-{Guid.NewGuid()}")
                .Options);

    private static DatabaseUtfallssamler Samler(IArtsKartDbContext context, int nodeId = 43) =>
        new(context, nodeId, new FastKlokke(Naa), NullLogger.Instance);

    private sealed class FastKlokke(DateTime naa) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(naa, TimeSpan.Zero);
    }

    private static CacheReadItem Post(string proxyId = "urn:catalog:o:f:1") =>
        CacheReadItem.Ok(1, proxyId, new CacheRecord
        {
            NodeDatabaseID = 43,
            InstitutionCode = "O",
            CollectionCode = "F",
            CatalogNumber = "1"
        });

    private static ImportRecordOutcome Avvist(params ImportRecordResult[] feil)
    {
        var utfall = new ImportRecordOutcome
        {
            Status = ImportRecordStatus.Rejected,
            Observation = new ImportedObservation { ProxyId = "urn:catalog:o:f:1" }
        };

        utfall.Errors.AddRange(feil);

        return utfall;
    }

    [Fact]
    public async Task Lagrer_avvisningen_med_grunnen()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(Post(), Avvist(ImportRecordResult.Rejected(
            RecordValidationCode.NoTaxonomicMatch,
            RecordNotificationCode.NotAbleToMatchTaxonomy,
            "fant ikke Puccinia")));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().Include(x => x.ProcessRecordResults).SingleAsync();

        rad.SourceDataId.Should().Be(43);
        rad.RecordId.Should().Be("urn:catalog:o:f:1");
        rad.TentativId.Should().Be("urn:catalog:o:f:1");
        rad.InstitutionCode.Should().Be("O");
        rad.CollectionCode.Should().Be("F");

        var grunn = rad.ProcessRecordResults.Should().ContainSingle().Subject;
        grunn.ValidationCode.Should().Be((int)RecordValidationCode.NoTaxonomicMatch);
        grunn.NotificationCode.Should().Be((int)RecordNotificationCode.NotAbleToMatchTaxonomy);
        grunn.ErrorContext.Should().Be("fant ikke Puccinia");
    }

    /// <summary>
    /// ÉN RAD PER GRUNN. Den parallelle fasen lar alle steg kjøre ferdig før posten
    /// avvises, så en post kan ha flere grunner — og da er det nettopp kombinasjonen
    /// man vil se.
    /// </summary>
    [Fact]
    public async Task Lagrer_alle_grunnene_naar_flere_steg_avviste()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(Post(), Avvist(
            ImportRecordResult.Rejected(RecordValidationCode.CoordinateOutOfBounds,
                RecordNotificationCode.NoHitOnRequiredAreadatasets, "utenfor"),
            ImportRecordResult.Rejected(RecordValidationCode.NoTaxonomicMatch,
                RecordNotificationCode.NotAbleToMatchTaxonomy, "ukjent navn")));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().Include(x => x.ProcessRecordResults).SingleAsync();

        rad.ProcessRecordResults.Select(x => x.ValidationCode).Should().BeEquivalentTo(
        [
            (int)RecordValidationCode.CoordinateOutOfBounds,
            (int)RecordValidationCode.NoTaxonomicMatch
        ]);
    }

    /// <summary>
    /// ER IDENTITETEN DEN SOM FEILET, skal den ikke se ut som en gyldig nøkkel. Artskart
    /// 2 prefikser med <c>novalid:</c> for fem koder, og lista er portert uendret.
    /// </summary>
    [Theory]
    [InlineData(RecordValidationCode.CatalogNumberIsMissing)]
    [InlineData(RecordValidationCode.DuplicateId)]
    [InlineData(RecordValidationCode.InstitutionCodeMissing)]
    [InlineData(RecordValidationCode.InstitutionCodeNotKnown)]
    [InlineData(RecordValidationCode.CollectionCodeMissing)]
    public async Task Merker_identiteten_som_utroverdig(RecordValidationCode kode)
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(Post(), Avvist(
            ImportRecordResult.Rejected(kode, RecordNotificationCode.Ok, "ugyldig identitet")));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().SingleAsync();

        rad.TentativId.Should().StartWith("novalid:");
        rad.RecordId.Should().Be("urn:catalog:o:f:1", "cache-radens egen id er uendret");
    }

    /// <summary>
    /// EN AVVISNING UTEN GRUNN ER ET HULL I PORTEN. Raden skal lagres som nettopp det
    /// framfor å bli liggende uten forklaring — det var denne tilstanden som gjorde at
    /// 110 av 446 noder skrev null observasjoner uten at noen årsak sto noe sted.
    /// </summary>
    [Fact]
    public async Task Avvisning_uten_grunn_lagres_som_hull_i_porten()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(Post(), Avvist());

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().Include(x => x.ProcessRecordResults).SingleAsync();

        rad.ProcessRecordResults.Should().ContainSingle()
            .Which.ErrorContext.Should().Contain("hull i porten");
    }

    [Fact]
    public async Task Ulesbar_cache_rad_lagres_med_feilteksten()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordMalformed(CacheReadItem.Malformed(7, "urn:ugyldig", "JSON-en kunne ikke tolkes"));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().Include(x => x.ProcessRecordResults).SingleAsync();

        rad.RecordId.Should().Be("urn:ugyldig");
        rad.TentativId.Should().StartWith("novalid:", "en post vi ikke kunne tolke har ingen trygg identitet");
        rad.ProcessRecordResults.Should().ContainSingle()
            .Which.ErrorContext.Should().Be("JSON-en kunne ikke tolkes");
    }

    [Fact]
    public async Task Slettet_post_lagres_i_DeletedItem()
    {
        var context = Kontekst();
        var samler = Samler(context, nodeId: 117);

        samler.RecordDeleted(Post(), "urn:catalog:o:f:1");

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<DeletedItem>().SingleAsync();

        rad.RecordId.Should().Be("urn:catalog:o:f:1");
        rad.ReplicationId.Should().Be(117, "ReplicationId baerer nodenummeret, som i Artskart 2");
        rad.TimeStamp.Should().Be(Naa);
    }

    /// <summary>
    /// <c>FlushAsync</c> kalles én gang per publisert runde, så den må tømme det den
    /// skrev. Ellers ville runde to skrevet runde éns avvisninger på nytt.
    /// </summary>
    [Fact]
    public async Task Flush_skriver_hver_rad_bare_en_gang()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(Post("a"), Avvist(
            ImportRecordResult.Rejected(RecordValidationCode.NoTaxonomicMatch, RecordNotificationCode.Ok, "en")));
        await samler.FlushAsync(CancellationToken.None);

        samler.RecordRejected(Post("b"), Avvist(
            ImportRecordResult.Rejected(RecordValidationCode.NoTaxonomicMatch, RecordNotificationCode.Ok, "to")));
        await samler.FlushAsync(CancellationToken.None);

        (await context.Set<RejectedRecord>().CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Flush_uten_noe_aa_skrive_gjor_ingenting()
    {
        var context = Kontekst();

        await Samler(context).FlushAsync(CancellationToken.None);

        (await context.Set<RejectedRecord>().CountAsync()).Should().Be(0);
        (await context.Set<DeletedItem>().CountAsync()).Should().Be(0);
    }

    /// <summary>
    /// Kolonnene er <c>NOT NULL</c> med fast lengde, og en avvisning skal ikke kunne
    /// felle sin egen logging. <c>ErrorContext</c> tar 400 TEGN — <c>max_length</c> i
    /// <c>sys.columns</c> sier 800, men det er byte for <c>nvarchar</c>.
    ///
    /// IN-MEMORY-PROVIDEREN HÅNDHEVER IKKE LENGDER, så denne testen fanger ikke en for
    /// romslig grense av seg selv. Den er her for å feste HVOR grensen går, slik at
    /// tallet ikke kan endres uten at noen ser det.
    /// </summary>
    [Fact]
    public async Task Kutter_verdier_til_kolonnens_tegnlengde()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordRejected(
            CacheReadItem.Ok(1, new string('p', 600), new CacheRecord
            {
                NodeDatabaseID = 43,
                InstitutionCode = new string('i', 300),
                CollectionCode = new string('c', 300),
                CatalogNumber = "1"
            }),
            Avvist(ImportRecordResult.Rejected(
                RecordValidationCode.Error, RecordNotificationCode.Ok, new string('x', 2000))));

        await samler.FlushAsync(CancellationToken.None);

        var rad = await context.Set<RejectedRecord>().Include(x => x.ProcessRecordResults).SingleAsync();

        rad.RecordId.Should().HaveLength(400);
        rad.TentativId.Length.Should().BeLessThanOrEqualTo(400);
        rad.Gid.Length.Should().BeLessThanOrEqualTo(400);
        rad.InstitutionCode.Should().HaveLength(100);
        rad.CollectionCode.Should().HaveLength(200);
        rad.ProcessRecordResults.Single().ErrorContext.Should().HaveLength(400);
    }

    [Fact]
    public async Task Kutter_ogsaa_slettede_til_sin_kolonne()
    {
        var context = Kontekst();
        var samler = Samler(context);

        samler.RecordDeleted(Post(), new string('d', 600));

        await samler.FlushAsync(CancellationToken.None);

        (await context.Set<DeletedItem>().SingleAsync()).RecordId.Should().HaveLength(255);
    }
}
