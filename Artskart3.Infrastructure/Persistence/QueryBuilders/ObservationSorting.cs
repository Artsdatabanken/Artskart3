using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using AreaType = Artskart3.Core.Domain.Enums.AreaType;

namespace Artskart3.Infrastructure.Persistence.QueryBuilders;

/// <summary>
/// Sorteringen av listevisningen på andre kolonner enn dato. Ingen indeks har disse
/// kolonnene i rekkefølge, så alle treffene må leses før de kan sorteres.
/// </summary>
public static class ObservationSorting
{
    /// <summary>
    /// ID-ene til funnene, sortert på kolonnen og deretter med nyeste funn først. Høyst
    /// <paramref name="maxCount"/> funn leses. Er det flere, er det tilfeldig hvilke.
    /// Et funn på grensen mellom to kommuner eller fylker er med én gang for hver.
    /// </summary>
    public static IQueryable<int> SortedIds(
        IArtsKartDbContext context, IQueryable<Observation> observations, ObservationSortDto sort, int maxCount)
    {
        observations = observations.Take(maxCount);

        var sorted = sort.Column switch
        {
            ObservationSortColumn.RegistrationStatus or ObservationSortColumn.Category or ObservationSortColumn.BasisOfRecord
                or ObservationSortColumn.Behavior => ByNumber(InValueOrder(Numbers(observations, sort.Column), sort), sort),
            ObservationSortColumn.CoordinatePrecision => ByNumber(Numbers(observations, sort.Column), sort),
            ObservationSortColumn.IndividualCount => ByNumberThenText(IndividualCounts(observations), sort),
            _ => ByText(Texts(context, observations, sort.Column), sort),
        };

        return sorted
            .ThenByDescending(r => r.Date)
            .ThenByDescending(r => r.ObservationId)
            .Select(r => r.ObservationId);
    }

    private static IOrderedQueryable<SortRow> ByNumber(IQueryable<SortRow> rows, ObservationSortDto sort)
    {
        var blankLast = rows.OrderBy(r => r.Number == null);
        return sort.Descending ? blankLast.ThenByDescending(r => r.Number) : blankLast.ThenBy(r => r.Number);
    }

    private static IOrderedQueryable<SortRow> ByText(IQueryable<SortRow> rows, ObservationSortDto sort)
    {
        var blankLast = rows.OrderBy(r => r.Text == null || r.Text == "");
        return sort.Descending ? blankLast.ThenByDescending(r => r.Text) : blankLast.ThenBy(r => r.Text);
    }

    private static IOrderedQueryable<SortRow> ByNumberThenText(IQueryable<SortRow> rows, ObservationSortDto sort)
    {
        var blankLast = rows.OrderBy(r => r.Text == null || r.Text == "").ThenBy(r => r.Number == null);
        return sort.Descending
            ? blankLast.ThenByDescending(r => r.Number).ThenByDescending(r => r.Text)
            : blankLast.ThenBy(r => r.Number).ThenBy(r => r.Text);
    }

    private static IQueryable<SortRow> Numbers(IQueryable<Observation> observations, ObservationSortColumn column) => column switch
    {
        ObservationSortColumn.RegistrationStatus => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Number = o.RegistrationStatusId }),
        ObservationSortColumn.Category => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Number = o.CategoryId }),
        ObservationSortColumn.BasisOfRecord => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Number = o.BasisOfRecordId }),
        ObservationSortColumn.Behavior => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Number = o.BehaviorId }),
        ObservationSortColumn.CoordinatePrecision => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Number = o.CoordinatePrecisionInMeters }),
        _ => throw UnknownColumn(column),
    };

    /// <summary>Bytter ID-ene med plassen de har i rekkefølgen fra klienten.</summary>
    private static IQueryable<SortRow> InValueOrder(IQueryable<SortRow> rows, ObservationSortDto sort)
    {
        // Plassen i denne teksten er rekkefølgen, og databasen finner den med CHARINDEX.
        var order = $",{string.Join(',', sort.ValueOrder ?? [])},";

        return rows.Select(r => new SortRow
        {
            ObservationId = r.ObservationId, Date = r.Date,
            Number = order.Contains("," + r.Number!.Value.ToString() + ",")
                ? order.IndexOf("," + r.Number!.Value.ToString() + ",")
                : null,
        });
    }

    /// <summary>
    /// Antallet er fritekst («3», «12 ex», «noen»). Flere sifre først i teksten er et større
    /// tall, og med like mange sifre gir teksten samme rekkefølge som tallet.
    /// </summary>
    private static IQueryable<SortRow> IndividualCounts(IQueryable<Observation> observations) =>
        observations.Select(o => new SortRow
        {
            ObservationId = o.Id, Date = o.DateTimeCollected, Text = o.ObservationDetail!.IndividualCount,
            Number = EF.Functions.Like(o.ObservationDetail!.IndividualCount!, "[0-9]%")
                ? (int?)EF.Functions.PatIndex("%[^0-9]%", o.ObservationDetail!.IndividualCount + ".")
                : null,
        });

    private static IQueryable<SortRow> Texts(
        IArtsKartDbContext context, IQueryable<Observation> observations, ObservationSortColumn column) => column switch
    {
        ObservationSortColumn.PopularName => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Text = o.Taxon.PreferredPopularName }),
        ObservationSortColumn.ScientificName => observations.Select(o => new SortRow
        {
            ObservationId = o.Id, Date = o.DateTimeCollected,
            Text = o.Taxon.ValidScientificName!.Replace("<i>", "").Replace("</i>", ""),
        }),
        ObservationSortColumn.Author => observations.Select(o => new SortRow
        {
            ObservationId = o.Id, Date = o.DateTimeCollected,
            // «(Linnaeus, 1758)» skal stå sammen med «Linnaeus, 1758».
            Text = o.Taxon.ValidScientificNameAuthorship!.Replace("(", ""),
        }),
        ObservationSortColumn.Locality => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Text = o.Location!.Locality }),
        ObservationSortColumn.Collector => observations.Select(o => new SortRow
            { ObservationId = o.Id, Date = o.DateTimeCollected, Text = o.ObservationDetail!.Collector }),
        ObservationSortColumn.TaxonGroup => observations.LeftJoin(
            context.Set<TaxonGroup>(), o => o.TaxonGroupId, g => g.Id,
            (o, g) => new SortRow { ObservationId = o.Id, Date = o.DateTimeCollected, Text = g!.Name }),
        ObservationSortColumn.Institution => observations.LeftJoin(
            context.Set<Organization>(), o => o.InstitutionOrgId, org => org.Id,
            (o, org) => new SortRow { ObservationId = o.Id, Date = o.DateTimeCollected, Text = org!.Name }),
        ObservationSortColumn.Dataset => observations.LeftJoin(
            context.Set<Organization>().Where(org => !org.IsDeleted), o => o.DatasetOrgId, org => org.Id,
            (o, org) => new SortRow { ObservationId = o.Id, Date = o.DateTimeCollected, Text = org!.Name }),
        ObservationSortColumn.Municipality => AreaNames(context, observations, AreaType.Municipality),
        ObservationSortColumn.County => AreaNames(context, observations, AreaType.County),
        _ => throw UnknownColumn(column),
    };

    private static IQueryable<SortRow> AreaNames(
        IArtsKartDbContext context, IQueryable<Observation> observations, AreaType areaType)
    {
        var areaTypeId = (int)areaType;
        var names =
            from idx in context.Set<ObservationEntityIndex>()
            join area in context.Set<Area>() on idx.EntityId.ToString() equals area.Fid
            where idx.EntityTypeId == areaTypeId && area.AreaTypeId == areaTypeId && area.IsCurrent
            select new { idx.ObservationId, area.Name };

        return observations.LeftJoin(
            names, o => o.Id, n => n.ObservationId,
            (o, n) => new SortRow { ObservationId = o.Id, Date = o.DateTimeCollected, Text = n!.Name });
    }

    private static ArgumentOutOfRangeException UnknownColumn(ObservationSortColumn column) =>
        new(nameof(column), column, "Kolonnen sorteres ikke her.");

    private sealed class SortRow
    {
        public int ObservationId { get; init; }

        public DateTime? Date { get; init; }

        public int? Number { get; init; }

        public string? Text { get; init; }
    }
}
