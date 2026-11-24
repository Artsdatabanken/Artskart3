using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Entities;
using Artskart3.Infrastructure.Data.EntityConfigurations;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Data;

public partial class ArtskartDbContext : DbContext, IArtsKartDbContext
{
    public ArtskartDbContext()
    {
    }

    public ArtskartDbContext(DbContextOptions<ArtskartDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Area> Areas { get; set; }

    public virtual DbSet<AreaType> AreaTypes { get; set; }

    public virtual DbSet<BasisOfRecord> BasisOfRecords { get; set; }

    public virtual DbSet<Behavior> Behaviors { get; set; }

    public virtual DbSet<Category> Categories { get; set; }

    public virtual DbSet<CategoryType> CategoryTypes { get; set; }

    public virtual DbSet<CommandLog> CommandLogs { get; set; }

    public virtual DbSet<DataSource> DataSources { get; set; }

    public virtual DbSet<DeletedItem> DeletedItems { get; set; }

    public virtual DbSet<CsvExportJob> CsvExportJobs { get; set; }

    public virtual DbSet<AnonymousExportSession> AnonymousExportSessions { get; set; }

    public virtual DbSet<SavedFilter> SavedFilters { get; set; }

    public virtual DbSet<Fab4exclude> Fab4excludes { get; set; }

    public virtual DbSet<Filter> Filters { get; set; }

    public virtual DbSet<GeometryColumn> GeometryColumns { get; set; }

    public virtual DbSet<ImportLog> ImportLogs { get; set; }

    public virtual DbSet<ImportNotification> ImportNotifications { get; set; }

    public virtual DbSet<ImportState> ImportStates { get; set; }

    public virtual DbSet<Location> Locations { get; set; }

    public virtual DbSet<Maskeringsruter16x16km> Maskeringsruter16x16kms { get; set; }

    public virtual DbSet<Maskeringsruter4x4km> Maskeringsruter4x4kms { get; set; }

    public virtual DbSet<Maskeringsruter8x8km> Maskeringsruter8x8kms { get; set; }

    public virtual DbSet<MediaFile> MediaFiles { get; set; }

    public virtual DbSet<MigrationHistory> MigrationHistories { get; set; }

    public virtual DbSet<MapLayer> MapLayers { get; set; }

    public virtual DbSet<Observation> Observations { get; set; }

    public virtual DbSet<ObservationDetail> ObservationDetails { get; set; }

    public virtual DbSet<ObservationError> ObservationErrors { get; set; }

    public virtual DbSet<ObservationLink> ObservationLinks { get; set; }

    public virtual DbSet<ObservationQualityType> ObservationQualityTypes { get; set; }

    public virtual DbSet<Organization> Organizations { get; set; }

    public virtual DbSet<OrganizationAlias> OrganizationAliases { get; set; }


    public virtual DbSet<OrganizationType> OrganizationTypes { get; set; }

    public virtual DbSet<ImportProgress> ImportProgresses { get; set; }

    public virtual DbSet<ReprocessQueueItem> ReprocessQueue { get; set; }

    public virtual DbSet<ProcessRecordResult> ProcessRecordResults { get; set; }

    public virtual DbSet<ProcessSourceDataResult> ProcessSourceDataResults { get; set; }

    public virtual DbSet<ProsessEngineHistory> ProsessEngineHistories { get; set; }

    public virtual DbSet<RecordNotificationType> RecordNotificationTypes { get; set; }

    public virtual DbSet<RecordValidationType> RecordValidationTypes { get; set; }

    public virtual DbSet<RejectedRecord> RejectedRecords { get; set; }

    public virtual DbSet<SensitiveObservationDatum> SensitiveObservationData { get; set; }

    public virtual DbSet<SlowQueryLog> SlowQueryLogs { get; set; }

    public virtual DbSet<FilterUsage> FilterUsages { get; set; }

    public virtual DbSet<SpatialRefSy> SpatialRefSys { get; set; }

    public virtual DbSet<Tag> Tags { get; set; }

    public virtual DbSet<Taxon> Taxons { get; set; }

    public virtual DbSet<TaxonAssessment> TaxonAssessments { get; set; }

    public virtual DbSet<TaxonAssessmentSyncRun> TaxonAssessmentSyncRuns { get; set; }

    public virtual DbSet<TaxonGroup> TaxonGroups { get; set; }

    public virtual DbSet<TaxonName> TaxonNames { get; set; }

    public virtual DbSet<TaxonPopularName> TaxonPopularNames { get; set; }

    public virtual DbSet<TaxonProperty> TaxonProperties { get; set; }

    public virtual DbSet<TaxonRank> TaxonRanks { get; set; }

    public virtual DbSet<TaxonomyState> TaxonomyStates { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    // Removed OnConfiguring to use DI-based configuration from Program.cs

    /// <summary>
    /// Uttrykket for Location.GeometryTypeId. Speiler LocationGeometryType, og
    /// de to maa endres sammen — databasen har ingen kjennskap til enumen.
    /// </summary>
    /// <remarks>
    /// CAST er ikke pynt: uten den returnerer CASE-uttrykket INT, og kolonnen
    /// blir INT i databasen mens modellen sier byte. Da feiler lesingen med
    /// «Unable to cast object of type System.Int32 to type System.Byte».
    /// </remarks>
    private const string LocationGeometryTypeSql = """
        CAST(CASE [Geometry].STGeometryType()
            WHEN 'Point'              THEN 1
            WHEN 'Polygon'            THEN 2
            WHEN 'MultiPolygon'       THEN 3
            WHEN 'LineString'         THEN 4
            WHEN 'MultiLineString'    THEN 5
            WHEN 'GeometryCollection' THEN 6
            ELSE 0
        END AS TINYINT)
        """;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Area>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Area");

            entity.ToTable("Area");

            entity.HasIndex(e => new { e.AreaTypeId, e.Id, e.Fid }, "IX_AreaTypeID");

            entity.HasIndex(e => e.Fid, "IX_Fid");

            entity.HasIndex(e => new { e.AreaTypeId, e.Fid, e.IsCurrent }, "IX_Area_AreaTypeId_Fid_IsCurrent");

            entity.HasIndex(e => e.ParentFid, "IX_ParentFid");

            entity.HasIndex(e => new { e.ZoomLevel, e.IsCurrent }, "IX_Area_ZoomLevel_IsCurrent");

            entity.HasIndex(e => e.Name, "NonClusteredIndex-20180305-111522");

            entity.Property(e => e.AreaTypeId);
            entity.Property(e => e.Bbox).HasMaxLength(50);
            entity.Property(e => e.DocumentId).HasMaxLength(200);
            entity.Property(e => e.Fid).HasMaxLength(50);
            entity.Property(e => e.Centroid)
                .HasComputedColumnSql("([WktPolygon].[STCentroid]())", false)
                .HasColumnType("geometry");
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.ParentFid).HasMaxLength(50);
            entity.Property(e => e.SyncDateTime).HasColumnType("datetime");
            entity.Property(e => e.TimeStamp)
                .HasDefaultValue(new DateTime(1900, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified))
                .HasColumnType("datetime");
            entity.Property(e => e.WktPolygon).HasColumnType("geometry");

            entity.HasOne(d => d.AreaType).WithMany(p => p.Areas)
                .HasForeignKey(d => d.AreaTypeId)
                .HasConstraintName("FK_dbo.Area_dbo.AreaType_AreaTypeID");
        });

        modelBuilder.Entity<AreaType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.AreaType");

            entity.ToTable("AreaType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.CategoryName).HasMaxLength(50);
            entity.Property(e => e.Name).HasMaxLength(50);
        });

        modelBuilder.Entity<BasisOfRecord>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.BasisOfRecord");

            entity.ToTable("BasisOfRecord");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Description).HasMaxLength(30);
            entity.Property(e => e.Name).HasMaxLength(60);
            entity.Property(e => e.Variants).HasMaxLength(300);
        });

        modelBuilder.Entity<Behavior>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Behavior");

            entity.ToTable("Behavior");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Description).HasMaxLength(200);
            entity.Property(e => e.Name).HasMaxLength(60);
            entity.Property(e => e.Variants).HasMaxLength(300);
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Category");

            entity.ToTable("Category");

            entity.HasIndex(e => e.CategoryTypeId, "IX_CategoryTypeId");
            entity.HasIndex(e => new { e.CategoryTypeId, e.Code }, "UX_Category_CategoryTypeId_Code")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Code).HasMaxLength(2);
            entity.Property(e => e.Name).HasMaxLength(50);

            entity.HasOne(d => d.CategoryType).WithMany(p => p.Categories)
                .HasForeignKey(d => d.CategoryTypeId)
                .HasConstraintName("FK_dbo.Category_dbo.CategoryType_CategoryTypeId");
        });

        modelBuilder.Entity<CategoryType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.CategoryType");

            entity.ToTable("CategoryType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Name).HasMaxLength(60);
        });

        modelBuilder.Entity<CommandLog>(entity =>
        {
            entity.ToTable("CommandLog");

            entity.Property(e => e.Id).HasColumnName("ID");
            entity.Property(e => e.CommandType).HasMaxLength(60);
            entity.Property(e => e.DatabaseName).HasMaxLength(128);
            entity.Property(e => e.ExtendedInfo).HasColumnType("xml");
            entity.Property(e => e.IndexName).HasMaxLength(128);
            entity.Property(e => e.ObjectName).HasMaxLength(128);
            entity.Property(e => e.ObjectType)
                .HasMaxLength(2)
                .IsUnicode(false)
                .IsFixedLength();
            entity.Property(e => e.SchemaName).HasMaxLength(128);
            entity.Property(e => e.StatisticsName).HasMaxLength(128);
        });

        modelBuilder.Entity<DeletedItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.DeletedItem");

            entity.ToTable("DeletedItem");

            entity.HasIndex(e => e.RecordId, "Ix_RecordId");

            entity.HasIndex(e => e.TimeStamp, "Ix_TimeStamp");

            entity.HasIndex(e => e.TimeStamp, "Ix_TimeStampWithRecordId");

            entity.Property(e => e.RecordId).HasMaxLength(255);
            entity.Property(e => e.TimeStamp).HasColumnType("datetime");
        });

        modelBuilder.Entity<CsvExportJob>(entity =>
        {
            entity.ToTable("CsvExportJob");

            entity.HasIndex(e => e.Status, "IX_CsvExportJob_Status");
            entity.HasIndex(e => e.UserId, "IX_CsvExportJob_UserId");

            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Status).HasConversion<int>();
            entity.Property(e => e.FilterJson).HasColumnType("nvarchar(max)");
            entity.Property(e => e.SelectedColumns).HasColumnType("nvarchar(max)");
            entity.Property(e => e.BlobPath).HasMaxLength(500);
            entity.Property(e => e.ExcelBlobPath).HasMaxLength(500);
            entity.Property(e => e.ErrorMessage).HasMaxLength(2000);
            entity.Property(e => e.Attempts).HasDefaultValue(0);
        });

        modelBuilder.Entity<AnonymousExportSession>(entity =>
        {
            entity.ToTable("AnonymousExportSession");

            entity.HasIndex(e => e.TokenHash, "IX_AnonymousExportSession_TokenHash").IsUnique();

            entity.Property(e => e.TokenHash).HasMaxLength(32).IsFixedLength();
        });

        modelBuilder.Entity<SavedFilter>(entity =>
        {
            entity.ToTable("SavedFilter");

            // Myk sletting: filteret her gjør at ingen spørring (heller ikke varslingsjobben) kan glemme det.
            entity.HasQueryFilter(e => !e.IsDeleted);

            entity.HasIndex(e => e.UserId, "IX_SavedFilter_UserId");
            entity.HasIndex(e => e.PublicId, "IX_SavedFilter_PublicId").IsUnique();

            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.FilterJson).HasColumnType("nvarchar(max)");
            entity.Property(e => e.IsDefault).HasDefaultValue(false);
        });

        modelBuilder.Entity<Fab4exclude>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.FAB4Exclude");

            entity.ToTable("FAB4Exclude");

            entity.Property(e => e.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<MapLayer>(entity =>
        {
            entity.ToTable("MapLayer");

            entity.HasIndex(e => e.Name, "IX_MapLayer_Name");

            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Type).HasMaxLength(20);
            entity.Property(e => e.Url).HasMaxLength(1000);
            entity.Property(e => e.Layers).HasMaxLength(500);
            entity.Property(e => e.Format).HasMaxLength(100);
            entity.Property(e => e.Version).HasMaxLength(20);
            entity.Property(e => e.Attribution).HasMaxLength(1000);
            entity.Property(e => e.SortOrder).HasDefaultValue(100);
            entity.Property(e => e.UseSingleImage).HasDefaultValue(false);
            entity.Property(e => e.RetryAfterSeconds).HasDefaultValue(0);
            entity.Property(e => e.Opacity).HasDefaultValue(1d);
        });

        modelBuilder.Entity<Filter>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Filter");

            entity.ToTable("Filter");

            entity.Property(e => e.Name).HasMaxLength(255);
            entity.Property(e => e.SerializedFilter).HasMaxLength(3700);
        });

        modelBuilder.Entity<GeometryColumn>(entity =>
        {
            entity.HasKey(e => new { e.FTableCatalog, e.FTableSchema, e.FTableName, e.FGeometryColumn }).HasName("geometry_columns_pk");

            entity.ToTable("geometry_columns");

            entity.Property(e => e.FTableCatalog)
                .HasMaxLength(128)
                .IsUnicode(false)
                .HasColumnName("f_table_catalog");
            entity.Property(e => e.FTableSchema)
                .HasMaxLength(128)
                .IsUnicode(false)
                .HasColumnName("f_table_schema");
            entity.Property(e => e.FTableName)
                .HasMaxLength(256)
                .IsUnicode(false)
                .HasColumnName("f_table_name");
            entity.Property(e => e.FGeometryColumn)
                .HasMaxLength(256)
                .IsUnicode(false)
                .HasColumnName("f_geometry_column");
            entity.Property(e => e.CoordDimension).HasColumnName("coord_dimension");
            entity.Property(e => e.GeometryType)
                .HasMaxLength(30)
                .IsUnicode(false)
                .HasColumnName("geometry_type");
            entity.Property(e => e.Srid).HasColumnName("srid");
        });

        modelBuilder.Entity<ImportLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ImportLog");

            entity.ToTable("ImportLog");

            entity.HasIndex(e => e.Timestamp, "Ix_Time");

            entity.Property(e => e.ModeCommand).HasColumnName("Mode_Command");
            entity.Property(e => e.ModeDataset).HasColumnName("Mode_Dataset");
            entity.Property(e => e.ModeFilePath).HasColumnName("Mode_FilePath");
            entity.Property(e => e.ModePartitionYear).HasColumnName("Mode_PartitionYear");
            entity.Property(e => e.ModeProcessMode).HasColumnName("Mode_ProcessMode");
            entity.Property(e => e.ModeSensitiveRecords).HasColumnName("Mode_SensitiveRecords");
        });

        modelBuilder.Entity<ImportNotification>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ImportNotification");

            entity.ToTable("ImportNotification");

            entity.HasIndex(e => e.Timestamp, "IX_TimeStamp");

            entity.Property(e => e.SeverityDescription).HasMaxLength(100);
            entity.Property(e => e.Subject).HasMaxLength(250);
        });

        modelBuilder.Entity<DataSource>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.ToTable("DataSource");

            // Nodenummeret settes av kilden, ikke av databasen — det er den samme Id-en
            // som ImportState.Id og Observation.NodeId.
            entity.Property(e => e.Id).ValueGeneratedNever();

            entity.Property(e => e.Name).HasMaxLength(500);
            entity.Property(e => e.RemoteDataSourceAdress).HasMaxLength(1000);
            entity.Property(e => e.GbifIptArchiveName).HasMaxLength(500);
            entity.Property(e => e.GbifDoi).HasMaxLength(255);

            // Notes og de to overstyringsfeltene er fritekst og JSON uten lengdegrense
            // i RavenDB. De får ingen her heller.
        });

        modelBuilder.Entity<ImportState>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ImportState");

            entity.ToTable("ImportState");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Doi).HasMaxLength(255);
        });

        modelBuilder.Entity<Location>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Location");

            entity.ToTable("Location");

            entity.HasIndex(e => e.CoordinatePrecision, "IX_CoordinatePrecision");

            entity.HasIndex(e => new { e.East, e.North }, "IX_EastNorth");

            entity.HasIndex(e => e.East, "IX_EastNorthGeom");

            // Beregnet og persistert i databasen. ValueGeneratedOnAddOrUpdate
            // gjør at EF leser den og aldri prøver å skrive den.
            entity.Property(e => e.GeometryTypeId)
                .HasColumnType("tinyint")
                .HasComputedColumnSql(LocationGeometryTypeSql, stored: true)
                .ValueGeneratedOnAddOrUpdate();

            // Typen står FØRST i nøkkelen, ikke som et filter. SQL Server
            // tillater ikke at et filtrert indeksfilter refererer en beregnet
            // kolonne, og integrasjonstestene fanget forsøket.
            //
            // Med typen som ledende kolonne blir polygonhentingen et søk på
            // likhet (2 eller 3) etterfulgt av utsnittsintervallet, og de
            // 5 024 795 punktlokasjonene berøres aldri.
            entity.HasIndex(e => new { e.GeometryTypeId, e.East, e.North }, "IX_Location_GeometryTypeEastNorth");

            entity.HasIndex(e => e.LookupId, "IX_LookupId");

            entity.Property(e => e.Locality).HasMaxLength(1000);
            entity.Property(e => e.LocationId).HasMaxLength(50);
            entity.Property(e => e.LookupId).HasMaxLength(50);
            entity.Property(e => e.TimeStamp).HasColumnType("datetime");
            entity.Property(e => e.Geometry).HasColumnType("geometry");

            entity.HasMany(d => d.Areas).WithMany(p => p.Locations)
                .UsingEntity<Dictionary<string, object>>(
                    "LocationArea",
                    r => r.HasOne<Area>().WithMany()
                        .HasForeignKey("AreaId")
                        .HasConstraintName("FK_dbo.LocationAreas_dbo.Area_AreaId"),
                    l => l.HasOne<Location>().WithMany()
                        .HasForeignKey("LocationId")
                        .HasConstraintName("FK_dbo.LocationAreas_dbo.Location_LocationId"),
                    j =>
                    {
                        j.HasKey("LocationId", "AreaId").HasName("PK_dbo.LocationAreas");
                        j.ToTable("LocationAreas");
                        j.HasIndex(new[] { "AreaId" }, "IX_AreaId");
                        j.HasIndex(new[] { "LocationId" }, "IX_LocationId");
                        j.HasIndex(new[] { "LocationId", "AreaId" }, "IX_LocationIdArea");
                        j.HasIndex(new[] { "AreaId", "LocationId" }, "IX_AreaId_LocationId");
                    });
        });

        modelBuilder.Entity<Maskeringsruter16x16km>(entity =>
        {
            entity.HasKey(e => e.Objectid);

            entity.ToTable("Maskeringsruter_16x16km");

            entity.Property(e => e.Objectid).HasColumnName("OBJECTID");
            entity.Property(e => e.KriteriumMaskeringsrute).HasColumnName("KRITERIUM_MASKERINGSRUTE");
            entity.Property(e => e.Ruteid)
                .HasMaxLength(50)
                .IsUnicode(false)
                .IsFixedLength()
                .HasColumnName("RUTEID");
            entity.Property(e => e.Shape)
                .HasColumnType("geometry")
                .HasColumnName("SHAPE");
        });

        modelBuilder.Entity<Maskeringsruter4x4km>(entity =>
        {
            entity.HasKey(e => e.Objectid);

            entity.ToTable("Maskeringsruter_4x4km");

            entity.Property(e => e.Objectid).HasColumnName("OBJECTID");
            entity.Property(e => e.KriteriumMaskeringsrute).HasColumnName("KRITERIUM_MASKERINGSRUTE");
            entity.Property(e => e.Ruteid)
                .HasMaxLength(50)
                .IsUnicode(false)
                .IsFixedLength()
                .HasColumnName("RUTEID");
            entity.Property(e => e.Shape)
                .HasColumnType("geometry")
                .HasColumnName("SHAPE");
        });

        modelBuilder.Entity<Maskeringsruter8x8km>(entity =>
        {
            entity.HasKey(e => e.Objectid);

            entity.ToTable("Maskeringsruter_8x8km");

            entity.Property(e => e.Objectid).HasColumnName("OBJECTID");
            entity.Property(e => e.KriteriumMaskeringsrute).HasColumnName("KRITERIUM_MASKERINGSRUTE");
            entity.Property(e => e.Ruteid)
                .HasMaxLength(50)
                .IsUnicode(false)
                .IsFixedLength()
                .HasColumnName("RUTEID");
            entity.Property(e => e.Shape)
                .HasColumnType("geometry")
                .HasColumnName("SHAPE");
        });

        modelBuilder.Entity<MediaFile>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.MediaFile");

            entity.ToTable("MediaFile");

            entity.HasIndex(e => new { e.Downloaded, e.MediaFileTypeId, e.DownloadRetryCount }, "IX_DownLoaded");

            entity.HasIndex(e => e.ObservationId, "IX_Observation_Id");

            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.License).HasMaxLength(500);
            entity.Property(e => e.ObservationId).HasColumnName("Observation_Id");
            entity.Property(e => e.Origin).HasMaxLength(2000);
            entity.Property(e => e.RightsHolder).HasMaxLength(500);

            entity.HasOne(d => d.MediaFileType).WithMany(p => p.MediaFiles)
                .HasForeignKey(d => d.MediaFileTypeId)
                .HasConstraintName("FK_dbo.MediaFile_dbo.MediaFileType_MediaFileTypeId");

            entity.HasOne(d => d.Observation).WithMany(p => p.MediaFiles)
                .HasForeignKey(d => d.ObservationId)
                .HasConstraintName("FK_dbo.MediaFile_dbo.Observation_Observation_Id");
        });

        modelBuilder.Entity<MediaFileType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.MediaFileType");

            entity.ToTable("MediaFileType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.MediaTypeName).HasMaxLength(20);
            entity.Property(e => e.MimeType).HasMaxLength(20);
        });

        modelBuilder.Entity<MigrationHistory>(entity =>
        {
            entity.HasKey(e => new { e.MigrationId, e.ContextKey }).HasName("PK_dbo.__MigrationHistory");

            entity.ToTable("__MigrationHistory");

            entity.Property(e => e.MigrationId).HasMaxLength(150);
            entity.Property(e => e.ContextKey).HasMaxLength(300);
            entity.Property(e => e.ProductVersion).HasMaxLength(32);
        });

        modelBuilder.Entity<Observation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Observation");

            entity.ToTable("Observation");

            // Dekkende for matrikkelgrenen: datosortering på alle funn i en eiendom.
            // HiddenByAnnotation må være med, ellers slås hver rad opp. Målt på en
            // eiendom med 174 919 funn: 2 794 mot 669 647 lesninger.
            entity.HasIndex(e => new { e.LocationId, e.CategoryId }, "IX_LocationId")
                .IncludeProperties(e => new
                {
                    e.DateTimeCollected, e.BasisOfRecordId, e.TaxonId, e.TaxonGroupId,
                    e.YearCollected, e.MonthCollected, e.Id, e.HiddenByAnnotation,
                })
                .UseDataCompression(DataCompressionType.Page);

            entity.HasIndex(e => new { e.TaxonGroupId, e.CategoryId }, "IX_TaxonGroupId");

            entity.HasIndex(e => e.AlienSpeciesCategoryId, "IX_Observation_AlienSpeciesCategoryId")
                .HasFilter("[AlienSpeciesCategoryId] IS NOT NULL")
                .IsCreatedOnline();

            entity.HasIndex(e => new { e.TaxonId, e.Id, e.CoordinatePrecisionInMeters, e.YearCollected }, "IX_Rodliste");

            entity.Property(e => e.CatalogNumber).HasMaxLength(200);
            entity.Property(e => e.DateTimeRecordProcessed);
            entity.Property(e => e.MonthCollected).HasComputedColumnSql("(datepart(month,[DateTimeCollected]))", false);
            entity.Property(e => e.OccurrenceId).HasMaxLength(255);
            entity.Property(e => e.ProxyId).HasMaxLength(255);
            entity.Property(e => e.YearCollected).HasComputedColumnSql("(datepart(year,[DateTimeCollected]))", false);

            // De denormaliserte filterkolonnene. Defaultene må stå her, ikke bare i
            // AddObservationDenormalisedFilterColumns: integrasjonstestene bygger
            // skjemaet med EnsureCreated() fra modellen, og uten default feiler enhver
            // INSERT som ikke nevner kolonnen — slik seed_data.sql ikke gjør.
            //
            // Verdiene speiler DF_Observation_RegistrationStatusId og
            // DF_Observation_HasMediaFiles i migrasjonen. RegistrationStatusId 1 er
            // "funnet", den nøytrale verdien 99,7 % av radene har. BehaviorId er
            // nullable og trenger ingen default.
            entity.Property(e => e.RegistrationStatusId).HasDefaultValue((byte)1);
            entity.Property(e => e.HasMediaFiles).HasDefaultValue(false);

            // FILTRERT INDEKS PÅ DE SJELDNE REGISTRERINGSSTATUSENE
            //
            // Listevisningen sorterer på DateTimeCollected og pagineres med
            // OFFSET/FETCH. Arbeidet er da antall rader som trengs delt på
            // selektiviteten, og med 125 treff i 61 millioner skanner selv side
            // 1 nesten hele datoindeksen: bilder:lett + regstatus:lett tok
            // 3 859 ms for å levere én rad, atferd:lett + regstatus:lett
            // 2 981 ms for fire.
            //
            // HVORFOR FILTRERT OG IKKE VANLIG
            // En vanlig (RegistrationStatusId, DateTimeCollected)-indeks ble
            // bygget og målt: 562 MB, og optimizeren valgte den ALDRI for
            // kombinasjonene. Den anslår 49 485 treffende rader der det er 125
            // — exponential backoff i kardinalitetsestimatoren antar delvis
            // korrelasjon, mens korrelasjonen her er sterkt negativ:
            // observasjoner merket «ikke påvist» har nesten aldri bilder.
            // Flerkolonnestatistikk med FULLSCAN gjorde anslaget verre
            // (193 510), og DISABLE_OPTIMIZER_ROWGOAL endret ingenting.
            //
            // Den filtrerte velges derimot av seg selv, uten hint. Den
            // inneholder bare de 193 510 radene, de ligger i datorekkefølge, og
            // INCLUDE gjør den dekkende — så kostmodellen ser riktig at verste
            // tilfelle er 193 510 poster. Målt 3 859 → 27 ms, 2 981 → 28 ms.
            //
            // 2,1 MB og tre sekunder å bygge, fordi fordelingen er ekstrem:
            // verdi 1 er 99,67 %, verdi 2 er 0,32 %, verdi 3 er 0,01 %. Verdi 1
            // kan ikke filtreres nyttig og trenger det ikke — den er rask.
            //
            // INCLUDE dekker nettopp de tre filterkolonnene som IKKE har egen
            // (kolonne, DateTimeCollected)-indeks. De sju andre dimensjonene
            // har en, og kombinasjoner med dem kan bruke den.
            //
            // MERK: filtrerte indekser krever SET QUOTED_IDENTIFIER ON ved BÅDE
            // lesing og skriving. .NET SqlClient har den på; sqlcmd har den av,
            // og en måling derfra vil se ut som om indeksen ikke brukes.
            entity.HasIndex(e => new { e.RegistrationStatusId, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_RegistrationStatusRare")
                .IsDescending(false, true, true)
                .HasFilter("[RegistrationStatusId] IN (2, 3)")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            // FILTRERTE INDEKSER PÅ ANNOTERING OG SENSITIVITET
            //
            // Samme klasse problem som RegistrationStatusRare over, og samme
            // løsning. Begge filtrene er tagger, og den SELEKTIVE halvdelen er
            // den trege: listevisningen sorterer på DateTimeCollected og tar
            // TOP 10, så arbeidet er hvor langt ned i datoindeksen den må gå før
            // ti treff har samlet seg — med et nøkkeloppslag og en probe mot
            // ObservationTags på hver eneste rad underveis.
            //
            // Målt på 61M rader, rader som må skannes for side 1:
            //   AnnotatedChanges  133 357 rader, nyeste 2025-11-02   1 504 153
            //   Sensitive           2 194 rader, nyeste 2025-07-01   6 338 836
            //
            // Negasjonen er rask uten indeks (19 ms på datoindeksen) og trenger
            // ingen: nesten alle rader treffer, så TOP 10 stopper med én gang.
            // Derfor filtrerte indekser — de dekker bare de merkede radene.
            //
            // MERK: filtrerte indekser krever SET QUOTED_IDENTIFIER ON ved BÅDE
            // lesing og skriving. .NET SqlClient har den på; sqlcmd har den av,
            // og en måling derfra vil se ut som om indeksen ikke brukes.
            entity.Property(e => e.ChangedByAnnotation).HasDefaultValue(false);
            entity.Property(e => e.Sensitive).HasDefaultValue(false);

            // INCLUDE som på RegistrationStatusRare, og av samme grunn: det er de tre
            // filterkolonnene som IKKE har egen (kolonne, DateTimeCollected)-indeks.
            // Uten dem seeker indeksen riktig, men må slå opp i klyngeindeksen per rad
            // så snart filteret også nevner atferd, bilder eller koordpresisjon.
            //
            // Målt uten INCLUDE, listevisningen: annotering:lett + atferd:lett tok
            // 1 908 ms, og atferd:lett + koordpresisjon:lett + opprinnelse:lett 539 ms,
            // mot en median på 22 ms for endepunktet ellers.
            entity.HasIndex(e => new { e.ChangedByAnnotation, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_ChangedByAnnotation")
                .IsDescending(false, true, true)
                .HasFilter("[ChangedByAnnotation] = 1")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            entity.HasIndex(e => new { e.Sensitive, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_Sensitive")
                .IsDescending(false, true, true)
                .HasFilter("[Sensitive] = 1")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            // Artsbestemmelse og opprinnelse — samme mønster. Skannedybden for side 1
            // målt på 61M rader: UnsureIdentification 708 863, Unspontaneus 24 130.
            // Opprinnelse ville trolig klart seg uten indeks, men får den likevel:
            // alternativet er at ett av de fire taggfiltrene bruker en annen
            // mekanisme enn de tre andre, og fordelingen kan endre seg med import.
            entity.Property(e => e.UncertainIdentification).HasDefaultValue(false);
            entity.Property(e => e.Introduced).HasDefaultValue(false);
            entity.Property(e => e.HiddenByAnnotation).HasDefaultValue(false);

            // Samme mønster for skjulte funn. Negasjonen er standardfilteret og treffer
            // nesten alle rader, så bare den merkede halvdelen trenger indeksen.
            entity.HasIndex(e => new { e.HiddenByAnnotation, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_HiddenByAnnotation")
                .IsDescending(false, true, true)
                .HasFilter("[HiddenByAnnotation] = 1")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            entity.HasIndex(e => new { e.UncertainIdentification, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_UncertainIdentification")
                .IsDescending(false, true, true)
                .HasFilter("[UncertainIdentification] = 1")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            entity.HasIndex(e => new { e.Introduced, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_Introduced")
                .IsDescending(false, true, true)
                .HasFilter("[Introduced] = 1")
                .IncludeProperties(e => new { e.HasMediaFiles, e.BehaviorId, e.CoordinatePrecisionInMeters });

            // EKSPORTKOLONNER — DEFAULT, MEN INGEN INDEKS
            //
            // Validated og QualityIssue er denormalisert fra taggene 3 og 8 på samme måte
            // som flaggene over, men de har ingen filterdimensjon og skal derfor ikke
            // ha indeks. Defaultene må likevel stå i modellen: integrasjonstestene
            // bygger skjemaet med EnsureCreated(), og uten default feiler enhver INSERT
            // som ikke nevner kolonnen — slik seed_data.sql ikke gjør.
            //
            // GbifId er nullable og trenger ingen default.
            entity.Property(e => e.Validated).HasDefaultValue(false);
            entity.Property(e => e.QualityIssue).HasDefaultValue(false);

            // FILTRERT INDEKS PÅ FUNN MED MEDIEFILER
            //
            // Galleriet og «Med bilder» henter de nyeste funnene med mediefiler. Uten
            // indeksen leser planen datoindeksen og slår opp hver rad i klyngeindeksen
            // for å sjekke HasMediaFiles. Er treffene sjeldne, går den gjennom nesten
            // alle 61M radene: «observasjon» + «assessment» i galleriet tok over 60 s.
            //
            // Indeksen har bare de ~4M funnene med mediefiler, i datorekkefølge. INCLUDE
            // dekker de vanligste filterkolonnene; flaggene med egne filtrerte indekser
            // (annotering, sensitivitet, artsbestemmelse, opprinnelse) slås fortsatt opp.
            //
            // HiddenByAnnotation må være med selv om den har egen indeks: standardfilteret
            // står på hver spørring. Uten den ble hver kandidat slått opp, målt 29 millioner
            // lesninger og 2 480 mot 220 ms for én art.
            //
            // Komprimeringen står i modellen fordi indeksen bygges på nytt etter
            // PageCompressIndexes i miljøer der den alt har kjørt.
            entity.HasIndex(e => new { e.HasMediaFiles, e.DateTimeCollected, e.Id })
                .HasDatabaseName("IX_Observation_HasMediaFiles")
                .IsDescending(false, true, true)
                .HasFilter("[HasMediaFiles] = 1")
                .IncludeProperties(e => new
                {
                    e.BasisOfRecordId, e.BehaviorId, e.CategoryId, e.CoordinatePrecisionInMeters, e.DatasetOrgId,
                    e.InstitutionOrgId, e.MonthCollected, e.RegistrationStatusId, e.TaxonGroupId, e.TaxonId,
                    e.HiddenByAnnotation,
                })
                .UseDataCompression(DataCompressionType.Page);

            // CompleteFilter — indeksen betjener typeahead-endepunktet for katalognummer
            // (prefikssøk mot 61M rader), ikke filterspørringen. Filteret sender
            // ObservationId-er fra typeaheaden og seeker på den clustered indeksen.
            // Opprettes med sidekomprimering via rå SQL i migrasjonen; EF Core har
            // ingen parameter for DATA_COMPRESSION.
            entity.HasIndex(e => e.CatalogNumber).HasDatabaseName("IX_Observation_CatalogNumber");

            // Importen slår opp observasjonene på ProxyId når den publiserer, se PublishSql.
            // Ikke unik: duplikatkontrollen ligger i importen.
            entity.HasIndex(e => e.ProxyId, "IX_Observation_ProxyId")
                .UseDataCompression(DataCompressionType.Page);

            // Importens sjekk av uendrede poster, se EfProcessedRecordIndex. Uten den skanner
            // oppslaget hele tabellen for hver node med endringer: målt 32-43 s og 6M
            // lesinger per node, 7.12.2026.
            entity.HasIndex(e => new { e.NodeId, e.OccurrenceId }, "IX_Observation_NodeId_OccurrenceId")
                .IncludeProperties(e => new { e.ProxyId, e.HashCode, e.ProcessEngineId })
                .UseDataCompression(DataCompressionType.Page);

            // CompleteFilter — InstitutionOrgId og DatasetOrgId er bevisst IKKE
            // modellert som relasjoner. Selve FK-constrainten opprettes med rå SQL i
            // migrasjonen, så databasen har referanseintegriteten uten at EF eier
            // navigasjonen. Samme mønster som columnstore-indeksen: databasen kan ha
            // ting EF ikke modellerer.

            entity.HasOne(d => d.BasisOfRecord).WithMany(p => p.Observations)
                .HasForeignKey(d => d.BasisOfRecordId)
                .HasConstraintName("FK_dbo.Observation_dbo.BasisOfRecord_BasisOfRecordId");

            entity.HasOne(d => d.Category).WithMany(p => p.Observations)
                .HasForeignKey(d => d.CategoryId)
                .HasConstraintName("FK_dbo.Observation_dbo.Category_CategoryId");
            entity.HasOne(d => d.AlienSpeciesCategory).WithMany(p => p.AlienSpeciesObservations)
                .HasForeignKey(d => d.AlienSpeciesCategoryId)
                .HasConstraintName("FK_dbo.Observation_dbo.Category_AlienSpeciesCategoryId");
            entity.HasOne(d => d.Location).WithMany(p => p.Observations)
                .HasForeignKey(d => d.LocationId)
                .HasConstraintName("FK_dbo.Observation_dbo.Location_LocationId");

            entity.HasOne(d => d.MatchedScientificName).WithMany(p => p.Observations)
                .HasForeignKey(d => d.MatchedScientificNameId)
                .HasConstraintName("FK_dbo.Observation_dbo.TaxonName_MatchedScientificNameId");

            entity.HasOne(d => d.ObservationQualityType).WithMany(p => p.Observations)
                .HasForeignKey(d => d.ObservationQualityTypeId)
                .HasConstraintName("FK_dbo.Observation_dbo.ObservationQualityType_ObservationQualityTypeId");

            entity.HasOne(d => d.Taxon).WithMany(p => p.Observations)
                .HasForeignKey(d => d.TaxonId)
                .HasConstraintName("FK_dbo.Observation_dbo.Taxon_TaxonId");

            entity.HasMany(d => d.Behaviors).WithMany(p => p.Observations)
                .UsingEntity<Dictionary<string, object>>(
                    "ObservationBehavior",
                    r => r.HasOne<Behavior>().WithMany()
                        .HasForeignKey("BehaviorId")
                        .HasConstraintName("FK_dbo.ObservationBehaviors_dbo.Behavior_BehaviorId"),
                    l => l.HasOne<Observation>().WithMany()
                        .HasForeignKey("ObservationId")
                        .HasConstraintName("FK_dbo.ObservationBehaviors_dbo.Observation_ObservationId"),
                    j =>
                    {
                        j.HasKey("ObservationId", "BehaviorId").HasName("PK_dbo.ObservationBehaviors");
                        j.ToTable("ObservationBehaviors");
                        j.HasIndex(new[] { "BehaviorId" }, "IX_BehaviorId");
                    });

            entity.HasMany(d => d.Tags).WithMany(p => p.Observations)
                .UsingEntity<Dictionary<string, object>>(
                    "ObservationTag",
                    r => r.HasOne<Tag>().WithMany()
                        .HasForeignKey("TagId")
                        .HasConstraintName("FK_dbo.ObservationTags_dbo.Tag_TagId"),
                    l => l.HasOne<Observation>().WithMany()
                        .HasForeignKey("ObservationId")
                        .HasConstraintName("FK_dbo.ObservationTags_dbo.Observation_ObservationId"),
                    j =>
                    {
                        j.HasKey("ObservationId", "TagId").HasName("PK_dbo.ObservationTags");
                        j.ToTable("ObservationTags");
                        j.HasIndex(new[] { "ObservationId" }, "IX_ObservationId");
                        j.HasIndex(new[] { "TagId" }, "IX_TagId");
                        j.HasIndex(new[] { "TagId", "ObservationId" }, "IX_TagIdObsId");
                    });

            entity.HasMany(d => d.Taxons).WithMany(p => p.ObservationsNavigation)
                .UsingEntity<Dictionary<string, object>>(
                    "ObservationTaxon",
                    r => r.HasOne<Taxon>().WithMany()
                        .HasForeignKey("TaxonId")
                        .OnDelete(DeleteBehavior.ClientSetNull)
                        .HasConstraintName("FK_dbo.ObservationTaxons_dbo.Taxon_TaxonId"),
                    l => l.HasOne<Observation>().WithMany()
                        .HasForeignKey("ObservationId")
                        .HasConstraintName("FK_dbo.ObservationTaxons_dbo.Observation_ObservationId"),
                    j =>
                    {
                        j.HasKey("ObservationId", "TaxonId").HasName("PK_dbo.ObservationTaxons");
                        j.ToTable("ObservationTaxons");
                        j.HasIndex(new[] { "TaxonId", "ObservationId" }, "IX_TaxonId");
                    });
        });

        modelBuilder.Entity<ObservationDetail>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ObservationDetails");

            entity.HasIndex(e => e.Id, "IX_Id");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.CollectingMethod).HasMaxLength(100);
            entity.Property(e => e.Collector).HasMaxLength(250);
            entity.Property(e => e.DatasetId).HasMaxLength(250);
            entity.Property(e => e.DatasetName).HasMaxLength(1000);
            entity.Property(e => e.DateTimeCollectedStr).HasMaxLength(15);
            entity.Property(e => e.EventTime).HasMaxLength(100);
            entity.Property(e => e.FieldNumber).HasMaxLength(100);
            entity.Property(e => e.GeoreferenceRemarks).HasMaxLength(50);
            entity.Property(e => e.Habitat).HasMaxLength(2000);
            entity.Property(e => e.IdentifiedBy).HasMaxLength(100);
            entity.Property(e => e.IndividualCount).HasMaxLength(100);
            entity.Property(e => e.Locality).HasMaxLength(100);
            entity.Property(e => e.MeasurementMethod).HasMaxLength(100);
            entity.Property(e => e.Notes).HasMaxLength(3500);
            entity.Property(e => e.OtherCatalogNumbers).HasMaxLength(200);
            entity.Property(e => e.Preparations).HasMaxLength(200);
            entity.Property(e => e.RecordNumber).HasMaxLength(50);
            entity.Property(e => e.RelatedResourceId).HasMaxLength(50);
            entity.Property(e => e.RelationshipOfResource).HasMaxLength(50);
            entity.Property(e => e.Sex).HasMaxLength(50);
            entity.Property(e => e.TypeStatus).HasMaxLength(50);
            entity.Property(e => e.VerbatimDepth).HasMaxLength(100);

            entity.HasOne(d => d.IdNavigation).WithOne(p => p.ObservationDetail)
                .HasForeignKey<ObservationDetail>(d => d.Id)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_dbo.ObservationDetails_dbo.Observation_Id");
        });

        modelBuilder.Entity<ObservationError>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ObservationError");

            entity.ToTable("ObservationError");

            entity.HasIndex(e => e.AnnotationId, "IX_AnnotationId");

            entity.HasIndex(e => e.ObservationId, "IX_ObservationId");

            entity.Property(e => e.DateTimeModified).HasColumnType("datetime");
            entity.Property(e => e.ErrorContext).HasMaxLength(400);

            entity.HasOne(d => d.Observation).WithMany(p => p.ObservationErrors)
                .HasForeignKey(d => d.ObservationId)
                .HasConstraintName("FK_dbo.ObservationError_dbo.Observation_ObservationId");
        });

        modelBuilder.Entity<ObservationLink>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ObservationLink");

            entity.ToTable("ObservationLink");

            entity.HasIndex(e => e.LinkedObservationId, "IX_LinkedObservationId");

            entity.HasIndex(e => e.ObservationId, "IX_ObservationId");

            entity.HasOne(d => d.LinkedObservation).WithMany(p => p.ObservationLinkLinkedObservations)
                .HasForeignKey(d => d.LinkedObservationId)
                .HasConstraintName("FK_dbo.ObservationLink_dbo.Observation_LinkedObservationId");

            entity.HasOne(d => d.Observation).WithMany(p => p.ObservationLinkObservations)
                .HasForeignKey(d => d.ObservationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_dbo.ObservationLink_dbo.Observation_ObservationId");
        });

        modelBuilder.Entity<ObservationQualityType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ObservationQualityType");

            entity.ToTable("ObservationQualityType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Value).HasMaxLength(200);
        });

        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Organization");

            entity.ToTable("Organization");

            entity.HasIndex(e => e.ExternalId, "IX_ExternalId");

            entity.HasIndex(e => e.OrganizationTypeId, "IX_OrganizationTypeId");

            entity.HasIndex(e => e.ParentId, "IX_ParentId");

            // Oppslaget fra DwC-datasetID går alltid under en kjent forelder.
            entity.HasIndex(e => new { e.ParentId, e.SourceDatasetId }, "IX_Organization_SourceDatasetId");

            entity.Property(e => e.Code).HasMaxLength(100);
            entity.Property(e => e.DateCreated).HasColumnType("datetime");
            entity.Property(e => e.DateModified).HasColumnType("datetime");
            entity.Property(e => e.Description).HasMaxLength(2000);
            entity.Property(e => e.ExternalId).HasMaxLength(100);
            entity.Property(e => e.Name).HasMaxLength(500);
            entity.Property(e => e.SourceDatasetId).HasMaxLength(250);

            entity.HasOne(d => d.OrganizationType).WithMany(p => p.Organizations)
                .HasForeignKey(d => d.OrganizationTypeId)
                .HasConstraintName("FK_dbo.Organization_dbo.OrganizationType_OrganizationTypeId");

            entity.HasOne(d => d.Parent).WithMany(p => p.InverseParent)
                .HasForeignKey(d => d.ParentId)
                .HasConstraintName("FK_dbo.Organization_dbo.Organization_ParentId");
        });


        modelBuilder.Entity<OrganizationAlias>(entity =>
        {
            entity.HasKey(e => new { e.OrganizationId, e.Alias });

            entity.ToTable("OrganizationAlias");

            entity.Property(e => e.Alias).HasMaxLength(100);

            // Unikhetsindeksen er poenget: oppslaget går fra alias til organisasjon, og
            // to institusjoner kan ikke dele et alias.
            entity.HasIndex(e => e.Alias, "IX_OrganizationAlias_Alias").IsUnique();

            entity.HasOne(d => d.Organization).WithMany(p => p.Aliases)
                .HasForeignKey(d => d.OrganizationId)
                .HasConstraintName("FK_OrganizationAlias_Organization");
        });

        modelBuilder.Entity<OrganizationType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.OrganizationType");

            entity.ToTable("OrganizationType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Description).HasMaxLength(50);
            entity.Property(e => e.Name).HasMaxLength(50);
        });

        modelBuilder.Entity<ProcessRecordResult>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ProcessRecordResult");

            entity.ToTable("ProcessRecordResult");

            entity.HasIndex(e => e.RejectedRecordId, "IX_RejectedRecord_Id");

            entity.HasIndex(e => e.NotificationCode, "IxNotificationCode");

            entity.HasIndex(e => e.ValidationCode, "IxValidationCode");

            entity.Property(e => e.ErrorContext).HasMaxLength(400);
            entity.Property(e => e.RejectedRecordId).HasColumnName("RejectedRecord_Id");

            entity.HasOne(d => d.RejectedRecord).WithMany(p => p.ProcessRecordResults)
                .HasForeignKey(d => d.RejectedRecordId)
                .HasConstraintName("FK_dbo.ProcessRecordResult_dbo.RejectedRecord_RejectedRecord_Id");
        });

        modelBuilder.Entity<ProcessSourceDataResult>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ProcessSourceDataResult");

            entity.ToTable("ProcessSourceDataResult");
        });

        modelBuilder.Entity<ImportProgress>(entity =>
        {
            // NodeId er nøkkelen og settes av importen, ikke av databasen.
            entity.HasKey(e => e.NodeId).HasName("PK_dbo.ImportProgress");

            entity.ToTable("ImportProgress");

            entity.Property(e => e.NodeId).ValueGeneratedNever();
            entity.Property(e => e.UpdatedAt).HasColumnType("datetime2");
            entity.Property(e => e.LastTrackInfoDateImported).HasColumnType("datetime2");
        });

        modelBuilder.Entity<ReprocessQueueItem>(entity =>
        {
            entity.HasKey(e => new { e.NodeId, e.ProxyId }).HasName("PK_dbo.ReprocessQueue");

            entity.ToTable("ReprocessQueue");

            entity.Property(e => e.NodeId).ValueGeneratedNever();
            entity.Property(e => e.ProxyId).HasMaxLength(255);
            entity.Property(e => e.Reason).HasMaxLength(100);
            entity.Property(e => e.QueuedAt).HasColumnType("datetime2");
        });

        modelBuilder.Entity<ProsessEngineHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.ProsessEngineHistory");

            entity.ToTable("ProsessEngineHistory");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Description).HasMaxLength(2000);
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.PublishDate).HasColumnType("datetime");
        });

        modelBuilder.Entity<RecordNotificationType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.RecordNotificationType");

            entity.ToTable("RecordNotificationType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Value).HasMaxLength(200);
        });

        modelBuilder.Entity<RecordValidationType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.RecordValidationType");

            entity.ToTable("RecordValidationType");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Value).HasMaxLength(200);
        });

        modelBuilder.Entity<RejectedRecord>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.RejectedRecord");

            entity.ToTable("RejectedRecord");

            entity.HasIndex(e => e.RecordId, "IX_RecordId");

            entity.HasIndex(e => e.Gid, "Ix_Gid");

            entity.HasIndex(e => new { e.InstitutionCode, e.CollectionCode }, "Ix_InstitutionCode");

            entity.HasIndex(e => new { e.SourceDataId, e.DatetimeRecordProsessed }, "Ix_SourceDataId").IsDescending(false, true);

            entity.HasIndex(e => e.RecordId, "NonClusteredIndex-20171028-195228");

            entity.Property(e => e.CollectionCode).HasMaxLength(200);
            entity.Property(e => e.Gid).HasMaxLength(400);
            entity.Property(e => e.InstitutionCode).HasMaxLength(100);
            entity.Property(e => e.RecordId).HasMaxLength(400);
            entity.Property(e => e.TentativId).HasMaxLength(400);
        });

        modelBuilder.Entity<SensitiveObservationDatum>(entity =>
        {
            entity.HasKey(e => e.ObservationId).HasName("PK_dbo.SensitiveObservationData");

            entity.HasIndex(e => e.ObservationId, "IX_ObservationId");

            entity.Property(e => e.ObservationId).ValueGeneratedNever();
            entity.Property(e => e.Geometry).HasColumnType("geometry");
            entity.Property(e => e.Locality).HasMaxLength(100);
            entity.Property(e => e.Notes).HasMaxLength(3500);

            entity.HasOne(d => d.Observation).WithOne(p => p.SensitiveObservationDatum)
                .HasForeignKey<SensitiveObservationDatum>(d => d.ObservationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_dbo.SensitiveObservationData_dbo.Observation_ObservationId");
        });

        modelBuilder.Entity<SpatialRefSy>(entity =>
        {
            entity.HasKey(e => e.Srid).HasName("PK__spatial___36B11BD5A2397CD6");

            entity.ToTable("spatial_ref_sys");

            entity.Property(e => e.Srid)
                .ValueGeneratedNever()
                .HasColumnName("srid");
            entity.Property(e => e.AuthName)
                .HasMaxLength(256)
                .IsUnicode(false)
                .HasColumnName("auth_name");
            entity.Property(e => e.AuthSrid).HasColumnName("auth_srid");
            entity.Property(e => e.Proj4text)
                .HasMaxLength(2048)
                .IsUnicode(false)
                .HasColumnName("proj4text");
            entity.Property(e => e.Srtext)
                .HasMaxLength(2048)
                .IsUnicode(false)
                .HasColumnName("srtext");
        });

        modelBuilder.Entity<Tag>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Tag");

            entity.ToTable("Tag");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Name).HasMaxLength(50);
        });

        modelBuilder.Entity<Taxon>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.Taxon");

            entity.ToTable("Taxon");

            entity.HasIndex(e => e.PreferredPopularName, "IX_PrefferedPopularname");

            entity.HasIndex(e => e.TaxonGroupId, "IX_TaxonGroupId");

            entity.HasIndex(e => e.TaxonRankId, "IX_TaxonRankId");

            entity.HasIndex(e => new { e.TaxonRankId, e.TaxonIdHiarchy }, "IX_TaxonRank_TaxonHirachy");

            entity.HasIndex(e => e.ValidScientificName, "IX_ValidScientificName");

            entity.HasIndex(e => e.ParentTaxonId, "IxParentTaxonId");

            entity.HasIndex(e => e.ParentTaxonId, "IxParentTaxonId_Id_ObsCount");

            entity.HasIndex(e => e.PreferredPopularName, "NonClusteredIndex-20190129-153041");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ExternalTaxonId);
            entity.HasIndex(e => e.ExternalTaxonId, "IX_Taxon_ExternalTaxonId");
            entity.Property(e => e.PreferredPopularName).HasMaxLength(100);
            entity.Property(e => e.ScientificNameIdHiarchy).HasMaxLength(200);
            entity.Property(e => e.TaxonIdHiarchy).HasMaxLength(200);
            entity.Property(e => e.ValidScientificName).HasMaxLength(100);
            entity.Property(e => e.ValidScientificNameAuthorship).HasMaxLength(200);

            entity.HasOne(d => d.TaxonGroup).WithMany(p => p.Taxons)
                .HasForeignKey(d => d.TaxonGroupId)
                .HasConstraintName("FK_dbo.Taxon_dbo.TaxonGroup_TaxonGroupId");

            entity.HasOne(d => d.TaxonRank).WithMany(p => p.Taxons)
                .HasForeignKey(d => d.TaxonRankId)
                .HasConstraintName("FK_dbo.Taxon_dbo.TaxonRank_TaxonRankId");
        });

        modelBuilder.Entity<TaxonAssessment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonAssessment");
            entity.ToTable("TaxonAssessment");

            entity.HasIndex(
                    e => new { e.TaxonId, e.CategoryTypeId, e.Area, e.Source },
                    "UX_TaxonAssessment_Source")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.HasIndex(
                    e => new { e.TaxonId, e.CategoryTypeId, e.Area },
                    "UX_TaxonAssessment_Effective")
                .IsUnique()
                .HasFilter("[IsEffective] = 1 AND [IsDeleted] = 0");
            entity.HasIndex(
                e => new { e.CategoryTypeId, e.ScientificNameId, e.Area },
                "IX_TaxonAssessment_ExternalLookup");
            entity.HasIndex(e => e.CategoryId, "IX_TaxonAssessment_CategoryId");

            entity.Property(e => e.ScientificNameId).HasColumnName("ExternalTaxonId");
            entity.Property(e => e.Area).HasMaxLength(1);
            entity.Property(e => e.ExternalAssessmentId).HasMaxLength(100);
            entity.Property(e => e.AssessmentUrl).HasMaxLength(500);

            entity.HasOne(e => e.Taxon).WithMany(t => t.Assessments)
                .HasForeignKey(e => e.TaxonId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_dbo.TaxonAssessment_dbo.Taxon_TaxonId");
            entity.HasOne(e => e.CategoryType).WithMany(t => t.TaxonAssessments)
                .HasForeignKey(e => e.CategoryTypeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_dbo.TaxonAssessment_dbo.CategoryType_CategoryTypeId");
            entity.HasOne(e => e.Category).WithMany(c => c.TaxonAssessments)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_dbo.TaxonAssessment_dbo.Category_CategoryId");
        });

        modelBuilder.Entity<TaxonAssessmentSyncRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonAssessmentSyncRun");
            entity.ToTable("TaxonAssessmentSyncRun");

            entity.HasIndex(
                e => new { e.CategoryTypeId, e.Status, e.StartedAt },
                "IX_TaxonAssessmentSyncRun_Status");
            entity.Property(e => e.ErrorMessage).HasMaxLength(2000);

            entity.HasOne(e => e.CategoryType).WithMany(t => t.TaxonAssessmentSyncRuns)
                .HasForeignKey(e => e.CategoryTypeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_dbo.TaxonAssessmentSyncRun_dbo.CategoryType_CategoryTypeId");
        });

        modelBuilder.Entity<TaxonGroup>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonGroup");

            entity.ToTable("TaxonGroup");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Name).HasMaxLength(75);
        });

        modelBuilder.Entity<TaxonName>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonName");

            entity.ToTable("TaxonName");

            entity.HasIndex(e => e.ScientificName, "IX_ScientificName");

            entity.HasIndex(e => e.TaxonId, "IX_Taxon_Id");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ScientificName).HasMaxLength(100);
            entity.Property(e => e.ScientificNameAuthorship).HasMaxLength(200);

            entity.HasOne(d => d.Taxon).WithMany(p => p.TaxonNames)
                .HasForeignKey(d => d.TaxonId)
                .HasConstraintName("FK_dbo.TaxonName_dbo.Taxon_Taxon_Id");
        });

        modelBuilder.Entity<TaxonPopularName>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonPopularName");

            entity.ToTable("TaxonPopularName");

            entity.HasIndex(e => e.TaxonId, "IX_Taxon_Id");

            entity.Property(e => e.Language).HasMaxLength(10);
            entity.Property(e => e.Name).HasMaxLength(100);

            entity.HasOne(d => d.Taxon).WithMany(p => p.TaxonPopularNames)
                .HasForeignKey(d => d.TaxonId)
                .HasConstraintName("FK_dbo.TaxonPopularName_dbo.Taxon_Taxon_Id");
        });

        modelBuilder.Entity<TaxonProperty>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonProperty");

            entity.ToTable("TaxonProperty");

            entity.HasIndex(e => e.TaxonId, "IX_Taxon_Id");

            entity.Property(e => e.Context).HasMaxLength(50);
            entity.Property(e => e.Prefix).HasMaxLength(50);
            entity.Property(e => e.ScientificName).HasMaxLength(100);
            entity.Property(e => e.Tag).HasMaxLength(50);
            entity.Property(e => e.TagGroup).HasMaxLength(50);
            entity.Property(e => e.Url).HasMaxLength(500);

            entity.HasOne(d => d.Taxon).WithMany(p => p.TaxonProperties)
                .HasForeignKey(d => d.TaxonId)
                .HasConstraintName("FK_dbo.TaxonProperty_dbo.Taxon_Taxon_Id");
        });

        modelBuilder.Entity<TaxonRank>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonRank");

            entity.ToTable("TaxonRank");

            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Name).HasMaxLength(25);
        });

        modelBuilder.Entity<TaxonomyState>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_dbo.TaxonomyState");

            entity.ToTable("TaxonomyState");

            entity.Property(e => e.LastEventProcessedTimeStamp).HasColumnType("datetime");
        });

        modelBuilder.Entity<SlowQueryLog>(entity =>
        {
            entity.ToTable("SlowQueryLog");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Endpoint).IsRequired().HasMaxLength(256);
            entity.Property(e => e.RequestPath).HasMaxLength(2048);
            entity.Property(e => e.RequestBody).HasMaxLength(4000);
            entity.Property(e => e.FilterTypes).HasMaxLength(ObservationFilterTypes.MaxLength).IsUnicode(false);
            entity.Property(e => e.OccurredAt).HasDefaultValueSql("GETUTCDATE()");

            entity.HasIndex(e => e.Endpoint).HasDatabaseName("IX_SlowQueryLog_Endpoint");
            entity.HasIndex(e => e.OccurredAt).HasDatabaseName("IX_SlowQueryLog_OccurredAt");
        });

        modelBuilder.Entity<FilterUsage>(entity =>
        {
            entity.ToTable("FilterUsage");
            entity.HasKey(e => new { e.Day, e.FilterTypes });
            entity.Property(e => e.FilterTypes).HasMaxLength(ObservationFilterTypes.MaxLength).IsUnicode(false);
        });

        modelBuilder.Entity<ObservationEntityIndex>(entity =>
        {
            entity.HasKey(e => new { e.ObservationId, e.EntityTypeId, e.EntityId });
            entity.ToTable("ObservationEntityIndex");

            // Indeks for filtrert telling: dekker (EntityTypeId, EntityId) pluss vanlige filterkolonner
            entity.HasIndex(e => new { e.EntityTypeId, e.EntityId, e.TaxonGroupId, e.CategoryId })
                .HasDatabaseName("IX_ObservationEntityIndex_EntityLookup");
            entity.HasIndex(e => new { e.EntityTypeId, e.EntityId, e.AlienSpeciesCategoryId })
                .HasDatabaseName("IX_OEI_AreaAlienSpeciesCategory")
                .HasFilter("[AlienSpeciesCategoryId] IS NOT NULL")
                .IncludeProperties(e => new { e.DateTimeCollected, e.ObservationId })
                .IsCreatedOnline();

            // Listevisningen med områdefilter leser hvert område nyeste først og stopper når
            // siden er full, se SearchRepository.GetAreaFilteredObservationIdsAsync. Uten denne
            // skanner hver områdegren columnstore, målt til 140-200 ms per gren.
            //
            // Artsgruppe og kategori er med, fordi et sjeldent filter ellers leser hele området med
            // et oppslag per rad: målt 0,8-1,0 s for 14 kommuner med sommerfugler eller kritisk
            // truede. HiddenByAnnotation er med fordi standardfilteret alltid sjekker den.
            //
            // INGEN IsCreatedOnline() PÅ DISSE TO, og det er et bevisst valg.
            //
            // Begge hadde den. `ONLINE = ON` finnes for å legge en indeks på en tabell som
            // ALT har data og trafikk, uten å låse den — og det er ikke tilfellet her:
            // indeksene opprettes av InitialBaseline, på tomme tabeller, før en eneste rad
            // er importert. Flagget hadde altså ingen virkning.
            //
            // Og det kostet. ONLINE krever Enterprise; Developer- og Standard-edisjon
            // svarer «Online index operations can only be performed in Enterprise edition»
            // (Msg 1712). Azure SQL takler det, men ingen kunne bygge en tom database
            // lokalt eller i CI. Det ble synlig først da baselinen gjorde det MULIG å bygge
            // fra tom base — før det kunne kjeden ikke det uansett.
            //
            // Legges en av dem senere på en base i drift, hører flagget i DEN migrasjonen,
            // ikke i modellen.
            //
            // NÅ DEKKENDE FOR listview-search, OG HVORFOR DET MÅTTE TIL
            // Listevisningen kjører én gren per områdevalg. Spørringen filtrerer på sju kolonner;
            // med bare tre av dem i indeksen måtte de fire andre slås opp, og no-row-goal sendte
            // hver gren til columnstore i stedet. Det er riktig for ETT område, men skalerer ikke
            // med antall: målt 26.11.2026 over tre runder hver vei, reise:alt-paa-en-gang gikk fra
            // 60 columnstore-skanninger og 1 984-2 207 ms til 30 seeks og 98-101 ms. Tjue ganger.
            // reise:kartlegging 1 209-1 302 → 89-93 ms. Femten kontrollcase i samme lag flate.
            //
            // KOORDINATPRESISJON ER DEN AVGJØRENDE, OG DEN KOSTER NOE
            // En variant med de tre andre, uten koordinatpresisjon, ble målt til 2 049-2 258 ms —
            // altså identisk med å ikke ha indeksen. Uten den er indeksen ikke dekkende, og hele
            // gevinsten faller bort. Det er alt eller ingenting.
            //
            // PRISEN, OG AT DEN ER AKSEPTERT
            // Kommentaren her advarte før mot nettopp dette: med koordinatpresisjon dekker
            // indeksen også kartets tellinger, og optimizeren kan velge den framfor columnstore.
            // Det er reelt — reise:marin AreaCounts 5 → 104 ms — og over hele matrisen blir
            // LocationCount 1,10× og AreaCounts 1,07×.
            //
            // Det ble forsøkt løst ved å tvinge tellingene til columnstore uansett filter. Full
            // suite 26.11.2026: 1 702 regresjoner mot 85 forbedringer, LocationCount 2,54×,
            // ObservationImages 1,83× med null forbedringer. Forkastet — se
            // ComputeFilteredAreaCounts i SearchRepository for tallene.
            //
            // Avveiningen er altså tatt med åpne øyne: 117 case ble over 200 ms tregere og 109
            // ble over 200 ms raskere, netto -5,9 s over 11 656 målinger. Gevinsten er
            // konsentrert i få, svært tunge søk; kostnaden spredt over flere kartoppslag,
            // tyngst på Locations/oslo og -trondheim.
            //
            // LocationId er fortsatt ikke med. Den ble målt separat (349 MB, ingen gevinst for
            // listevisningen) og hører i IX_OEI_Columnstore, der den er.
            entity.HasIndex(e => new { e.EntityTypeId, e.EntityId, e.DateTimeCollected, e.ObservationId })
                .HasDatabaseName("IX_OEI_AreaListView")
                .IsDescending(false, false, true, true)
                .IncludeProperties(e => new
                {
                    e.TaxonGroupId,
                    e.CategoryId,
                    e.HiddenByAnnotation,
                    e.OrderTaxonId,
                    e.InstitutionOrgId,
                    e.BasisOfRecordId,
                    e.CoordinatePrecisionInMeters,
                })
                .UseDataCompression(DataCompressionType.Page);

            // Galleriet leser bare funn med mediefiler, rundt 6 % av radene. Med et sjeldent
            // filter i tillegg leste hver områdegren i IX_OEI_AreaListView hele området med et
            // oppslag per rad: målt 1,0-1,2 s per kommune for kritisk truede med bilder. Her
            // ligger bare radene med mediefiler, og kategori, artsgruppe og skjulte funn sjekkes
            // uten oppslag.
            entity.HasIndex(e => new { e.EntityTypeId, e.EntityId, e.DateTimeCollected, e.ObservationId }, "IX_OEI_MediaListView")
                .IsDescending(false, false, true, true)
                .HasFilter("[HasMediaFiles] = 1")
                .IncludeProperties(e => new { e.CategoryId, e.TaxonGroupId, e.HiddenByAnnotation })
                .UseDataCompression(DataCompressionType.Page);

            // Taksonkolonnene (SpeciesTaxonId, GenusTaxonId, FamilyTaxonId, OrderTaxonId)
            // har bevisst ingen rowstore-indekser — de betjenes av columnstore-indeksen
            // IX_OEI_Columnstore. Målinger viste at b-tre-indekser på disse kolonnene
            // gjorde spørringene tregere. Columnstore-indeksen opprettes i
            // migrasjon 20260820140154 (EF Core modellerer ikke columnstore).
            //
            // Det samme gjelder CompleteFilter-kolonnene InstitutionOrgId,
            // DatasetOrgId og BehaviorId: alle tre er lavselektive og betjenes av
            // columnstore. Ikke legg dem til i IX_ObservationEntityIndex_EntityLookup.
            //
            // ChangedByAnnotation og Sensitive følger samme regel. Merk at de er
            // selektive på Observation — der har de hver sin filtrerte indeks — men
            // her er spørringen en aggregering over hele området, ikke et TOP-10
            // oppslag, og da er det skannehastigheten som teller. Columnstore.
        });

        // -------------------------------------------------------------------
        // Områdebuffer — forhåndsberegnede antall per filter
        //
        // Klyngenøklene speiler oppslagsretningen nøyaktig: dimensjon og bøtte
        // først, utdatacellen sist. Et oppslag blir dermed ett sammenhengende
        // rekkeviddesøk, og intervalldimensjonene (periode, koordpresisjon) får
        // bøtteintervallet sitt langs nøkkelen i stedet for som restledd.
        //
        // Sidekomprimering settes i migrasjonen — EF Core har ingen parameter for
        // DATA_COMPRESSION. Uten den er toernivået ~0,9 GB.
        // -------------------------------------------------------------------
        modelBuilder.Entity<AreaCountCacheLevel1>(entity =>
        {
            entity.HasKey(e => new { e.DimensionId, e.BucketId, e.EntityTypeId, e.EntityId, e.Mask });
            entity.ToTable("AreaCountCacheLevel1");
        });

        modelBuilder.Entity<AreaCountCacheLevel2>(entity =>
        {
            entity.HasKey(e => new { e.DimensionPairId, e.BucketA, e.BucketB, e.EntityTypeId, e.EntityId, e.Mask });
            entity.ToTable("AreaCountCacheLevel2");
        });

        modelBuilder.Entity<AreaCountCacheBucketMember>(entity =>
        {
            // (DimensionId, MemberId, BucketId), ikke (DimensionId, BucketId, MemberId):
            // oppslaget går alltid «gitt verneområde 575, hvilke bøtter inneholder det».
            entity.HasKey(e => new { e.DimensionId, e.MemberId, e.BucketId });
            entity.ToTable("AreaCountCacheBucketMember");
        });

        modelBuilder.Entity<AreaCountCacheState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.ToTable("AreaCountCacheState");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Status).HasMaxLength(16).IsRequired();
        });

        // -------------------------------------------------------------------
        // Fasett-buffer — forhåndsberegnede antall per filtervalg
        //
        // Samme tabeller som områdebufferen, men uten utdatacellen: dette er
        // «antall per bøtte i én dimensjon» i stedet for «antall per område».
        // Bøttene, maskene, dimensjons-id-ene og pargruppe-id-ene er delt, se
        // FacetCountCacheDimensions.
        //
        // Nøkkelrekkefølgen speiler områdebufferens, masken sist. Oppslaget uten
        // bool-filter summerer over maskene for samme bøtte, og de ligger da
        // sammenhengende; med bool-filter er predikatet (Mask & Care) == Want,
        // altså et restledd uansett hvor kolonnen står.
        //
        // Bare toernivået komprimeres. Null- og ettnivået er 32 og ~69 000 rader —
        // der koster komprimering bare CPU.
        // -------------------------------------------------------------------
        modelBuilder.Entity<FacetCountCacheLevel0>(entity =>
        {
            entity.HasKey(e => e.Mask);
            entity.ToTable("FacetCountCacheLevel0");
            entity.Property(e => e.Mask).ValueGeneratedNever();
        });

        modelBuilder.Entity<FacetCountCacheLevel1>(entity =>
        {
            entity.HasKey(e => new { e.DimensionId, e.BucketId, e.Mask });
            entity.ToTable("FacetCountCacheLevel1");
        });

        modelBuilder.Entity<FacetCountCacheLevel2>(entity =>
        {
            entity.HasKey(e => new { e.DimensionPairId, e.BucketA, e.BucketB, e.Mask });
            entity.ToTable("FacetCountCacheLevel2");
        });

        modelBuilder.Entity<FacetCountCacheSpecies>(entity =>
        {
            entity.HasKey(e => new { e.DimensionId, e.BucketId, e.SpeciesTaxonId, e.CategoryId, e.Mask });
            entity.ToTable("FacetCountCacheSpecies");
        });

        modelBuilder.Entity<FacetCountCacheState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.ToTable("FacetCountCacheState");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Status).HasMaxLength(16).IsRequired();
        });

        // -------------------------------------------------------------------
        // Lokasjonsbuffer — ferdig talte lokasjoner per filter
        //
        // Klyngenøkkelen speiler oppslaget: dimensjon og bøtte først, deretter
        // kartutsnittet. Utsnittet er det som snevrer mest inn — Oslo-utsnittet
        // er 185 x 103 km av et land på 2500 km — så East og North må ligge
        // langs nøkkelen og ikke som restledd.
        //
        // LocationId står SIST i nøkkelen, ikke tidligere. Den er bare med for
        // å gjøre nøkkelen unik og for å ha en deterministisk tiebreaker; den
        // er aldri det det søkes på.
        //
        // Sidekomprimering settes i migrasjonen — EF Core har ingen parameter
        // for DATA_COMPRESSION. Uten den er tabellen anslagsvis tre ganger så
        // stor: AreaCountCacheLevel2 måler 26,4 byte per rad med komprimering.
        // -------------------------------------------------------------------
        modelBuilder.Entity<LocationCountCacheLevel1>(entity =>
        {
            entity.HasKey(e => new { e.DimensionId, e.BucketId, e.East, e.North, e.LocationId, e.Mask });
            entity.ToTable("LocationCountCacheLevel1");
        });

        modelBuilder.Entity<LocationCountCacheState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.ToTable("LocationCountCacheState");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Status).HasMaxLength(16).IsRequired();
        });

        // Se LocationListStore. Ingen fremmednøkkel: ryddingen sletter listeraden først og
        // radene etterpå, i porsjoner.
        modelBuilder.Entity<LocationList>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.ToTable("LocationLists");
            entity.Property(e => e.Hash).HasMaxLength(32).IsFixedLength();
            entity.HasIndex(e => e.Hash).IsUnique();
        });

        modelBuilder.Entity<LocationListEntry>(entity =>
        {
            entity.HasKey(e => new { e.ListId, e.LocationId });
            entity.ToTable("LocationListEntries");
        });

        modelBuilder.Entity<ObservationProject>(entity =>
        {
            entity.HasKey(e => new { e.ObservationId, e.ProjectOrgId });
            entity.ToTable("ObservationProject");

            // Filterretningen: seek på datasett, få ObservationId-er ut. PK-en dekker
            // motsatt retning (finn datasettene til én observasjon).
            entity.HasIndex(e => new { e.ProjectOrgId, e.ObservationId })
                .HasDatabaseName("IX_ObservationProject_Project");

            entity.HasOne<Observation>()
                .WithMany()
                .HasForeignKey(e => e.ObservationId)
                .HasConstraintName("FK_ObservationProject_Observation");

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.ProjectOrgId)
                .HasConstraintName("FK_ObservationProject_Organization")
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Nøkkelen leder med AreaId, så filteret blir ett rekkeviddesøk per område.
        modelBuilder.Entity<HistoricalAreaLocation>(entity =>
        {
            entity.HasKey(e => new { e.AreaId, e.LocationId });
            entity.ToTable("HistoricalAreaLocation");
        });

        modelBuilder.Entity<ObservationTaxonHierarchy>(entity =>
        {
            entity.HasKey(e => e.ObservationId);
            entity.Property(e => e.ObservationId).ValueGeneratedNever();
            entity.ToTable("ObservationTaxonHierarchy");

            entity.HasIndex(e => e.KingdomTaxonId).HasDatabaseName("IX_OTH_Kingdom").HasFilter("[KingdomTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubkingdomTaxonId).HasDatabaseName("IX_OTH_Subkingdom").HasFilter("[SubkingdomTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.PhylumTaxonId).HasDatabaseName("IX_OTH_Phylum").HasFilter("[PhylumTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubphylumTaxonId).HasDatabaseName("IX_OTH_Subphylum").HasFilter("[SubphylumTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SuperclassTaxonId).HasDatabaseName("IX_OTH_Superclass").HasFilter("[SuperclassTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.ClassTaxonId).HasDatabaseName("IX_OTH_Class").HasFilter("[ClassTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubclassTaxonId).HasDatabaseName("IX_OTH_Subclass").HasFilter("[SubclassTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.InfraclassTaxonId).HasDatabaseName("IX_OTH_Infraclass").HasFilter("[InfraclassTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.CohortTaxonId).HasDatabaseName("IX_OTH_Cohort").HasFilter("[CohortTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SuperorderTaxonId).HasDatabaseName("IX_OTH_Superorder").HasFilter("[SuperorderTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.OrderTaxonId).HasDatabaseName("IX_OTH_Order").HasFilter("[OrderTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SuborderTaxonId).HasDatabaseName("IX_OTH_Suborder").HasFilter("[SuborderTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.InfraorderTaxonId).HasDatabaseName("IX_OTH_Infraorder").HasFilter("[InfraorderTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SuperfamilyTaxonId).HasDatabaseName("IX_OTH_Superfamily").HasFilter("[SuperfamilyTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.FamilyTaxonId).HasDatabaseName("IX_OTH_Family").HasFilter("[FamilyTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubfamilyTaxonId).HasDatabaseName("IX_OTH_Subfamily").HasFilter("[SubfamilyTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.TribeTaxonId).HasDatabaseName("IX_OTH_Tribe").HasFilter("[TribeTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubtribeTaxonId).HasDatabaseName("IX_OTH_Subtribe").HasFilter("[SubtribeTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.GenusTaxonId).HasDatabaseName("IX_OTH_Genus").HasFilter("[GenusTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubgenusTaxonId).HasDatabaseName("IX_OTH_Subgenus").HasFilter("[SubgenusTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SectionTaxonId).HasDatabaseName("IX_OTH_Section").HasFilter("[SectionTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SpeciesTaxonId).HasDatabaseName("IX_OTH_Species").HasFilter("[SpeciesTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.SubspeciesTaxonId).HasDatabaseName("IX_OTH_Subspecies").HasFilter("[SubspeciesTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.VarietyTaxonId).HasDatabaseName("IX_OTH_Variety").HasFilter("[VarietyTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.FormTaxonId).HasDatabaseName("IX_OTH_Form").HasFilter("[FormTaxonId] IS NOT NULL");
            entity.HasIndex(e => e.NotSetTaxonId).HasDatabaseName("IX_OTH_NotSet").HasFilter("[NotSetTaxonId] IS NOT NULL");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new ObservationSearchIndexConfiguration());
    }
}
