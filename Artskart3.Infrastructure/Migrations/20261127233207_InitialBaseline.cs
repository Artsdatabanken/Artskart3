using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <inheritdoc />
public partial class InitialBaseline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "__MigrationHistory",
            columns: table => new
            {
                MigrationId = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                ContextKey = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                Model = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                ProductVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.__MigrationHistory", x => new { x.MigrationId, x.ContextKey });
            });

        migrationBuilder.CreateTable(
            name: "AnonymousExportSession",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TokenHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AnonymousExportSession", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AreaCountCacheBucketMember",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                MemberId = table.Column<int>(type: "int", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AreaCountCacheBucketMember", x => new { x.DimensionId, x.MemberId, x.BucketId });
            });

        migrationBuilder.CreateTable(
            name: "AreaCountCacheLevel1",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false),
                EntityTypeId = table.Column<int>(type: "int", nullable: false),
                EntityId = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AreaCountCacheLevel1", x => new { x.DimensionId, x.BucketId, x.EntityTypeId, x.EntityId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "AreaCountCacheLevel2",
            columns: table => new
            {
                DimensionPairId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketA = table.Column<int>(type: "int", nullable: false),
                BucketB = table.Column<int>(type: "int", nullable: false),
                EntityTypeId = table.Column<int>(type: "int", nullable: false),
                EntityId = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AreaCountCacheLevel2", x => new { x.DimensionPairId, x.BucketA, x.BucketB, x.EntityTypeId, x.EntityId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "AreaCountCacheState",
            columns: table => new
            {
                Id = table.Column<byte>(type: "tinyint", nullable: false),
                SchemaVersion = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                BuiltAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                SourceRows = table.Column<long>(type: "bigint", nullable: true),
                DurationSeconds = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AreaCountCacheState", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AreaType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                IsRequired = table.Column<bool>(type: "bit", nullable: false),
                CategoryName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.AreaType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "BasisOfRecord",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                Description = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                Variants = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.BasisOfRecord", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Behavior",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                Variants = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Behavior", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CategoryType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.CategoryType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CommandLog",
            columns: table => new
            {
                ID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                DatabaseName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                SchemaName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                ObjectName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                ObjectType = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                IndexName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                IndexType = table.Column<byte>(type: "tinyint", nullable: true),
                StatisticsName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                PartitionNumber = table.Column<int>(type: "int", nullable: true),
                ExtendedInfo = table.Column<string>(type: "xml", nullable: true),
                Command = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CommandType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                StartTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                EndTime = table.Column<DateTime>(type: "datetime2", nullable: true),
                ErrorNumber = table.Column<int>(type: "int", nullable: true),
                ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CommandLog", x => x.ID);
            });

        migrationBuilder.CreateTable(
            name: "CsvExportJob",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                FilterJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                SelectedColumns = table.Column<string>(type: "nvarchar(max)", nullable: false),
                TotalRows = table.Column<int>(type: "int", nullable: false),
                RowsProcessed = table.Column<int>(type: "int", nullable: false),
                BlobPath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ExcelBlobPath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                FileSize = table.Column<long>(type: "bigint", nullable: false),
                StartedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                ErrorMessage = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CsvExportJob", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DataSource",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RemoteDataSourceType = table.Column<int>(type: "int", nullable: false),
                RecordsBatchSize = table.Column<int>(type: "int", nullable: false),
                RemoteDataSourceV = table.Column<int>(type: "int", nullable: false),
                RemoteDataSourceAdress = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                GbifIptArchiveName = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                IsEditedNameOrNotes = table.Column<bool>(type: "bit", nullable: false),
                NonValidOccuranceIds = table.Column<bool>(type: "bit", nullable: false),
                GbifApiQuery = table.Column<string>(type: "nvarchar(max)", nullable: true),
                HarvestPropertyOverrides = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ImportPropertyOverrides = table.Column<string>(type: "nvarchar(max)", nullable: true),
                UpdateFrequencyInDays = table.Column<int>(type: "int", nullable: false),
                GbifDataSetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GbifDoi = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                GbifPublisherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                IsSensitive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataSource", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DeletedItem",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RecordId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                TimeStamp = table.Column<DateTime>(type: "datetime", nullable: false),
                ReplicationId = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.DeletedItem", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FAB4Exclude",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.FAB4Exclude", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel0",
            columns: table => new
            {
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel0", x => x.Mask);
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel1",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel1", x => new { x.DimensionId, x.BucketId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheLevel2",
            columns: table => new
            {
                DimensionPairId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketA = table.Column<int>(type: "int", nullable: false),
                BucketB = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheLevel2", x => new { x.DimensionPairId, x.BucketA, x.BucketB, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheSpecies",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false),
                SpeciesTaxonId = table.Column<int>(type: "int", nullable: false),
                CategoryId = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheSpecies", x => new { x.DimensionId, x.BucketId, x.SpeciesTaxonId, x.CategoryId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "FacetCountCacheState",
            columns: table => new
            {
                Id = table.Column<byte>(type: "tinyint", nullable: false),
                SchemaVersion = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                BuiltAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                SourceRows = table.Column<long>(type: "bigint", nullable: true),
                DurationSeconds = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FacetCountCacheState", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Filter",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                SerializedFilter = table.Column<string>(type: "nvarchar(3700)", maxLength: 3700, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Filter", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FilterUsage",
            columns: table => new
            {
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                FilterTypes = table.Column<string>(type: "varchar(400)", unicode: false, maxLength: 400, nullable: false),
                AppliedCount = table.Column<int>(type: "int", nullable: false),
                UsedCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FilterUsage", x => new { x.Day, x.FilterTypes });
            });

        migrationBuilder.CreateTable(
            name: "geometry_columns",
            columns: table => new
            {
                f_table_catalog = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                f_table_schema = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                f_table_name = table.Column<string>(type: "varchar(256)", unicode: false, maxLength: 256, nullable: false),
                f_geometry_column = table.Column<string>(type: "varchar(256)", unicode: false, maxLength: 256, nullable: false),
                coord_dimension = table.Column<int>(type: "int", nullable: false),
                srid = table.Column<int>(type: "int", nullable: false),
                geometry_type = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                Id = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("geometry_columns_pk", x => new { x.f_table_catalog, x.f_table_schema, x.f_table_name, x.f_geometry_column });
            });

        migrationBuilder.CreateTable(
            name: "HistoricalAreaLocation",
            columns: table => new
            {
                AreaId = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HistoricalAreaLocation", x => new { x.AreaId, x.LocationId });
            });

        migrationBuilder.CreateTable(
            name: "ImportLog",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Timestamp = table.Column<DateTime>(type: "datetime2", nullable: false),
                TimestampFinished = table.Column<DateTime>(type: "datetime2", nullable: false),
                Runtime = table.Column<double>(type: "float", nullable: false),
                SumRecordsProcessed = table.Column<int>(type: "int", nullable: false),
                SumNewRecordsImported = table.Column<int>(type: "int", nullable: false),
                SumUpdatedRecords = table.Column<int>(type: "int", nullable: false),
                SumRecordsRejected = table.Column<int>(type: "int", nullable: false),
                SumRecordsDeleted = table.Column<int>(type: "int", nullable: false),
                SerializedObject = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Mode_Command = table.Column<int>(type: "int", nullable: false),
                Mode_ProcessMode = table.Column<int>(type: "int", nullable: false),
                Mode_PartitionYear = table.Column<int>(type: "int", nullable: false),
                Mode_FilePath = table.Column<string>(type: "nvarchar(max)", nullable: true),
                Mode_Dataset = table.Column<string>(type: "nvarchar(max)", nullable: true),
                Mode_SensitiveRecords = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ImportLog", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ImportNotification",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Timestamp = table.Column<DateTime>(type: "datetime2", nullable: false),
                Subject = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Severity = table.Column<int>(type: "int", nullable: false),
                SeverityDescription = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ImportNotification", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ImportProgress",
            columns: table => new
            {
                NodeId = table.Column<int>(type: "int", nullable: false),
                LastCacheRowId = table.Column<int>(type: "int", nullable: false),
                LastTrackInfoDateImported = table.Column<DateTime>(type: "datetime2", nullable: true),
                Round = table.Column<int>(type: "int", nullable: false),
                Observations = table.Column<int>(type: "int", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ImportProgress", x => x.NodeId);
            });

        migrationBuilder.CreateTable(
            name: "ImportState",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(max)", nullable: true),
                UpdateMode = table.Column<int>(type: "int", nullable: false),
                ReportedLastTrackDateInCache = table.Column<DateTime>(type: "datetime2", nullable: false),
                ReportedTotalNumberOfRecordsInCache = table.Column<int>(type: "int", nullable: false),
                ImportedNumberOfRecords = table.Column<int>(type: "int", nullable: false),
                RejectedNumberOfRecords = table.Column<int>(type: "int", nullable: false),
                DateLastProcessed = table.Column<DateTime>(type: "datetime2", nullable: false),
                DateLastProcessedWithChangeInRecords = table.Column<DateTime>(type: "datetime2", nullable: false),
                DateLastProcessedFinished = table.Column<DateTime>(type: "datetime2", nullable: false),
                TrackDateOfLastRecordProcessed = table.Column<DateTime>(type: "datetime2", nullable: false),
                LastRecordDateLastModified = table.Column<DateTime>(type: "datetime2", nullable: false),
                LastRecordImportedCatalogNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                LastProcessResult = table.Column<string>(type: "nvarchar(max)", nullable: true),
                FailCount = table.Column<int>(type: "int", nullable: true),
                Doi = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                GbifDataSetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ImportState", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Location",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                LookupId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                Latitude = table.Column<double>(type: "float", nullable: true),
                Longitude = table.Column<double>(type: "float", nullable: true),
                CoordinatePrecision = table.Column<int>(type: "int", nullable: true),
                East = table.Column<int>(type: "int", nullable: false),
                North = table.Column<int>(type: "int", nullable: false),
                Locality = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                TimeStamp = table.Column<DateTime>(type: "datetime", nullable: false),
                NodeId = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                Geometry = table.Column<Geometry>(type: "geometry", nullable: true),
                GeometryTypeId = table.Column<byte>(type: "tinyint", nullable: false, computedColumnSql: "CAST(CASE [Geometry].STGeometryType()\n    WHEN 'Point'              THEN 1\n    WHEN 'Polygon'            THEN 2\n    WHEN 'MultiPolygon'       THEN 3\n    WHEN 'LineString'         THEN 4\n    WHEN 'MultiLineString'    THEN 5\n    WHEN 'GeometryCollection' THEN 6\n    ELSE 0\nEND AS TINYINT)", stored: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Location", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "LocationCountCacheLevel1",
            columns: table => new
            {
                DimensionId = table.Column<byte>(type: "tinyint", nullable: false),
                BucketId = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<int>(type: "int", nullable: false),
                East = table.Column<int>(type: "int", nullable: false),
                North = table.Column<int>(type: "int", nullable: false),
                Mask = table.Column<byte>(type: "tinyint", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: false),
                MinRegistrationStatusId = table.Column<byte>(type: "tinyint", nullable: false),
                MaxRegistrationStatusId = table.Column<byte>(type: "tinyint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationCountCacheLevel1", x => new { x.DimensionId, x.BucketId, x.East, x.North, x.LocationId, x.Mask });
            });

        migrationBuilder.CreateTable(
            name: "LocationCountCacheState",
            columns: table => new
            {
                Id = table.Column<byte>(type: "tinyint", nullable: false),
                SchemaVersion = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                BuiltAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                SourceRows = table.Column<long>(type: "bigint", nullable: true),
                DurationSeconds = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationCountCacheState", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "LocationListEntries",
            columns: table => new
            {
                ListId = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationListEntries", x => new { x.ListId, x.LocationId });
            });

        migrationBuilder.CreateTable(
            name: "LocationLists",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Hash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                LocationCount = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                LastUsedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationLists", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "MapLayer",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 100),
                Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Url = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Layers = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Format = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Version = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Attribution = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                MinScaleDenominator = table.Column<double>(type: "float", nullable: true),
                MaxScaleDenominator = table.Column<double>(type: "float", nullable: true),
                UseSingleImage = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                RetryAfterSeconds = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                Opacity = table.Column<double>(type: "float", nullable: false, defaultValue: 1.0),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapLayer", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Maskeringsruter_16x16km",
            columns: table => new
            {
                OBJECTID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                KRITERIUM_MASKERINGSRUTE = table.Column<int>(type: "int", nullable: true),
                RUTEID = table.Column<string>(type: "char(50)", unicode: false, fixedLength: true, maxLength: 50, nullable: true),
                SHAPE = table.Column<Geometry>(type: "geometry", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Maskeringsruter_16x16km", x => x.OBJECTID);
            });

        migrationBuilder.CreateTable(
            name: "Maskeringsruter_4x4km",
            columns: table => new
            {
                OBJECTID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                KRITERIUM_MASKERINGSRUTE = table.Column<int>(type: "int", nullable: true),
                RUTEID = table.Column<string>(type: "char(50)", unicode: false, fixedLength: true, maxLength: 50, nullable: true),
                SHAPE = table.Column<Geometry>(type: "geometry", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Maskeringsruter_4x4km", x => x.OBJECTID);
            });

        migrationBuilder.CreateTable(
            name: "Maskeringsruter_8x8km",
            columns: table => new
            {
                OBJECTID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                KRITERIUM_MASKERINGSRUTE = table.Column<int>(type: "int", nullable: true),
                RUTEID = table.Column<string>(type: "char(50)", unicode: false, fixedLength: true, maxLength: 50, nullable: true),
                SHAPE = table.Column<Geometry>(type: "geometry", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Maskeringsruter_8x8km", x => x.OBJECTID);
            });

        migrationBuilder.CreateTable(
            name: "MediaFileType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                MediaTypeName = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                MimeType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.MediaFileType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AlertType = table.Column<int>(type: "int", nullable: false),
                Heading = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PublishFrom = table.Column<DateTime>(type: "datetime2", nullable: true),
                PublishUntil = table.Column<DateTime>(type: "datetime2", nullable: true),
                EventStart = table.Column<DateTime>(type: "datetime2", nullable: true),
                EventEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                CanClose = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notifications", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ObservationEntityIndex",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                EntityTypeId = table.Column<int>(type: "int", nullable: false),
                EntityId = table.Column<int>(type: "int", nullable: false),
                TaxonGroupId = table.Column<int>(type: "int", nullable: false),
                CategoryId = table.Column<int>(type: "int", nullable: true),
                BasisOfRecordId = table.Column<int>(type: "int", nullable: false),
                CoordinatePrecisionInMeters = table.Column<int>(type: "int", nullable: true),
                MonthCollected = table.Column<byte>(type: "tinyint", nullable: true),
                LocationId = table.Column<int>(type: "int", nullable: true),
                DateTimeCollected = table.Column<DateTime>(type: "datetime2", nullable: true),
                RegistrationStatusId = table.Column<byte>(type: "tinyint", nullable: false),
                HasMediaFiles = table.Column<bool>(type: "bit", nullable: false),
                SpeciesTaxonId = table.Column<int>(type: "int", nullable: true),
                GenusTaxonId = table.Column<int>(type: "int", nullable: true),
                FamilyTaxonId = table.Column<int>(type: "int", nullable: true),
                OrderTaxonId = table.Column<int>(type: "int", nullable: true),
                InstitutionOrgId = table.Column<int>(type: "int", nullable: true),
                DatasetOrgId = table.Column<int>(type: "int", nullable: true),
                BehaviorId = table.Column<byte>(type: "tinyint", nullable: true),
                ChangedByAnnotation = table.Column<bool>(type: "bit", nullable: false),
                HiddenByAnnotation = table.Column<bool>(type: "bit", nullable: false),
                Sensitive = table.Column<bool>(type: "bit", nullable: false),
                UncertainIdentification = table.Column<bool>(type: "bit", nullable: false),
                Introduced = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ObservationEntityIndex", x => new { x.ObservationId, x.EntityTypeId, x.EntityId });
            });

        migrationBuilder.CreateTable(
            name: "ObservationQualityType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationQualityType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ObservationTaxonHierarchy",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                KingdomTaxonId = table.Column<int>(type: "int", nullable: true),
                SubkingdomTaxonId = table.Column<int>(type: "int", nullable: true),
                PhylumTaxonId = table.Column<int>(type: "int", nullable: true),
                SubphylumTaxonId = table.Column<int>(type: "int", nullable: true),
                SuperclassTaxonId = table.Column<int>(type: "int", nullable: true),
                ClassTaxonId = table.Column<int>(type: "int", nullable: true),
                SubclassTaxonId = table.Column<int>(type: "int", nullable: true),
                InfraclassTaxonId = table.Column<int>(type: "int", nullable: true),
                CohortTaxonId = table.Column<int>(type: "int", nullable: true),
                SuperorderTaxonId = table.Column<int>(type: "int", nullable: true),
                OrderTaxonId = table.Column<int>(type: "int", nullable: true),
                SuborderTaxonId = table.Column<int>(type: "int", nullable: true),
                InfraorderTaxonId = table.Column<int>(type: "int", nullable: true),
                SuperfamilyTaxonId = table.Column<int>(type: "int", nullable: true),
                FamilyTaxonId = table.Column<int>(type: "int", nullable: true),
                SubfamilyTaxonId = table.Column<int>(type: "int", nullable: true),
                TribeTaxonId = table.Column<int>(type: "int", nullable: true),
                SubtribeTaxonId = table.Column<int>(type: "int", nullable: true),
                GenusTaxonId = table.Column<int>(type: "int", nullable: true),
                SubgenusTaxonId = table.Column<int>(type: "int", nullable: true),
                SectionTaxonId = table.Column<int>(type: "int", nullable: true),
                SpeciesTaxonId = table.Column<int>(type: "int", nullable: true),
                SubspeciesTaxonId = table.Column<int>(type: "int", nullable: true),
                VarietyTaxonId = table.Column<int>(type: "int", nullable: true),
                FormTaxonId = table.Column<int>(type: "int", nullable: true),
                NotSetTaxonId = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ObservationTaxonHierarchy", x => x.ObservationId);
            });

        migrationBuilder.CreateTable(
            name: "OrganizationType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Description = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.OrganizationType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ProcessSourceDataResult",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SourceDataId = table.Column<int>(type: "int", nullable: false),
                TimeStampStarted = table.Column<DateTime>(type: "datetime2", nullable: false),
                TimeStampFinished = table.Column<DateTime>(type: "datetime2", nullable: false),
                SingleDatabaseResult = table.Column<int>(type: "int", nullable: false),
                ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ProcessedRecordsCount = table.Column<int>(type: "int", nullable: false),
                NewImportedRecordsCount = table.Column<int>(type: "int", nullable: false),
                RejectedRecordsCount = table.Column<int>(type: "int", nullable: false),
                WarningRecordsCount = table.Column<int>(type: "int", nullable: false),
                DeletedRecordsCount = table.Column<int>(type: "int", nullable: false),
                SerializedObject = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ProcessSourceDataResult", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ProsessEngineHistory",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                PublishDate = table.Column<DateTime>(type: "datetime", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ProsessEngineHistory", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RecordNotificationType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.RecordNotificationType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RecordValidationType",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.RecordValidationType", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RejectedRecord",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Gid = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                SourceDataId = table.Column<int>(type: "int", nullable: false),
                RecordId = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                DatetimeRecordProsessed = table.Column<DateTime>(type: "datetime2", nullable: false),
                TentativId = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                InstitutionCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CollectionCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.RejectedRecord", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ReprocessQueue",
            columns: table => new
            {
                NodeId = table.Column<int>(type: "int", nullable: false),
                ProxyId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                QueuedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ReprocessQueue", x => new { x.NodeId, x.ProxyId });
            });

        migrationBuilder.CreateTable(
            name: "SavedFilter",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                FilterJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                MinX = table.Column<double>(type: "float", nullable: true),
                MinY = table.Column<double>(type: "float", nullable: true),
                MaxX = table.Column<double>(type: "float", nullable: true),
                MaxY = table.Column<double>(type: "float", nullable: true),
                IsDefault = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SavedFilter", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SlowQueryLog",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Endpoint = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                QueryTimeMs = table.Column<long>(type: "bigint", nullable: false),
                ThresholdMs = table.Column<long>(type: "bigint", nullable: false),
                RequestPath = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                RequestBody = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                FilterTypes = table.Column<string>(type: "varchar(400)", unicode: false, maxLength: 400, nullable: true),
                Cancelled = table.Column<bool>(type: "bit", nullable: false),
                OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "GETUTCDATE()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SlowQueryLog", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "spatial_ref_sys",
            columns: table => new
            {
                srid = table.Column<int>(type: "int", nullable: false),
                auth_name = table.Column<string>(type: "varchar(256)", unicode: false, maxLength: 256, nullable: true),
                auth_srid = table.Column<int>(type: "int", nullable: true),
                srtext = table.Column<string>(type: "varchar(2048)", unicode: false, maxLength: 2048, nullable: true),
                proj4text = table.Column<string>(type: "varchar(2048)", unicode: false, maxLength: 2048, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK__spatial___36B11BD5A2397CD6", x => x.srid);
            });

        migrationBuilder.CreateTable(
            name: "Tag",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Tag", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TaxonGroup",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(75)", maxLength: 75, nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonGroup", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TaxonomyState",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                LastEventProcessedTimeStamp = table.Column<DateTime>(type: "datetime", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonomyState", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TaxonRank",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(25)", maxLength: 25, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonRank", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Area",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                DocumentId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Fid = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AreaTypeId = table.Column<int>(type: "int", nullable: false),
                ZoomLevel = table.Column<int>(type: "int", nullable: false),
                ParentFid = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                SyncDateTime = table.Column<DateTime>(type: "datetime", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                Bbox = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                TimeStamp = table.Column<DateTime>(type: "datetime", nullable: false, defaultValue: new DateTime(1900, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified)),
                IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                WktPolygon = table.Column<Geometry>(type: "geometry", nullable: true),
                Centroid = table.Column<Geometry>(type: "geometry", nullable: true, computedColumnSql: "([WktPolygon].[STCentroid]())", stored: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Area", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.Area_dbo.AreaType_AreaTypeID",
                    column: x => x.AreaTypeId,
                    principalTable: "AreaType",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Category",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Code = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                CategoryTypeId = table.Column<int>(type: "int", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Category", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.Category_dbo.CategoryType_CategoryTypeId",
                    column: x => x.CategoryTypeId,
                    principalTable: "CategoryType",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Organization",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ParentId = table.Column<int>(type: "int", nullable: true),
                ExternalId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Name = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                OrganizationTypeId = table.Column<int>(type: "int", nullable: false),
                DateCreated = table.Column<DateTime>(type: "datetime", nullable: false),
                DateModified = table.Column<DateTime>(type: "datetime", nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                SourceDatasetId = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Organization", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.Organization_dbo.OrganizationType_OrganizationTypeId",
                    column: x => x.OrganizationTypeId,
                    principalTable: "OrganizationType",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.Organization_dbo.Organization_ParentId",
                    column: x => x.ParentId,
                    principalTable: "Organization",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ProcessRecordResult",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ErrorContext = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                NotificationCode = table.Column<int>(type: "int", nullable: false),
                ValidationCode = table.Column<int>(type: "int", nullable: false),
                RejectedRecord_Id = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ProcessRecordResult", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.ProcessRecordResult_dbo.RejectedRecord_RejectedRecord_Id",
                    column: x => x.RejectedRecord_Id,
                    principalTable: "RejectedRecord",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "Taxon",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                TaxonRankId = table.Column<int>(type: "int", nullable: false),
                ExternalTaxonId = table.Column<int>(type: "int", nullable: false),
                ParentTaxonId = table.Column<int>(type: "int", nullable: false),
                ValidScientificNameId = table.Column<int>(type: "int", nullable: false),
                ValidScientificName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                ValidScientificNameAuthorship = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PreferredPopularName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                TaxonGroupId = table.Column<int>(type: "int", nullable: false),
                ExistsInCountry = table.Column<bool>(type: "bit", nullable: false),
                ScientificNameIdHiarchy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TaxonIdHiarchy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ObservationCount = table.Column<int>(type: "int", nullable: true),
                CumulativeObservationCount = table.Column<int>(type: "int", nullable: true),
                WeeklyObservationCount = table.Column<int>(type: "int", nullable: true),
                WeeklyCumulativeObservationCount = table.Column<int>(type: "int", nullable: true),
                DailyObservationCount = table.Column<int>(type: "int", nullable: true),
                DailyCumulativeObservationCount = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Taxon", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.Taxon_dbo.TaxonGroup_TaxonGroupId",
                    column: x => x.TaxonGroupId,
                    principalTable: "TaxonGroup",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.Taxon_dbo.TaxonRank_TaxonRankId",
                    column: x => x.TaxonRankId,
                    principalTable: "TaxonRank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "LocationAreas",
            columns: table => new
            {
                LocationId = table.Column<int>(type: "int", nullable: false),
                AreaId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.LocationAreas", x => new { x.LocationId, x.AreaId });
                table.ForeignKey(
                    name: "FK_dbo.LocationAreas_dbo.Area_AreaId",
                    column: x => x.AreaId,
                    principalTable: "Area",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.LocationAreas_dbo.Location_LocationId",
                    column: x => x.LocationId,
                    principalTable: "Location",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "OrganizationAlias",
            columns: table => new
            {
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                Alias = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrganizationAlias", x => new { x.OrganizationId, x.Alias });
                table.ForeignKey(
                    name: "FK_OrganizationAlias_Organization",
                    column: x => x.OrganizationId,
                    principalTable: "Organization",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TaxonName",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Accepted = table.Column<bool>(type: "bit", nullable: false),
                ScientificName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ScientificNameAuthorship = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                TaxonId = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonName", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.TaxonName_dbo.Taxon_Taxon_Id",
                    column: x => x.TaxonId,
                    principalTable: "Taxon",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "TaxonPopularName",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SourceId = table.Column<int>(type: "int", nullable: false),
                Language = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Preferred = table.Column<bool>(type: "bit", nullable: false),
                TaxonId = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonPopularName", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.TaxonPopularName_dbo.Taxon_Taxon_Id",
                    column: x => x.TaxonId,
                    principalTable: "Taxon",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "TaxonProperty",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TagGroup = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Prefix = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Context = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Tag = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                ScientificName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                TaxonId = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.TaxonProperty", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.TaxonProperty_dbo.Taxon_Taxon_Id",
                    column: x => x.TaxonId,
                    principalTable: "Taxon",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "Observation",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ProxyId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                DateLastModified = table.Column<DateTime>(type: "datetime2", nullable: false),
                DateTimeCollected = table.Column<DateTime>(type: "datetime2", nullable: true),
                DateTimeRecordImported = table.Column<DateTime>(type: "datetime2", nullable: false),
                DateTimeRecordProcessed = table.Column<DateTime>(type: "datetime2", nullable: false),
                NodeId = table.Column<int>(type: "int", nullable: false),
                CatalogNumber = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                InstitutionOrgId = table.Column<int>(type: "int", nullable: true),
                DatasetOrgId = table.Column<int>(type: "int", nullable: true),
                RegistrationStatusId = table.Column<byte>(type: "tinyint", nullable: false, defaultValue: (byte)1),
                HasMediaFiles = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                BehaviorId = table.Column<byte>(type: "tinyint", nullable: true),
                BasisOfRecordId = table.Column<int>(type: "int", nullable: false),
                DatetimeIdentified = table.Column<DateTime>(type: "datetime2", nullable: true),
                TaxonId = table.Column<int>(type: "int", nullable: false),
                MatchedScientificNameId = table.Column<int>(type: "int", nullable: false),
                TaxonGroupId = table.Column<int>(type: "int", nullable: false),
                CategoryId = table.Column<int>(type: "int", nullable: true),
                Latitude = table.Column<double>(type: "float", nullable: false),
                Longitude = table.Column<double>(type: "float", nullable: false),
                CoordinatePrecisionInMeters = table.Column<int>(type: "int", nullable: true),
                East = table.Column<int>(type: "int", nullable: false),
                North = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<int>(type: "int", nullable: true),
                OccurrenceId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                HashCode = table.Column<int>(type: "int", nullable: false),
                ProcessEngineId = table.Column<int>(type: "int", nullable: false),
                YearCollected = table.Column<int>(type: "int", nullable: true, computedColumnSql: "(datepart(year,[DateTimeCollected]))", stored: false),
                MonthCollected = table.Column<int>(type: "int", nullable: true, computedColumnSql: "(datepart(month,[DateTimeCollected]))", stored: false),
                HasErrors = table.Column<bool>(type: "bit", nullable: false),
                HasAnnotations = table.Column<bool>(type: "bit", nullable: false),
                ChangedByAnnotation = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                HiddenByAnnotation = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                Sensitive = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                UncertainIdentification = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                Introduced = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                Validated = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                QualityIssue = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                GbifId = table.Column<long>(type: "bigint", nullable: true),
                ObservationQualityTypeId = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.Observation", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.BasisOfRecord_BasisOfRecordId",
                    column: x => x.BasisOfRecordId,
                    principalTable: "BasisOfRecord",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.Category_CategoryId",
                    column: x => x.CategoryId,
                    principalTable: "Category",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.Location_LocationId",
                    column: x => x.LocationId,
                    principalTable: "Location",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.ObservationQualityType_ObservationQualityTypeId",
                    column: x => x.ObservationQualityTypeId,
                    principalTable: "ObservationQualityType",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.TaxonName_MatchedScientificNameId",
                    column: x => x.MatchedScientificNameId,
                    principalTable: "TaxonName",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.Observation_dbo.Taxon_TaxonId",
                    column: x => x.TaxonId,
                    principalTable: "Taxon",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MediaFile",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Origin = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Size = table.Column<int>(type: "int", nullable: false),
                Downloaded = table.Column<bool>(type: "bit", nullable: false),
                InDownloadqueue = table.Column<bool>(type: "bit", nullable: false),
                DownloadRetryCount = table.Column<int>(type: "int", nullable: false),
                Image = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                MediaFileTypeId = table.Column<int>(type: "int", nullable: false),
                License = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RightsHolder = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Observation_Id = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.MediaFile", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.MediaFile_dbo.MediaFileType_MediaFileTypeId",
                    column: x => x.MediaFileTypeId,
                    principalTable: "MediaFileType",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.MediaFile_dbo.Observation_Observation_Id",
                    column: x => x.Observation_Id,
                    principalTable: "Observation",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ObservationBehaviors",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                BehaviorId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationBehaviors", x => new { x.ObservationId, x.BehaviorId });
                table.ForeignKey(
                    name: "FK_dbo.ObservationBehaviors_dbo.Behavior_BehaviorId",
                    column: x => x.BehaviorId,
                    principalTable: "Behavior",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.ObservationBehaviors_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ObservationDetails",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                DatasetName = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                DatasetId = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                Collector = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                IndividualCount = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(3500)", maxLength: 3500, nullable: true),
                IdentifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Locality = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Habitat = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Sex = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                DateTimeCollectedStr = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                AssociatedReferences = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CollectingMethod = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                RecordNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                FieldNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                MeasurementMethod = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                GeoreferenceRemarks = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                Preparations = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                OtherCatalogNumbers = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                RelatedResourceId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                RelationshipOfResource = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                TypeStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                EventTime = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                MaximumElevationInMeters = table.Column<int>(type: "int", nullable: true),
                MinimumElevationInMeters = table.Column<int>(type: "int", nullable: true),
                VerbatimDepth = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                DynamicProperties = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationDetails", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.ObservationDetails_dbo.Observation_Id",
                    column: x => x.Id,
                    principalTable: "Observation",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ObservationError",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ObservationId = table.Column<int>(type: "int", nullable: false),
                ValidationCode = table.Column<int>(type: "int", nullable: false),
                ErrorContext = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                DateTimeModified = table.Column<DateTime>(type: "datetime", nullable: false),
                AnnotationId = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationError", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.ObservationError_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ObservationLink",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ObservationId = table.Column<int>(type: "int", nullable: false),
                LinkedObservationId = table.Column<int>(type: "int", nullable: true),
                Remarks = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationLink", x => x.Id);
                table.ForeignKey(
                    name: "FK_dbo.ObservationLink_dbo.Observation_LinkedObservationId",
                    column: x => x.LinkedObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_dbo.ObservationLink_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ObservationProject",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                ProjectOrgId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ObservationProject", x => new { x.ObservationId, x.ProjectOrgId });
                table.ForeignKey(
                    name: "FK_ObservationProject_Observation",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ObservationProject_Organization",
                    column: x => x.ProjectOrgId,
                    principalTable: "Organization",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ObservationTags",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                TagId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationTags", x => new { x.ObservationId, x.TagId });
                table.ForeignKey(
                    name: "FK_dbo.ObservationTags_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.ObservationTags_dbo.Tag_TagId",
                    column: x => x.TagId,
                    principalTable: "Tag",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ObservationTaxons",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                TaxonId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.ObservationTaxons", x => new { x.ObservationId, x.TaxonId });
                table.ForeignKey(
                    name: "FK_dbo.ObservationTaxons_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_dbo.ObservationTaxons_dbo.Taxon_TaxonId",
                    column: x => x.TaxonId,
                    principalTable: "Taxon",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "SensitiveObservationData",
            columns: table => new
            {
                ObservationId = table.Column<int>(type: "int", nullable: false),
                Latitude = table.Column<double>(type: "float", nullable: false),
                Longitude = table.Column<double>(type: "float", nullable: false),
                CoordinatePrecisionInMeters = table.Column<int>(type: "int", nullable: true),
                East = table.Column<int>(type: "int", nullable: false),
                North = table.Column<int>(type: "int", nullable: false),
                Locality = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(3500)", maxLength: 3500, nullable: true),
                DateTimeCollected = table.Column<DateTime>(type: "datetime2", nullable: true),
                Geometry = table.Column<Geometry>(type: "geometry", nullable: true),
                MaskedProperties = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dbo.SensitiveObservationData", x => x.ObservationId);
                table.ForeignKey(
                    name: "FK_dbo.SensitiveObservationData_dbo.Observation_ObservationId",
                    column: x => x.ObservationId,
                    principalTable: "Observation",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateIndex(
            name: "IX_AnonymousExportSession_TokenHash",
            table: "AnonymousExportSession",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Area_AreaTypeId_Fid_IsCurrent",
            table: "Area",
            columns: new[] { "AreaTypeId", "Fid", "IsCurrent" });

        migrationBuilder.CreateIndex(
            name: "IX_Area_ZoomLevel_IsCurrent",
            table: "Area",
            columns: new[] { "ZoomLevel", "IsCurrent" });

        migrationBuilder.CreateIndex(
            name: "IX_AreaTypeID",
            table: "Area",
            columns: new[] { "AreaTypeId", "Id", "Fid" });

        migrationBuilder.CreateIndex(
            name: "IX_Fid",
            table: "Area",
            column: "Fid");

        migrationBuilder.CreateIndex(
            name: "IX_ParentFid",
            table: "Area",
            column: "ParentFid");

        migrationBuilder.CreateIndex(
            name: "NonClusteredIndex-20180305-111522",
            table: "Area",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_CategoryTypeId",
            table: "Category",
            column: "CategoryTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_CsvExportJob_Status",
            table: "CsvExportJob",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_CsvExportJob_UserId",
            table: "CsvExportJob",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "Ix_RecordId",
            table: "DeletedItem",
            column: "RecordId");

        migrationBuilder.CreateIndex(
            name: "Ix_TimeStamp",
            table: "DeletedItem",
            column: "TimeStamp");

        migrationBuilder.CreateIndex(
            name: "Ix_TimeStampWithRecordId",
            table: "DeletedItem",
            column: "TimeStamp");

        migrationBuilder.CreateIndex(
            name: "Ix_Time",
            table: "ImportLog",
            column: "Timestamp");

        migrationBuilder.CreateIndex(
            name: "IX_TimeStamp",
            table: "ImportNotification",
            column: "Timestamp");

        migrationBuilder.CreateIndex(
            name: "IX_CoordinatePrecision",
            table: "Location",
            column: "CoordinatePrecision");

        migrationBuilder.CreateIndex(
            name: "IX_EastNorth",
            table: "Location",
            columns: new[] { "East", "North" });

        migrationBuilder.CreateIndex(
            name: "IX_EastNorthGeom",
            table: "Location",
            column: "East");

        migrationBuilder.CreateIndex(
            name: "IX_Location_GeometryTypeEastNorth",
            table: "Location",
            columns: new[] { "GeometryTypeId", "East", "North" });

        migrationBuilder.CreateIndex(
            name: "IX_LookupId",
            table: "Location",
            column: "LookupId");

        migrationBuilder.CreateIndex(
            name: "IX_AreaId",
            table: "LocationAreas",
            column: "AreaId");

        migrationBuilder.CreateIndex(
            name: "IX_AreaId_LocationId",
            table: "LocationAreas",
            columns: new[] { "AreaId", "LocationId" });

        migrationBuilder.CreateIndex(
            name: "IX_LocationId",
            table: "LocationAreas",
            column: "LocationId");

        migrationBuilder.CreateIndex(
            name: "IX_LocationIdArea",
            table: "LocationAreas",
            columns: new[] { "LocationId", "AreaId" });

        migrationBuilder.CreateIndex(
            name: "IX_LocationLists_Hash",
            table: "LocationLists",
            column: "Hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MapLayer_Name",
            table: "MapLayer",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_DownLoaded",
            table: "MediaFile",
            columns: new[] { "Downloaded", "MediaFileTypeId", "DownloadRetryCount" });

        migrationBuilder.CreateIndex(
            name: "IX_MediaFile_MediaFileTypeId",
            table: "MediaFile",
            column: "MediaFileTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_Id",
            table: "MediaFile",
            column: "Observation_Id");

        migrationBuilder.CreateIndex(
            name: "IX_LocationId",
            table: "Observation",
            columns: new[] { "LocationId", "CategoryId" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "DateTimeCollected", "BasisOfRecordId", "TaxonId", "TaxonGroupId", "YearCollected", "MonthCollected", "Id", "HiddenByAnnotation" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_BasisOfRecordId",
            table: "Observation",
            column: "BasisOfRecordId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_CatalogNumber",
            table: "Observation",
            column: "CatalogNumber");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_CategoryId",
            table: "Observation",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_ChangedByAnnotation",
            table: "Observation",
            columns: new[] { "ChangedByAnnotation", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[ChangedByAnnotation] = 1")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_CoordinatePrecisionInMeters",
            table: "Observation",
            column: "CoordinatePrecisionInMeters");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_DateLastModified",
            table: "Observation",
            column: "DateLastModified");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_DateTimeCollected",
            table: "Observation",
            column: "DateTimeCollected");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_HasMediaFiles",
            table: "Observation",
            columns: new[] { "HasMediaFiles", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[HasMediaFiles] = 1")
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "BasisOfRecordId", "BehaviorId", "CategoryId", "CoordinatePrecisionInMeters", "DatasetOrgId", "InstitutionOrgId", "MonthCollected", "RegistrationStatusId", "TaxonGroupId", "TaxonId", "HiddenByAnnotation" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_HiddenByAnnotation",
            table: "Observation",
            columns: new[] { "HiddenByAnnotation", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[HiddenByAnnotation] = 1")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_Introduced",
            table: "Observation",
            columns: new[] { "Introduced", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[Introduced] = 1")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_LocationId",
            table: "Observation",
            column: "LocationId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_LocationId_HasErrors_HasAnnotations",
            table: "Observation",
            columns: new[] { "LocationId", "HasErrors", "HasAnnotations" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_MatchedScientificNameId",
            table: "Observation",
            column: "MatchedScientificNameId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_MonthCollected",
            table: "Observation",
            column: "MonthCollected");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_NodeId_OccurrenceId",
            table: "Observation",
            columns: new[] { "NodeId", "OccurrenceId" })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "ProxyId", "HashCode", "ProcessEngineId" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_ObservationQualityTypeId",
            table: "Observation",
            column: "ObservationQualityTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_ProxyId",
            table: "Observation",
            column: "ProxyId")
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page);

        migrationBuilder.CreateIndex(
            name: "IX_Observation_RegistrationStatusRare",
            table: "Observation",
            columns: new[] { "RegistrationStatusId", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[RegistrationStatusId] IN (2, 3)")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_Sensitive",
            table: "Observation",
            columns: new[] { "Sensitive", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[Sensitive] = 1")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonGroupId",
            table: "Observation",
            column: "TaxonGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonGroupId_LocationId",
            table: "Observation",
            columns: new[] { "TaxonGroupId", "LocationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_TaxonId",
            table: "Observation",
            column: "TaxonId");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_UncertainIdentification",
            table: "Observation",
            columns: new[] { "UncertainIdentification", "DateTimeCollected", "Id" },
            descending: new[] { false, true, true },
            filter: "[UncertainIdentification] = 1")
            .Annotation("SqlServer:Include", new[] { "HasMediaFiles", "BehaviorId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_Observation_YearCollected",
            table: "Observation",
            column: "YearCollected");

        migrationBuilder.CreateIndex(
            name: "IX_Observation_YearCollected_LocationId",
            table: "Observation",
            columns: new[] { "YearCollected", "LocationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Rodliste",
            table: "Observation",
            columns: new[] { "TaxonId", "Id", "CoordinatePrecisionInMeters", "YearCollected" });

        migrationBuilder.CreateIndex(
            name: "IX_TaxonGroupId",
            table: "Observation",
            columns: new[] { "TaxonGroupId", "CategoryId" });

        migrationBuilder.CreateIndex(
            name: "IX_BehaviorId",
            table: "ObservationBehaviors",
            column: "BehaviorId");

        migrationBuilder.CreateIndex(
            name: "IX_Id",
            table: "ObservationDetails",
            column: "Id");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationEntityIndex_EntityLookup",
            table: "ObservationEntityIndex",
            columns: new[] { "EntityTypeId", "EntityId", "TaxonGroupId", "CategoryId" });

        migrationBuilder.CreateIndex(
            name: "IX_OEI_AreaListView",
            table: "ObservationEntityIndex",
            columns: new[] { "EntityTypeId", "EntityId", "DateTimeCollected", "ObservationId" },
            descending: new[] { false, false, true, true })
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "TaxonGroupId", "CategoryId", "HiddenByAnnotation", "OrderTaxonId", "InstitutionOrgId", "BasisOfRecordId", "CoordinatePrecisionInMeters" });

        migrationBuilder.CreateIndex(
            name: "IX_OEI_MediaListView",
            table: "ObservationEntityIndex",
            columns: new[] { "EntityTypeId", "EntityId", "DateTimeCollected", "ObservationId" },
            descending: new[] { false, false, true, true },
            filter: "[HasMediaFiles] = 1")
            .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
            .Annotation("SqlServer:Include", new[] { "CategoryId", "TaxonGroupId", "HiddenByAnnotation" });

        migrationBuilder.CreateIndex(
            name: "IX_AnnotationId",
            table: "ObservationError",
            column: "AnnotationId");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationId",
            table: "ObservationError",
            column: "ObservationId");

        migrationBuilder.CreateIndex(
            name: "IX_LinkedObservationId",
            table: "ObservationLink",
            column: "LinkedObservationId");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationId",
            table: "ObservationLink",
            column: "ObservationId");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationProject_Project",
            table: "ObservationProject",
            columns: new[] { "ProjectOrgId", "ObservationId" });

        migrationBuilder.CreateIndex(
            name: "IX_ObservationId",
            table: "ObservationTags",
            column: "ObservationId");

        migrationBuilder.CreateIndex(
            name: "IX_TagId",
            table: "ObservationTags",
            column: "TagId");

        migrationBuilder.CreateIndex(
            name: "IX_TagIdObsId",
            table: "ObservationTags",
            columns: new[] { "TagId", "ObservationId" });

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Class",
            table: "ObservationTaxonHierarchy",
            column: "ClassTaxonId",
            filter: "[ClassTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Cohort",
            table: "ObservationTaxonHierarchy",
            column: "CohortTaxonId",
            filter: "[CohortTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Family",
            table: "ObservationTaxonHierarchy",
            column: "FamilyTaxonId",
            filter: "[FamilyTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Form",
            table: "ObservationTaxonHierarchy",
            column: "FormTaxonId",
            filter: "[FormTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Genus",
            table: "ObservationTaxonHierarchy",
            column: "GenusTaxonId",
            filter: "[GenusTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Infraclass",
            table: "ObservationTaxonHierarchy",
            column: "InfraclassTaxonId",
            filter: "[InfraclassTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Infraorder",
            table: "ObservationTaxonHierarchy",
            column: "InfraorderTaxonId",
            filter: "[InfraorderTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Kingdom",
            table: "ObservationTaxonHierarchy",
            column: "KingdomTaxonId",
            filter: "[KingdomTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_NotSet",
            table: "ObservationTaxonHierarchy",
            column: "NotSetTaxonId",
            filter: "[NotSetTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Order",
            table: "ObservationTaxonHierarchy",
            column: "OrderTaxonId",
            filter: "[OrderTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Phylum",
            table: "ObservationTaxonHierarchy",
            column: "PhylumTaxonId",
            filter: "[PhylumTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Section",
            table: "ObservationTaxonHierarchy",
            column: "SectionTaxonId",
            filter: "[SectionTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Species",
            table: "ObservationTaxonHierarchy",
            column: "SpeciesTaxonId",
            filter: "[SpeciesTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subclass",
            table: "ObservationTaxonHierarchy",
            column: "SubclassTaxonId",
            filter: "[SubclassTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subfamily",
            table: "ObservationTaxonHierarchy",
            column: "SubfamilyTaxonId",
            filter: "[SubfamilyTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subgenus",
            table: "ObservationTaxonHierarchy",
            column: "SubgenusTaxonId",
            filter: "[SubgenusTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subkingdom",
            table: "ObservationTaxonHierarchy",
            column: "SubkingdomTaxonId",
            filter: "[SubkingdomTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Suborder",
            table: "ObservationTaxonHierarchy",
            column: "SuborderTaxonId",
            filter: "[SuborderTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subphylum",
            table: "ObservationTaxonHierarchy",
            column: "SubphylumTaxonId",
            filter: "[SubphylumTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subspecies",
            table: "ObservationTaxonHierarchy",
            column: "SubspeciesTaxonId",
            filter: "[SubspeciesTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Subtribe",
            table: "ObservationTaxonHierarchy",
            column: "SubtribeTaxonId",
            filter: "[SubtribeTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Superclass",
            table: "ObservationTaxonHierarchy",
            column: "SuperclassTaxonId",
            filter: "[SuperclassTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Superfamily",
            table: "ObservationTaxonHierarchy",
            column: "SuperfamilyTaxonId",
            filter: "[SuperfamilyTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Superorder",
            table: "ObservationTaxonHierarchy",
            column: "SuperorderTaxonId",
            filter: "[SuperorderTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Tribe",
            table: "ObservationTaxonHierarchy",
            column: "TribeTaxonId",
            filter: "[TribeTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OTH_Variety",
            table: "ObservationTaxonHierarchy",
            column: "VarietyTaxonId",
            filter: "[VarietyTaxonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TaxonId",
            table: "ObservationTaxons",
            columns: new[] { "TaxonId", "ObservationId" });

        migrationBuilder.CreateIndex(
            name: "IX_ExternalId",
            table: "Organization",
            column: "ExternalId");

        migrationBuilder.CreateIndex(
            name: "IX_Organization_SourceDatasetId",
            table: "Organization",
            columns: new[] { "ParentId", "SourceDatasetId" });

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationTypeId",
            table: "Organization",
            column: "OrganizationTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_ParentId",
            table: "Organization",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationAlias_Alias",
            table: "OrganizationAlias",
            column: "Alias",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RejectedRecord_Id",
            table: "ProcessRecordResult",
            column: "RejectedRecord_Id");

        migrationBuilder.CreateIndex(
            name: "IxNotificationCode",
            table: "ProcessRecordResult",
            column: "NotificationCode");

        migrationBuilder.CreateIndex(
            name: "IxValidationCode",
            table: "ProcessRecordResult",
            column: "ValidationCode");

        migrationBuilder.CreateIndex(
            name: "Ix_Gid",
            table: "RejectedRecord",
            column: "Gid");

        migrationBuilder.CreateIndex(
            name: "Ix_InstitutionCode",
            table: "RejectedRecord",
            columns: new[] { "InstitutionCode", "CollectionCode" });

        migrationBuilder.CreateIndex(
            name: "IX_RecordId",
            table: "RejectedRecord",
            column: "RecordId");

        migrationBuilder.CreateIndex(
            name: "Ix_SourceDataId",
            table: "RejectedRecord",
            columns: new[] { "SourceDataId", "DatetimeRecordProsessed" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "NonClusteredIndex-20171028-195228",
            table: "RejectedRecord",
            column: "RecordId");

        migrationBuilder.CreateIndex(
            name: "IX_SavedFilter_PublicId",
            table: "SavedFilter",
            column: "PublicId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SavedFilter_UserId",
            table: "SavedFilter",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationId",
            table: "SensitiveObservationData",
            column: "ObservationId");

        migrationBuilder.CreateIndex(
            name: "IX_SlowQueryLog_Endpoint",
            table: "SlowQueryLog",
            column: "Endpoint");

        migrationBuilder.CreateIndex(
            name: "IX_SlowQueryLog_OccurredAt",
            table: "SlowQueryLog",
            column: "OccurredAt");

        migrationBuilder.CreateIndex(
            name: "IX_PrefferedPopularname",
            table: "Taxon",
            column: "PreferredPopularName");

        migrationBuilder.CreateIndex(
            name: "IX_TaxonGroupId",
            table: "Taxon",
            column: "TaxonGroupId");

        migrationBuilder.CreateIndex(
            name: "IX_TaxonRank_TaxonHirachy",
            table: "Taxon",
            columns: new[] { "TaxonRankId", "TaxonIdHiarchy" });

        migrationBuilder.CreateIndex(
            name: "IX_TaxonRankId",
            table: "Taxon",
            column: "TaxonRankId");

        migrationBuilder.CreateIndex(
            name: "IX_ValidScientificName",
            table: "Taxon",
            column: "ValidScientificName");

        migrationBuilder.CreateIndex(
            name: "IxParentTaxonId",
            table: "Taxon",
            column: "ParentTaxonId");

        migrationBuilder.CreateIndex(
            name: "IxParentTaxonId_Id_ObsCount",
            table: "Taxon",
            column: "ParentTaxonId");

        migrationBuilder.CreateIndex(
            name: "NonClusteredIndex-20190129-153041",
            table: "Taxon",
            column: "PreferredPopularName");

        migrationBuilder.CreateIndex(
            name: "IX_ScientificName",
            table: "TaxonName",
            column: "ScientificName");

        migrationBuilder.CreateIndex(
            name: "IX_Taxon_Id",
            table: "TaxonName",
            column: "TaxonId");

        migrationBuilder.CreateIndex(
            name: "IX_Taxon_Id",
            table: "TaxonPopularName",
            column: "TaxonId");

        migrationBuilder.CreateIndex(
            name: "IX_Taxon_Id",
            table: "TaxonProperty",
            column: "TaxonId");

        // --- De to indeksene EF-modellen ikke kjenner -----------------------
        //
        // BEGGE MÅ STÅ HER, ELLERS FORSVINNER DE. Alt over er generert fra
        // modellen; disse to kan ikke uttrykkes der, og i den gamle kjeden lå de
        // utenfor den:
        //
        //  - Columnstore-indeksen ble laget av rå SQL i
        //    20260820150000_AddObservationEntityIndexColumnstore med 14 kolonner, og
        //    de fire backfill-migrasjonene droppet og bygget den opp igjen med flere
        //    kolonner hver gang: 20260920125459 la til InstitutionOrgId, DatasetOrgId,
        //    BehaviorId, LocationId og MonthCollected; 20261016084721 la til
        //    ChangedByAnnotation og Sensitive; 20261020132046 la til
        //    UncertainIdentification og Introduced; 20261106112308 la til
        //    HiddenByAnnotation. Sluttresultatet er alle 24 kolonnene i tabellen, og
        //    det er listen som står her.
        //
        //    SQUASHEN TOK FØRST BARE DE 14 FØRSTE, og da er indeksen ikke dekkende for
        //    filtrene på de ti siste kolonnene — mens QueryHintInterceptor likevel
        //    tvinger områdetellingene til den med TABLE HINT. En base bygget fra
        //    baseline fikk altså en annen indeks enn en base bygget fra kjeden: samme
        //    feilklasse som de 125 tapte defaultverdiene lenger ned.
        //
        //  - Spatialindeksen ble ALDRI laget av noen migrasjon. Den er arvet fra
        //    Artskart 2s base, og en database bygget fra kjeden fikk den aldri.
        //    Verdiene er lest ut av sys.spatial_index_tessellations i
        //    Artskart3IndexProdLikeTestMigrations.
        //
        // suppressTransaction fordi en columnstore-indeks ikke kan lages inne i
        // en brukertransaksjon.
        migrationBuilder.Sql("""
            CREATE NONCLUSTERED COLUMNSTORE INDEX IX_OEI_Columnstore
            ON dbo.ObservationEntityIndex
                (ObservationId, EntityTypeId, EntityId,
                 TaxonGroupId, CategoryId, BasisOfRecordId, RegistrationStatusId,
                 HasMediaFiles, DateTimeCollected, CoordinatePrecisionInMeters,
                 SpeciesTaxonId, GenusTaxonId, FamilyTaxonId, OrderTaxonId,
                 InstitutionOrgId, DatasetOrgId, BehaviorId,
                 LocationId, MonthCollected,
                 ChangedByAnnotation, Sensitive,
                 UncertainIdentification, Introduced,
                 HiddenByAnnotation)
            WITH (MAXDOP = 4);
            """, suppressTransaction: true);

        migrationBuilder.Sql("""
            CREATE SPATIAL INDEX [SpatialIndex-Geometry] ON dbo.Location (Geometry)
            USING GEOMETRY_GRID
            WITH (BOUNDING_BOX = (-1000000, 1500000, 6000000, 9400000),
                  GRIDS = (MEDIUM, MEDIUM, MEDIUM, MEDIUM),
                  CELLS_PER_OBJECT = 16);
            """);

        // DEFAULTVERDIENE. Squashen mistet 125 av 141, og de er lastbaerende:
        // INSERT-en i DerivedTableSql utelater Introduced, Sensitive,
        // UncertainIdentification, ChangedByAnnotation og HiddenByAnnotation i
        // ObservationEntityIndex, som dermed henter verdien fra databasens default.
        // Uten dem feiler publiseringen paa 'Cannot insert the value NULL'.
        //
        // Definisjonene er hentet ordrett fra den produksjonslike basen. Modellen
        // deklarerer dem ikke, saa de kan ikke genereres av EF - derfor raa SQL her,
        // paa samme maate som columnstore- og romindeksen over.
        //
        // IDEMPOTENT paa kolonne, ikke paa navn: de 16 EF alt lager har sine egne
        // autogenererte navn og skal hoppes over, ikke dupliseres.
        migrationBuilder.Sql("""
                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'IsCurrent', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_IsCurrent DEFAULT ((0)) FOR IsCurrent;

                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'TimeStamp', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_TimeStamp DEFAULT ('1900-01-01T00:00:00.000') FOR TimeStamp;

                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Area') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Area') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Area'), N'ZoomLevel', 'ColumnId'))
                    ALTER TABLE dbo.Area ADD CONSTRAINT DF_Area_ZoomLevel DEFAULT ((0)) FOR ZoomLevel;

                IF OBJECT_ID(N'dbo.AreaCountCacheLevel1') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.AreaCountCacheLevel1') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.AreaCountCacheLevel1'), N'Mask', 'ColumnId'))
                    ALTER TABLE dbo.AreaCountCacheLevel1 ADD CONSTRAINT DF_AreaCountCacheLevel1_Mask DEFAULT (CONVERT([tinyint],(0))) FOR Mask;

                IF OBJECT_ID(N'dbo.AreaCountCacheLevel2') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.AreaCountCacheLevel2') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.AreaCountCacheLevel2'), N'Mask', 'ColumnId'))
                    ALTER TABLE dbo.AreaCountCacheLevel2 ADD CONSTRAINT DF_AreaCountCacheLevel2_Mask DEFAULT (CONVERT([tinyint],(0))) FOR Mask;

                IF OBJECT_ID(N'dbo.AreaType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.AreaType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.AreaType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.AreaType ADD CONSTRAINT DF_AreaType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.AreaType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.AreaType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.AreaType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.AreaType ADD CONSTRAINT DF_AreaType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.AreaType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.AreaType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.AreaType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.AreaType ADD CONSTRAINT DF_AreaType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.BasisOfRecord') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.BasisOfRecord') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.BasisOfRecord'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.BasisOfRecord ADD CONSTRAINT DF_BasisOfRecord_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.BasisOfRecord') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.BasisOfRecord') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.BasisOfRecord'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.BasisOfRecord ADD CONSTRAINT DF_BasisOfRecord_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Behavior') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Behavior') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Behavior'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Behavior ADD CONSTRAINT DF_Behavior_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Behavior') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Behavior') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Behavior'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Behavior ADD CONSTRAINT DF_Behavior_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Behavior') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Behavior') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Behavior'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Behavior ADD CONSTRAINT DF_Behavior_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Category') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Category') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Category'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Category ADD CONSTRAINT DF_Category_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Category') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Category') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Category'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Category ADD CONSTRAINT DF_Category_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Category') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Category') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Category'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Category ADD CONSTRAINT DF_Category_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.CategoryType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CategoryType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CategoryType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.CategoryType ADD CONSTRAINT DF_CategoryType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.CategoryType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CategoryType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CategoryType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.CategoryType ADD CONSTRAINT DF_CategoryType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.CategoryType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CategoryType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CategoryType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.CategoryType ADD CONSTRAINT DF_CategoryType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.CommandLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CommandLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CommandLog'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.CommandLog ADD CONSTRAINT DF_CommandLog_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.CommandLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CommandLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CommandLog'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.CommandLog ADD CONSTRAINT DF_CommandLog_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.CommandLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CommandLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CommandLog'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.CommandLog ADD CONSTRAINT DF_CommandLog_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.CsvExportJob') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.CsvExportJob') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.CsvExportJob'), N'Attempts', 'ColumnId'))
                    ALTER TABLE dbo.CsvExportJob ADD CONSTRAINT DF_CsvExportJob_Attempts DEFAULT ((0)) FOR Attempts;

                IF OBJECT_ID(N'dbo.DeletedItem') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.DeletedItem') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.DeletedItem'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.DeletedItem ADD CONSTRAINT DF_DeletedItem_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.DeletedItem') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.DeletedItem') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.DeletedItem'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.DeletedItem ADD CONSTRAINT DF_DeletedItem_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.DeletedItem') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.DeletedItem') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.DeletedItem'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.DeletedItem ADD CONSTRAINT DF_DeletedItem_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.FAB4Exclude') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.FAB4Exclude') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.FAB4Exclude'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.FAB4Exclude ADD CONSTRAINT DF_FAB4Exclude_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.FAB4Exclude') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.FAB4Exclude') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.FAB4Exclude'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.FAB4Exclude ADD CONSTRAINT DF_FAB4Exclude_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.FAB4Exclude') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.FAB4Exclude') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.FAB4Exclude'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.FAB4Exclude ADD CONSTRAINT DF_FAB4Exclude_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Filter') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Filter') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Filter'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Filter ADD CONSTRAINT DF_Filter_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Filter') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Filter') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Filter'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Filter ADD CONSTRAINT DF_Filter_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Filter') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Filter') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Filter'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Filter ADD CONSTRAINT DF_Filter_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.geometry_columns') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.geometry_columns') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.geometry_columns'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.geometry_columns ADD CONSTRAINT DF_geometry_columns_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.geometry_columns') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.geometry_columns') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.geometry_columns'), N'Id', 'ColumnId'))
                    ALTER TABLE dbo.geometry_columns ADD CONSTRAINT DF_geometry_columns_Id DEFAULT ((0)) FOR Id;

                IF OBJECT_ID(N'dbo.geometry_columns') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.geometry_columns') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.geometry_columns'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.geometry_columns ADD CONSTRAINT DF_geometry_columns_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.geometry_columns') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.geometry_columns') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.geometry_columns'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.geometry_columns ADD CONSTRAINT DF_geometry_columns_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ImportLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportLog'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportLog ADD CONSTRAINT DF_ImportLog_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ImportLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportLog'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ImportLog ADD CONSTRAINT DF_ImportLog_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ImportLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportLog'), N'Mode_SensitiveRecords', 'ColumnId'))
                    ALTER TABLE dbo.ImportLog ADD CONSTRAINT DF_ImportLog_Mode_SensitiveRecords DEFAULT ((0)) FOR Mode_SensitiveRecords;

                IF OBJECT_ID(N'dbo.ImportLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportLog'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportLog ADD CONSTRAINT DF_ImportLog_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ImportNotification') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportNotification') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportNotification'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportNotification ADD CONSTRAINT DF_ImportNotification_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ImportNotification') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportNotification') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportNotification'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ImportNotification ADD CONSTRAINT DF_ImportNotification_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ImportNotification') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportNotification') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportNotification'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportNotification ADD CONSTRAINT DF_ImportNotification_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ImportState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportState'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportState ADD CONSTRAINT DF_ImportState_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ImportState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportState'), N'GbifDataSetId', 'ColumnId'))
                    ALTER TABLE dbo.ImportState ADD CONSTRAINT DF_ImportState_GbifDataSetId DEFAULT ('00000000-0000-0000-0000-000000000000') FOR GbifDataSetId;

                IF OBJECT_ID(N'dbo.ImportState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportState'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ImportState ADD CONSTRAINT DF_ImportState_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ImportState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ImportState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ImportState'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ImportState ADD CONSTRAINT DF_ImportState_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Location') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Location') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Location'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Location ADD CONSTRAINT DF_Location_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Location') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Location') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Location'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Location ADD CONSTRAINT DF_Location_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Location') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Location') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Location'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Location ADD CONSTRAINT DF_Location_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.LocationCountCacheLevel1') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.LocationCountCacheLevel1') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.LocationCountCacheLevel1'), N'Mask', 'ColumnId'))
                    ALTER TABLE dbo.LocationCountCacheLevel1 ADD CONSTRAINT DF_LocationCountCacheLevel1_Mask DEFAULT (CONVERT([tinyint],(0))) FOR Mask;

                IF OBJECT_ID(N'dbo.LocationCountCacheLevel1') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.LocationCountCacheLevel1') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.LocationCountCacheLevel1'), N'MaxRegistrationStatusId', 'ColumnId'))
                    ALTER TABLE dbo.LocationCountCacheLevel1 ADD CONSTRAINT DF_LocationCountCacheLevel1_MaxRegistrationStatusId DEFAULT (CONVERT([tinyint],(0))) FOR MaxRegistrationStatusId;

                IF OBJECT_ID(N'dbo.LocationCountCacheLevel1') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.LocationCountCacheLevel1') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.LocationCountCacheLevel1'), N'MinRegistrationStatusId', 'ColumnId'))
                    ALTER TABLE dbo.LocationCountCacheLevel1 ADD CONSTRAINT DF_LocationCountCacheLevel1_MinRegistrationStatusId DEFAULT (CONVERT([tinyint],(0))) FOR MinRegistrationStatusId;

                IF OBJECT_ID(N'dbo.MapLayer') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MapLayer') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MapLayer'), N'Opacity', 'ColumnId'))
                    ALTER TABLE dbo.MapLayer ADD CONSTRAINT DF_MapLayer_Opacity DEFAULT ((1.0000000000000000e+000)) FOR Opacity;

                IF OBJECT_ID(N'dbo.MapLayer') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MapLayer') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MapLayer'), N'RetryAfterSeconds', 'ColumnId'))
                    ALTER TABLE dbo.MapLayer ADD CONSTRAINT DF_MapLayer_RetryAfterSeconds DEFAULT ((0)) FOR RetryAfterSeconds;

                IF OBJECT_ID(N'dbo.MapLayer') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MapLayer') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MapLayer'), N'SortOrder', 'ColumnId'))
                    ALTER TABLE dbo.MapLayer ADD CONSTRAINT DF_MapLayer_SortOrder DEFAULT ((50)) FOR SortOrder;

                IF OBJECT_ID(N'dbo.MapLayer') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MapLayer') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MapLayer'), N'UseSingleImage', 'ColumnId'))
                    ALTER TABLE dbo.MapLayer ADD CONSTRAINT DF_MapLayer_UseSingleImage DEFAULT (CONVERT([bit],(0))) FOR UseSingleImage;

                IF OBJECT_ID(N'dbo.MediaFile') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFile') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFile'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.MediaFile ADD CONSTRAINT DF_MediaFile_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.MediaFile') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFile') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFile'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.MediaFile ADD CONSTRAINT DF_MediaFile_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.MediaFile') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFile') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFile'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.MediaFile ADD CONSTRAINT DF_MediaFile_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.MediaFileType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFileType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFileType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.MediaFileType ADD CONSTRAINT DF_MediaFileType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.MediaFileType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFileType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFileType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.MediaFileType ADD CONSTRAINT DF_MediaFileType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.MediaFileType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.MediaFileType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.MediaFileType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.MediaFileType ADD CONSTRAINT DF_MediaFileType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'ChangedByAnnotation', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_ChangedByAnnotation DEFAULT (CONVERT([bit],(0))) FOR ChangedByAnnotation;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'HasAnnotations', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_HasAnnotations DEFAULT ((0)) FOR HasAnnotations;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'HasErrors', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_HasErrors DEFAULT ((0)) FOR HasErrors;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'HasMediaFiles', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_HasMediaFiles DEFAULT ((0)) FOR HasMediaFiles;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'HiddenByAnnotation', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_HiddenByAnnotation DEFAULT (CONVERT([bit],(0))) FOR HiddenByAnnotation;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'Introduced', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_Introduced DEFAULT (CONVERT([bit],(0))) FOR Introduced;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'RegistrationStatusId', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_RegistrationStatusId DEFAULT ((1)) FOR RegistrationStatusId;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'Sensitive', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_Sensitive DEFAULT (CONVERT([bit],(0))) FOR Sensitive;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'UncertainIdentification', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_UncertainIdentification DEFAULT (CONVERT([bit],(0))) FOR UncertainIdentification;

                IF OBJECT_ID(N'dbo.Observation') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Observation') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Observation'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Observation ADD CONSTRAINT DF_Observation_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ObservationDetails') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationDetails') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationDetails'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationDetails ADD CONSTRAINT DF_ObservationDetails_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ObservationDetails') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationDetails') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationDetails'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ObservationDetails ADD CONSTRAINT DF_ObservationDetails_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ObservationDetails') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationDetails') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationDetails'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationDetails ADD CONSTRAINT DF_ObservationDetails_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'BasisOfRecordId', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_BasisOfRecordId DEFAULT ((0)) FOR BasisOfRecordId;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'ChangedByAnnotation', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_ChangedByAnnotation DEFAULT (CONVERT([bit],(0))) FOR ChangedByAnnotation;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'HasMediaFiles', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_HasMediaFiles DEFAULT (CONVERT([bit],(0))) FOR HasMediaFiles;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'HiddenByAnnotation', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_HiddenByAnnotation DEFAULT (CONVERT([bit],(0))) FOR HiddenByAnnotation;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'Introduced', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_Introduced DEFAULT (CONVERT([bit],(0))) FOR Introduced;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'RegistrationStatusId', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_RegistrationStatusId DEFAULT (CONVERT([tinyint],(0))) FOR RegistrationStatusId;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'Sensitive', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_Sensitive DEFAULT (CONVERT([bit],(0))) FOR Sensitive;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'TaxonGroupId', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_TaxonGroupId DEFAULT ((0)) FOR TaxonGroupId;

                IF OBJECT_ID(N'dbo.ObservationEntityIndex') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationEntityIndex') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationEntityIndex'), N'UncertainIdentification', 'ColumnId'))
                    ALTER TABLE dbo.ObservationEntityIndex ADD CONSTRAINT DF_ObservationEntityIndex_UncertainIdentification DEFAULT (CONVERT([bit],(0))) FOR UncertainIdentification;

                IF OBJECT_ID(N'dbo.ObservationError') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationError') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationError'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationError ADD CONSTRAINT DF_ObservationError_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ObservationError') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationError') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationError'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ObservationError ADD CONSTRAINT DF_ObservationError_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ObservationError') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationError') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationError'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationError ADD CONSTRAINT DF_ObservationError_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ObservationLink') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationLink') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationLink'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationLink ADD CONSTRAINT DF_ObservationLink_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ObservationLink') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationLink') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationLink'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ObservationLink ADD CONSTRAINT DF_ObservationLink_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ObservationLink') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationLink') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationLink'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationLink ADD CONSTRAINT DF_ObservationLink_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ObservationQualityType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationQualityType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationQualityType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationQualityType ADD CONSTRAINT DF_ObservationQualityType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ObservationQualityType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationQualityType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationQualityType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ObservationQualityType ADD CONSTRAINT DF_ObservationQualityType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ObservationQualityType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ObservationQualityType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ObservationQualityType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ObservationQualityType ADD CONSTRAINT DF_ObservationQualityType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Organization') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Organization') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Organization'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Organization ADD CONSTRAINT DF_Organization_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Organization') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Organization') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Organization'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Organization ADD CONSTRAINT DF_Organization_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Organization') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Organization') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Organization'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Organization ADD CONSTRAINT DF_Organization_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.OrganizationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.OrganizationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.OrganizationType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.OrganizationType ADD CONSTRAINT DF_OrganizationType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.OrganizationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.OrganizationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.OrganizationType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.OrganizationType ADD CONSTRAINT DF_OrganizationType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.OrganizationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.OrganizationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.OrganizationType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.OrganizationType ADD CONSTRAINT DF_OrganizationType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ProcessRecordResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessRecordResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessRecordResult'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProcessRecordResult ADD CONSTRAINT DF_ProcessRecordResult_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ProcessRecordResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessRecordResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessRecordResult'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ProcessRecordResult ADD CONSTRAINT DF_ProcessRecordResult_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ProcessRecordResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessRecordResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessRecordResult'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProcessRecordResult ADD CONSTRAINT DF_ProcessRecordResult_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ProcessSourceDataResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessSourceDataResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessSourceDataResult'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProcessSourceDataResult ADD CONSTRAINT DF_ProcessSourceDataResult_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ProcessSourceDataResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessSourceDataResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessSourceDataResult'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ProcessSourceDataResult ADD CONSTRAINT DF_ProcessSourceDataResult_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ProcessSourceDataResult') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProcessSourceDataResult') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProcessSourceDataResult'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProcessSourceDataResult ADD CONSTRAINT DF_ProcessSourceDataResult_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.ProsessEngineHistory') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProsessEngineHistory') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProsessEngineHistory'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProsessEngineHistory ADD CONSTRAINT DF_ProsessEngineHistory_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.ProsessEngineHistory') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProsessEngineHistory') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProsessEngineHistory'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.ProsessEngineHistory ADD CONSTRAINT DF_ProsessEngineHistory_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.ProsessEngineHistory') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.ProsessEngineHistory') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.ProsessEngineHistory'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.ProsessEngineHistory ADD CONSTRAINT DF_ProsessEngineHistory_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.RecordNotificationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordNotificationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordNotificationType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RecordNotificationType ADD CONSTRAINT DF_RecordNotificationType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.RecordNotificationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordNotificationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordNotificationType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.RecordNotificationType ADD CONSTRAINT DF_RecordNotificationType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.RecordNotificationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordNotificationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordNotificationType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RecordNotificationType ADD CONSTRAINT DF_RecordNotificationType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.RecordValidationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordValidationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordValidationType'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RecordValidationType ADD CONSTRAINT DF_RecordValidationType_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.RecordValidationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordValidationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordValidationType'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.RecordValidationType ADD CONSTRAINT DF_RecordValidationType_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.RecordValidationType') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RecordValidationType') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordValidationType'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RecordValidationType ADD CONSTRAINT DF_RecordValidationType_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.RejectedRecord') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RejectedRecord') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RejectedRecord'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RejectedRecord ADD CONSTRAINT DF_RejectedRecord_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.RejectedRecord') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RejectedRecord') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RejectedRecord'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.RejectedRecord ADD CONSTRAINT DF_RejectedRecord_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.RejectedRecord') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.RejectedRecord') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.RejectedRecord'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.RejectedRecord ADD CONSTRAINT DF_RejectedRecord_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.SavedFilter') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.SavedFilter') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.SavedFilter'), N'IsDefault', 'ColumnId'))
                    ALTER TABLE dbo.SavedFilter ADD CONSTRAINT DF_SavedFilter_IsDefault DEFAULT (CONVERT([bit],(0))) FOR IsDefault;

                IF OBJECT_ID(N'dbo.SlowQueryLog') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.SlowQueryLog') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.SlowQueryLog'), N'OccurredAt', 'ColumnId'))
                    ALTER TABLE dbo.SlowQueryLog ADD CONSTRAINT DF_SlowQueryLog_OccurredAt DEFAULT (getutcdate()) FOR OccurredAt;

                IF OBJECT_ID(N'dbo.Tag') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Tag') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Tag'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Tag ADD CONSTRAINT DF_Tag_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.Tag') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Tag') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Tag'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.Tag ADD CONSTRAINT DF_Tag_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.Tag') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Tag') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Tag'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Tag ADD CONSTRAINT DF_Tag_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.Taxon') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Taxon') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.Taxon'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.Taxon ADD CONSTRAINT DF_Taxon_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonGroup') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonGroup') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonGroup'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonGroup ADD CONSTRAINT DF_TaxonGroup_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonGroup') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonGroup') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonGroup'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonGroup ADD CONSTRAINT DF_TaxonGroup_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.TaxonName') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonName') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonName'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonName ADD CONSTRAINT DF_TaxonName_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonomyState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonomyState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonomyState'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonomyState ADD CONSTRAINT DF_TaxonomyState_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonomyState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonomyState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonomyState'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.TaxonomyState ADD CONSTRAINT DF_TaxonomyState_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.TaxonomyState') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonomyState') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonomyState'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonomyState ADD CONSTRAINT DF_TaxonomyState_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;

                IF OBJECT_ID(N'dbo.TaxonPopularName') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonPopularName') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonPopularName'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonPopularName ADD CONSTRAINT DF_TaxonPopularName_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonProperty') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonProperty') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonProperty'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonProperty ADD CONSTRAINT DF_TaxonProperty_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonRank') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonRank') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonRank'), N'CreatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonRank ADD CONSTRAINT DF_TaxonRank_CreatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR CreatedAt;

                IF OBJECT_ID(N'dbo.TaxonRank') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonRank') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonRank'), N'IsDeleted', 'ColumnId'))
                    ALTER TABLE dbo.TaxonRank ADD CONSTRAINT DF_TaxonRank_IsDeleted DEFAULT ((0)) FOR IsDeleted;

                IF OBJECT_ID(N'dbo.TaxonRank') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.TaxonRank') AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.TaxonRank'), N'UpdatedAt', 'ColumnId'))
                    ALTER TABLE dbo.TaxonRank ADD CONSTRAINT DF_TaxonRank_UpdatedAt DEFAULT ('0001-01-01T00:00:00.0000000') FOR UpdatedAt;
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "__MigrationHistory");

        migrationBuilder.DropTable(
            name: "AnonymousExportSession");

        migrationBuilder.DropTable(
            name: "AreaCountCacheBucketMember");

        migrationBuilder.DropTable(
            name: "AreaCountCacheLevel1");

        migrationBuilder.DropTable(
            name: "AreaCountCacheLevel2");

        migrationBuilder.DropTable(
            name: "AreaCountCacheState");

        migrationBuilder.DropTable(
            name: "CommandLog");

        migrationBuilder.DropTable(
            name: "CsvExportJob");

        migrationBuilder.DropTable(
            name: "DataSource");

        migrationBuilder.DropTable(
            name: "DeletedItem");

        migrationBuilder.DropTable(
            name: "FAB4Exclude");

        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel0");

        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel1");

        migrationBuilder.DropTable(
            name: "FacetCountCacheLevel2");

        migrationBuilder.DropTable(
            name: "FacetCountCacheSpecies");

        migrationBuilder.DropTable(
            name: "FacetCountCacheState");

        migrationBuilder.DropTable(
            name: "Filter");

        migrationBuilder.DropTable(
            name: "FilterUsage");

        migrationBuilder.DropTable(
            name: "geometry_columns");

        migrationBuilder.DropTable(
            name: "HistoricalAreaLocation");

        migrationBuilder.DropTable(
            name: "ImportLog");

        migrationBuilder.DropTable(
            name: "ImportNotification");

        migrationBuilder.DropTable(
            name: "ImportProgress");

        migrationBuilder.DropTable(
            name: "ImportState");

        migrationBuilder.DropTable(
            name: "LocationAreas");

        migrationBuilder.DropTable(
            name: "LocationCountCacheLevel1");

        migrationBuilder.DropTable(
            name: "LocationCountCacheState");

        migrationBuilder.DropTable(
            name: "LocationListEntries");

        migrationBuilder.DropTable(
            name: "LocationLists");

        migrationBuilder.DropTable(
            name: "MapLayer");

        migrationBuilder.DropTable(
            name: "Maskeringsruter_16x16km");

        migrationBuilder.DropTable(
            name: "Maskeringsruter_4x4km");

        migrationBuilder.DropTable(
            name: "Maskeringsruter_8x8km");

        migrationBuilder.DropTable(
            name: "MediaFile");

        migrationBuilder.DropTable(
            name: "Notifications");

        migrationBuilder.DropTable(
            name: "ObservationBehaviors");

        migrationBuilder.DropTable(
            name: "ObservationDetails");

        migrationBuilder.DropTable(
            name: "ObservationEntityIndex");

        migrationBuilder.DropTable(
            name: "ObservationError");

        migrationBuilder.DropTable(
            name: "ObservationLink");

        migrationBuilder.DropTable(
            name: "ObservationProject");

        migrationBuilder.DropTable(
            name: "ObservationTags");

        migrationBuilder.DropTable(
            name: "ObservationTaxonHierarchy");

        migrationBuilder.DropTable(
            name: "ObservationTaxons");

        migrationBuilder.DropTable(
            name: "OrganizationAlias");

        migrationBuilder.DropTable(
            name: "ProcessRecordResult");

        migrationBuilder.DropTable(
            name: "ProcessSourceDataResult");

        migrationBuilder.DropTable(
            name: "ProsessEngineHistory");

        migrationBuilder.DropTable(
            name: "RecordNotificationType");

        migrationBuilder.DropTable(
            name: "RecordValidationType");

        migrationBuilder.DropTable(
            name: "ReprocessQueue");

        migrationBuilder.DropTable(
            name: "SavedFilter");

        migrationBuilder.DropTable(
            name: "SensitiveObservationData");

        migrationBuilder.DropTable(
            name: "SlowQueryLog");

        migrationBuilder.DropTable(
            name: "spatial_ref_sys");

        migrationBuilder.DropTable(
            name: "TaxonomyState");

        migrationBuilder.DropTable(
            name: "TaxonPopularName");

        migrationBuilder.DropTable(
            name: "TaxonProperty");

        migrationBuilder.DropTable(
            name: "Users");

        migrationBuilder.DropTable(
            name: "Area");

        migrationBuilder.DropTable(
            name: "MediaFileType");

        migrationBuilder.DropTable(
            name: "Behavior");

        migrationBuilder.DropTable(
            name: "Tag");

        migrationBuilder.DropTable(
            name: "Organization");

        migrationBuilder.DropTable(
            name: "RejectedRecord");

        migrationBuilder.DropTable(
            name: "Observation");

        migrationBuilder.DropTable(
            name: "AreaType");

        migrationBuilder.DropTable(
            name: "OrganizationType");

        migrationBuilder.DropTable(
            name: "BasisOfRecord");

        migrationBuilder.DropTable(
            name: "Category");

        migrationBuilder.DropTable(
            name: "Location");

        migrationBuilder.DropTable(
            name: "ObservationQualityType");

        migrationBuilder.DropTable(
            name: "TaxonName");

        migrationBuilder.DropTable(
            name: "CategoryType");

        migrationBuilder.DropTable(
            name: "Taxon");

        migrationBuilder.DropTable(
            name: "TaxonGroup");

        migrationBuilder.DropTable(
            name: "TaxonRank");
    }
}
