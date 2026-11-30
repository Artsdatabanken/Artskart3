-- Gjenoppretter defaultverdiene paa kolonnene.
--
-- HVORFOR: squashen til InitialBaseline mistet 125 av 141 defaultverdier. De er
-- lastbaerende: INSERT-en i DerivedTableSql lister 19 kolonner i
-- ObservationEntityIndex og utelater Introduced, Sensitive,
-- UncertainIdentification, ChangedByAnnotation og HiddenByAnnotation, som dermed
-- fikk verdien sin fra databasens default. Uten dem feiler publiseringen med
-- 'Cannot insert the value NULL into column'.
--
-- Definisjonene er hentet ORDRETT fra Artskart3IndexProdLikeTestMigrations, ikke
-- skrevet for haand.
--
-- IDEMPOTENT: hopper over kolonner som alt har en default, uansett hva den heter.
-- Samme skript ligger i InitialBaseline, saa en ny base trenger det ikke.

SET NOCOUNT ON;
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
