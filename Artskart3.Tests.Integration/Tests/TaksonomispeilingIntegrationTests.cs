extern alias workers;

using System.Runtime.CompilerServices;
using Artskart3.Core.Application.Taxonomy;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data;
using Artskart3.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using TaxonomyOptions = workers::Artskart3.Workers.Taxonomy.TaxonomyOptions;
using TaxonomyRefreshResult = workers::Artskart3.Workers.Taxonomy.TaxonomyRefreshResult;
using TaxonomyRefreshService = workers::Artskart3.Workers.Taxonomy.TaxonomyRefreshService;

namespace Artskart3.Tests.Integration.Tests;

/// <summary>
/// Hva speilingen regner som endret, og at slettede taksoner merkes. Kilden er tre
/// dokumenter bygd fra taksoner som alt står i fixture-basen:
///
/// <list type="bullet">
/// <item>et uendret takson</item>
/// <item>et takson der bare egenskapene er nye</item>
/// <item>et takson kilden har slettet</item>
/// </list>
///
/// RULLES TILBAKE. Fixture-basen deles med resten av suiten.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public sealed class TaksonomispeilingIntegrationTests
{
    private readonly DatabaseFixture _db;

    public TaksonomispeilingIntegrationTests(DatabaseFixture db) => _db = db;

    private async Task<(TaxonomyRefreshResult Resultat, int[] Ider, Taxon Slettet, int NavnPaSlettet)> Speil()
    {
        await using var tilkobling = new SqlConnection(_db.ConnectionString);
        await tilkobling.OpenAsync();
        await using var transaksjon = (SqlTransaction)await tilkobling.BeginTransactionAsync();

        var valg = new DbContextOptionsBuilder<ArtskartDbContext>()
            .UseSqlServer(tilkobling, x => x.UseNetTopologySuite())
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ArtskartDbContext(valg);
        await context.Database.UseTransactionAsync(transaksjon);

        // Tre taksoner som har navn og en forelder, så dokumentet kan bygges likt raden.
        var taksoner = await context.Taxons.AsNoTracking()
            .Where(x => !x.IsDeleted && x.ParentTaxonId != 0 && x.TaxonNames.Any())
            .OrderBy(x => x.Id)
            .Take(3)
            .ToListAsync();

        var ider = taksoner.Select(x => x.Id).ToArray();

        var navn = await context.TaxonNames.AsNoTracking()
            .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
            .ToListAsync();

        var egenskaper = await context.TaxonProperties.AsNoTracking()
            .Where(x => x.TaxonId != null && ider.Contains(x.TaxonId.Value))
            .ToListAsync();

        var dokumenter = taksoner.Select(t => Dokument(t, navn, egenskaper)).ToList();
        dokumenter[1].TaxonTags.Add(new TaxonTagDocument { Prefix = "RL2021", Context = "N", Tag = "VU", TagGroup = "Rødliste" });
        dokumenter[2].IsDeleted = true;

        var tjeneste = new TaxonomyRefreshService(
            new Kilde(dokumenter), context, new TaxonomyOptions(), NullLogger<TaxonomyRefreshService>.Instance);

        var resultat = await tjeneste.RefreshAsync(CancellationToken.None);

        var slettet = await context.Taxons.AsNoTracking().SingleAsync(x => x.Id == ider[2]);
        var navnPaSlettet = await context.TaxonNames.AsNoTracking().CountAsync(x => x.TaxonId == ider[2]);

        await transaksjon.RollbackAsync();

        return (resultat, ider, slettet, navnPaSlettet);
    }

    private static TaxonInfoDocument Dokument(Taxon t, List<TaxonName> navn, List<TaxonProperty> egenskaper) => new()
    {
        Id = t.Id,
        TaxonId = t.Id,
        CategoryValue = (TaxonomicCategory)t.TaxonRankId,
        ParentTaxonId = t.ParentTaxonId,
        ValidScientificNameId = t.ValidScientificNameId,
        ValidScientificNameFormatted = t.ValidScientificName,
        ValidScientificNameAuthorship = t.ValidScientificNameAuthorship,
        PrefferedPopularname = t.PreferredPopularName,
        TaxonGroupId = t.TaxonGroupId,
        ExistsInCountry = t.ExistsInCountry,
        ScientificNameIdHiarchy = Tall(t.ScientificNameIdHiarchy),
        TaxonIdHiarchy = Tall(t.TaxonIdHiarchy),
        ScientificNames =
        [
            .. navn.Where(x => x.TaxonId == t.Id).Select(x => new ScientificNameAlternativeDocument
            {
                ScientificNameId = x.Id,
                Accepted = x.Accepted,
                ScientificNameFormatted = x.ScientificName,
                ScientificNameAuthorship = x.ScientificNameAuthorship
            })
        ],
        TaxonTags =
        [
            .. egenskaper.Where(x => x.TaxonId == t.Id).Select(x => new TaxonTagDocument
            {
                TagGroup = x.TagGroup, Prefix = x.Prefix, Context = x.Context, Tag = x.Tag,
                Url = x.Url, ScientificName = x.ScientificName
            })
        ]
    };

    private static int[] Tall(string tekst) =>
        [.. tekst.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

    /// <summary>
    /// Vakten mot å regne alt som endret. Mappingen setter <c>UpdatedAt</c> hver gang, og
    /// talte det, ville hver kjøring sendt alle taksoner til oppdateringen av postene.
    /// </summary>
    [Fact]
    public async Task Et_uendret_takson_regnes_ikke_som_endret()
    {
        var (resultat, ider, _, _) = await Speil();

        resultat.ChangedTaxonIds.Should().NotContain(ider[0]);
    }

    [Fact]
    public async Task Nye_egenskaper_regnes_som_endret()
    {
        var (resultat, ider, _, _) = await Speil();

        resultat.ChangedTaxonIds.Should().Contain(ider[1]);
    }

    [Fact]
    public async Task Et_slettet_takson_merkes_og_navnene_blir_staende()
    {
        var (_, _, slettet, navnPaSlettet) = await Speil();

        slettet.IsDeleted.Should().BeTrue();
        slettet.DeletedAt.Should().NotBeNull();
        navnPaSlettet.Should().BeGreaterThan(0);
    }

    private sealed class Kilde(List<TaxonInfoDocument> dokumenter) : ITaxonomySource
    {
        public async IAsyncEnumerable<TaxonInfoDocument> ReadTaxaAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var dokument in dokumenter)
            {
                await Task.Yield();
                yield return dokument;
            }
        }

        public Task<IReadOnlyList<SpeciesGroupDocument>> ReadSpeciesGroupsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SpeciesGroupDocument>>([]);

        public string Describe() => "test";
    }
}
