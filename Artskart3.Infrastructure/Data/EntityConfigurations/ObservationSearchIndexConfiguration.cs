using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Artskart3.Infrastructure.Data.EntityConfigurations;

/// <summary>
/// Entity configuration for Observation table to optimize search queries.
/// Defines indexes on frequently filtered columns and composite indexes for common filter combinations.
/// Indexes that already exist in OnModelCreating are referenced by name so EF merges them
/// rather than creating duplicates.
/// </summary>
public class ObservationSearchIndexConfiguration : IEntityTypeConfiguration<Observation>
{
    public void Configure(EntityTypeBuilder<Observation> builder)
    {
        // Single column indexes for individual filters
        builder.HasIndex(o => o.LocationId, "IX_Observation_LocationId");
        builder.HasIndex(o => o.YearCollected, "IX_Observation_YearCollected");
        builder.HasIndex(o => o.CoordinatePrecisionInMeters, "IX_Observation_CoordinatePrecisionInMeters");
        builder.HasIndex(o => o.DateTimeCollected, "IX_Observation_DateTimeCollected");
        builder.HasIndex(o => o.DateLastModified, "IX_Observation_DateLastModified");

        // DateTimeCollected som andre nøkkel lar listevisningen lese nyeste først innenfor
        // én filterverdi, så TOP-en stopper tidlig i stedet for å sortere alle treffene.
        builder.HasIndex(o => new { o.TaxonGroupId, o.DateTimeCollected }, "IX_Observation_TaxonGroupId")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.MonthCollected, o.DateTimeCollected }, "IX_Observation_MonthCollected")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.CategoryId, o.DateTimeCollected }, "IX_Observation_CategoryId")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.BasisOfRecordId, o.DateTimeCollected }, "IX_Observation_BasisOfRecordId")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.TaxonId, o.DateTimeCollected }, "IX_Observation_TaxonId")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.InstitutionOrgId, o.DateTimeCollected }, "IX_Observation_InstitutionOrgId")
            .UseDataCompression(DataCompressionType.Page);
        builder.HasIndex(o => new { o.DatasetOrgId, o.DateTimeCollected }, "IX_Observation_DatasetOrgId")
            .UseDataCompression(DataCompressionType.Page);

        // Oppslag på en innlimt OccurrenceId, se ObservationDetailsRepository og LookupRepository.
        builder.HasIndex(o => o.OccurrenceId, "IX_Observation_OccurrenceId")
            .UseDataCompression(DataCompressionType.Page);

        // Composite indexes for common filter combinations
        builder.HasIndex(o => new { o.LocationId, o.HasErrors, o.HasAnnotations }, "IX_Observation_LocationId_HasErrors_HasAnnotations");
        builder.HasIndex(o => new { o.YearCollected, o.LocationId }, "IX_Observation_YearCollected_LocationId");
        builder.HasIndex(o => new { o.TaxonGroupId, o.LocationId }, "IX_Observation_TaxonGroupId_LocationId");
    }
}
