using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Artskart3.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Artskart3.Infrastructure.Persistence.Repositories;

public sealed partial class ObservationDetailsRepository(
    IArtsKartDbContext context,
    ILogger<ObservationDetailsRepository> logger) : IObservationDetailsRepository
{
    public async Task<ObservationDetailDto?> GetAsync(int id, CancellationToken cancellationToken)
    {
        // Only public Observation/Location data; never join SensitiveObservationData.
        var observation = context.Set<Observation>().AsNoTracking().Where(o => o.Id == id && !o.IsDeleted);
        var row = await observation.Select(o => new
        {
            Detail = new ObservationDetailDto
            {
                Id = o.Id,
                PopularName = o.Taxon.PreferredPopularName,
                ScientificName = o.Taxon.ValidScientificName != null
                    ? o.Taxon.ValidScientificName.Replace("<i>", "").Replace("</i>", "") : null,
                Author = o.Taxon.ValidScientificNameAuthorship,
                // Imported legacy taxon keys are public Artsdatabanken IDs until ExternalTaxonId is populated.
                ExternalTaxonId = o.Taxon.ExternalTaxonId > 0 ? o.Taxon.ExternalTaxonId : o.TaxonId,
                CategoryId = o.CategoryId,
                CategoryCode = o.Category != null ? o.Category.Code : null,
                CategoryTypeId = o.Category != null ? o.Category.CategoryTypeId : null,
                Collected = o.DateTimeCollected,
                Collector = o.ObservationDetail != null ? o.ObservationDetail.Collector : null,
                IdentifiedYear = o.DatetimeIdentified != null ? o.DatetimeIdentified.Value.Year : null,
                BasisOfRecord = o.BasisOfRecord.Name,
                Behaviors = o.Behaviors.Where(b => !b.IsDeleted).OrderBy(b => b.Id).Select(b => b.Name).ToList(),
                Quality = o.ObservationQualityTypeId,
                Tags = o.Tags.Where(t => !t.IsDeleted).OrderBy(t => t.Id).Select(t => t.Name).ToList(),
                HasErrors = o.HasErrors,
                LocationId = o.LocationId,
                Locality = o.Location != null ? o.Location.Locality : null,
                Counties = o.Location != null
                    ? o.Location.Areas.Where(a => !a.IsDeleted && a.IsCurrent && a.AreaTypeId == 2)
                        .OrderBy(a => a.Name).Select(a => a.Name).ToList() : new List<string>(),
                Municipalities = o.Location != null
                    ? o.Location.Areas.Where(a => !a.IsDeleted && a.IsCurrent && a.AreaTypeId == 1)
                        .OrderBy(a => a.Name).Select(a => a.Name).ToList() : new List<string>(),
                Point = new ObservationPointDto(o.Latitude, o.Longitude, o.East, o.North),
                CoordinatePrecision = o.CoordinatePrecisionInMeters,
                Institution = context.Set<Organization>().Where(org => org.Id == o.InstitutionOrgId && !org.IsDeleted)
                    .Select(org => org.Name).FirstOrDefault(),
                Dataset = context.Set<Organization>().Where(org => org.Id == o.DatasetOrgId && !org.IsDeleted)
                    .Select(org => org.Name).FirstOrDefault(),
                CatalogNumber = o.CatalogNumber,
                OccurrenceId = o.OccurrenceId,
                OriginalUrl = OriginalObservationUrl.FromAssociatedReferences(o.ObservationDetail != null ? o.ObservationDetail.AssociatedReferences : null),
            },
            Source = o.ObservationDetail != null
                ? new ObservationDetailSource(o.ObservationDetail.IdentifiedBy, o.ObservationDetail.IndividualCount,
                    o.ObservationDetail.Notes, o.ObservationDetail.Habitat, o.ObservationDetail.DynamicProperties)
                : new ObservationDetailSource(null, null, null, null, null),
            Areas = o.Location != null
                ? o.Location.Areas.Where(a => !a.IsDeleted && a.IsCurrent && a.AreaTypeId <= 3)
                    .OrderBy(a => a.Name).Select(a => new { a.AreaTypeId, a.Name }).ToList()
                : null,
        }).AsSplitQuery().SingleOrDefaultAsync(cancellationToken);
        if (row is null) return null;

        var detail = row.Detail;
        var areas = row.Areas ?? [];
        detail.Municipalities = areas.Where(a => a.AreaTypeId == 1).Select(a => a.Name).ToList();
        detail.Counties = areas.Where(a => a.AreaTypeId == 2).Select(a => a.Name).ToList();
        // Maskerte funn har lokaliteten til det maskerte punktet, så verneområdet der er ikke nødvendigvis funnets.
        var sensitive = detail.Tags.Contains("Sensitive");
        detail.ProtectedAreas = sensitive ? [] : areas.Where(a => a.AreaTypeId == 3).Select(a => a.Name).ToList();
        ObservationDetailText.Apply(detail, row.Source, sensitive);

        detail.Projects = await (
            from project in context.Set<ObservationProject>().AsNoTracking()
            join organization in context.Set<Organization>().AsNoTracking() on project.ProjectOrgId equals organization.Id
            where project.ObservationId == id && !organization.IsDeleted
            orderby organization.Name, organization.Id
            select organization.Name).ToListAsync(cancellationToken);

        detail.Images = await context.Set<MediaFile>().AsNoTracking()
            .Where(m => m.ObservationId == id)
            .Where(MediaFileQueries.IsViewableImage)
            .OrderBy(m => m.Id)
            .Select(m => new ObservationMediaDto
            {
                Id = m.Id, Origin = m.Origin, MimeType = m.MediaFileType.MimeType!,
                HasStoredImage = m.Image != null && m.Image.Length > 0,
                Description = m.Description, RightsHolder = m.RightsHolder, License = m.License,
            }).ToListAsync(cancellationToken);

        var assessmentContext = await observation.Select(o => new
        {
            o.TaxonId,
            Svalbard = o.Location != null && o.Location.Areas.Any(a =>
                !a.IsDeleted &&
                a.IsCurrent &&
                (a.AreaTypeId == (int)Core.Domain.Enums.AreaType.SvalbardBjørnøyaAndJanMayen ||
                 (a.AreaTypeId == (int)Core.Domain.Enums.AreaType.County && a.Fid == "21"))),
        }).SingleAsync(cancellationToken);

        if (detail.CategoryCode is not null)
        {
            var properties = await context.Set<TaxonProperty>().AsNoTracking()
                .Where(p => p.TaxonId == assessmentContext.TaxonId && !p.IsDeleted && p.Tag == detail.CategoryCode &&
                    (p.Context == "N" || (assessmentContext.Svalbard && p.Context == "S")))
                .Select(p => new { p.Context, p.Prefix, p.Url }).ToListAsync(cancellationToken);
            var regional = assessmentContext.Svalbard && properties.Any(p => p.Context == "S")
                ? properties.Where(p => p.Context == "S") : properties.Where(p => p.Context == "N");
            var dated = regional.Select(p => new { p.Url, Year = EditionYear().Match(p.Prefix).Value })
                .Where(p => p.Year.Length > 0).ToList();
            var latest = dated.OrderByDescending(p => p.Year, StringComparer.Ordinal).FirstOrDefault()?.Year;
            var urls = dated.Where(p => p.Year == latest).Select(p => p.Url).Distinct().ToList();
            if (urls.Count == 1) detail.AssessmentUrl = urls[0];
            else if (properties.Count > 0)
                logger.LogWarning("No unambiguous assessment edition for observation {ObservationId}", id);
        }

        var assessmentRows = await context.Set<TaxonAssessment>().AsNoTracking()
            .Where(a =>
                !a.IsDeleted &&
                a.IsEffective &&
                a.TaxonId == assessmentContext.TaxonId &&
                (a.Area == "N" || (assessmentContext.Svalbard && a.Area == "S")))
            .Select(a => new
            {
                a.Area,
                Assessment = new ObservationAssessmentDto
                {
                    CategoryId = a.CategoryId,
                    CategoryCode = a.Category.Code,
                    CategoryTypeId = a.CategoryTypeId,
                    AssessmentUrl = a.AssessmentUrl
                }
            })
            .ToListAsync(cancellationToken);
        var assessments = assessmentRows
            .GroupBy(row => row.Assessment.CategoryTypeId)
            .Select(group => assessmentContext.Svalbard && group.Any(row => row.Area == "S")
                ? group.First(row => row.Area == "S").Assessment
                : group.First(row => row.Area == "N").Assessment)
            .ToList();

        if (detail.CategoryId is not int categoryId)
            return ApplyAssessments(detail, assessments);

        var existing = assessments.FirstOrDefault(a => a.CategoryId == categoryId);
        if (existing is null)
        {
            assessments.Insert(0, new ObservationAssessmentDto
            {
                CategoryId = categoryId,
                CategoryCode = detail.CategoryCode!,
                CategoryTypeId = detail.CategoryTypeId!.Value,
                AssessmentUrl = detail.AssessmentUrl
            });
        }

        return ApplyAssessments(detail, assessments);
    }

    private static ObservationDetailDto ApplyAssessments(
        ObservationDetailDto detail,
        IReadOnlyList<ObservationAssessmentDto> assessments)
    {
        detail.Assessments.AddRange(assessments);
        return detail;
    }

    public Task<ObservationMapLocation?> GetMapLocationAsync(int id, CancellationToken cancellationToken) =>
        // Samme offentlige data som GetAsync; aldri SensitiveObservationData.
        context.Set<Observation>().AsNoTracking()
            .Where(o => o.Id == id && !o.IsDeleted)
            .Select(o => new ObservationMapLocation(
                new ObservationPointDto(o.Latitude, o.Longitude, o.East, o.North),
                o.CoordinatePrecisionInMeters,
                o.Location != null ? o.Location.GeometryTypeId : null,
                o.Location != null ? o.Location.Geometry : null,
                o.Location != null ? o.Location.LookupId : null,
                (RegistrationStatus)o.RegistrationStatusId))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Slår opp intern ID for eksterne lenker, som bare kjenner det de kaller occurrenceId.
    /// For noen kilder er det vår ProxyId: NINA har nina/skandobs/&lt;guid&gt; i ProxyId og bare
    /// GUID-en i OccurrenceId. Derfor prøves OccurrenceId først og ProxyId etterpå, begge
    /// som seek på egen indeks.
    ///
    /// Ingen av kolonnene er garantert unike, så ved flere treff velges laveste ID, slik at
    /// samme lenke alltid åpner samme observasjon.
    /// </summary>
    public async Task<int?> FindIdByOccurrenceIdAsync(string occurrenceId, CancellationToken cancellationToken)
    {
        // Lengre verdier kan ikke finnes i kolonnene, begge nvarchar(255).
        if (occurrenceId.Length > 255) return null;

        return await FindLowestLiveIdAsync(o => o.OccurrenceId == occurrenceId, cancellationToken)
            ?? await FindLowestLiveIdAsync(o => o.ProxyId == occurrenceId, cancellationToken);
    }

    private Task<int?> FindLowestLiveIdAsync(Expression<Func<Observation, bool>> match, CancellationToken cancellationToken) =>
        context.Set<Observation>().AsNoTracking()
            .Where(match)
            .Where(o => !o.IsDeleted)
            .OrderBy(o => o.Id)
            .Select(o => (int?)o.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<ObservationImageFile?> GetImageAsync(int observationId, int mediaId, CancellationToken cancellationToken)
    {
        var image = await context.Set<MediaFile>().AsNoTracking()
            .Where(m => m.Id == mediaId && m.ObservationId == observationId &&
                m.Observation != null && !m.Observation.IsDeleted)
            .Where(MediaFileQueries.IsViewableImage)
            .Select(m => new { m.Image, m.MediaFileType.MimeType }).SingleOrDefaultAsync(cancellationToken);
        return image?.Image is { Length: > 0 } bytes
            ? new ObservationImageFile(bytes, image.MimeType!) : null;
    }

    [GeneratedRegex(@"(?:19|20)\d{2}")]
    private static partial Regex EditionYear();
}
