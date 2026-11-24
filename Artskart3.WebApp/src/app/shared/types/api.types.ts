import type { components } from './api.generated';

export type ObservationDto = components['schemas']['ObservationDto'] & {
  alienSpeciesCategoryId?: number | null;
};
export interface ObservationAssessmentDto {
  categoryId: number;
  categoryCode: string;
  categoryTypeId: number;
  assessmentUrl?: string | null;
}

export type ObservationDetailDto = components['schemas']['ObservationDetailDto'] & {
  categoryId?: number | null;
  assessments?: ObservationAssessmentDto[] | null;
};
export type ObservationMediaDto = components['schemas']['ObservationMediaDto'];
export type ObservationPointDto = components['schemas']['ObservationPointDto'];
export type ObservationAnnotationDto = components['schemas']['ObservationAnnotationDto'];
export type ObservationAnnotationChangeDto = components['schemas']['ObservationAnnotationChangeDto'];
export type PagedObservationResponse = components['schemas']['PagedObservationResponseDto'];
export type ObservationImageDto = components['schemas']['ObservationImageDto'];
export type PagedObservationImageResponse = components['schemas']['PagedObservationImageResponseDto'];
export type CategoryTypeDto = components['schemas']['CategoryTypeDto'];
export type CategoryDto = components['schemas']['CategoryDto'];
export type AreaResponseDto = components['schemas']['AreaResponseDto'];
export type AreaMarkerDto = components['schemas']['AreaMarkerDto'];
export type CentroidDto = components['schemas']['CentroidDto'];
export type AreaTypeDto = components['schemas']['AreaTypeDto'];
export type AreaDto = components['schemas']['AreaDto'];
export type CoordinatePrecisionDto = components['schemas']['CoordinatePrecisionDto'];
export type InstitutionDto = components['schemas']['InstitutionDto'];
export type OrganizationDto = components['schemas']['OrganizationDto'];
export type CatalogNumberMatchDto = components['schemas']['CatalogNumberMatchDto'];
export type BehaviorDto = components['schemas']['BehaviorDto'];
export type BasisOfRecordDto = components['schemas']['BasisOfRecordDto'];
export type TaxonGroupDto = components['schemas']['TaxonGroupDto'];
export type CsvExportJobDto = components['schemas']['CsvExportJobDto'];
export type StartExportRequestDto = components['schemas']['StartExportRequestDto'];
export type StartExportResponseDto = components['schemas']['StartExportResponseDto'];
export type ExportSummaryDto = components['schemas']['ExportSummaryDto'];
export type ObservationSearchFilter = components['schemas']['ObservationSearchFilterDto'];
export type ObservationListRequest = components['schemas']['ObservationListRequestDto'];
export type ObservationSortColumn = components['schemas']['ObservationSortColumn'];
export type HiddenObservationFilter = components['schemas']['HiddenObservationFilter'];
export type NotificationModel = components['schemas']['NotificationDto'];
export type ObservationSummaryRowDto = components['schemas']['ObservationSummaryRowDto'];
export type ObservationSummaryItemDto = components['schemas']['ObservationSummaryItemDto'];
export type ObservationSummaryPageRequestDto = components['schemas']['ObservationSummaryPageRequestDto'];
export type ObservationListInfoDto = components['schemas']['ObservationListInfoDto'] & {
  alienSpeciesCategoryId?: number | null;
  alienSpeciesCategoryName?: string | null;
  alienSpeciesCategoryCode?: string | null;
};
export type LocationCountResult = components['schemas']['LocationCountDto'];
export type SavedFilterDto = components['schemas']['SavedFilterDto'];
export type SharedSavedFilterDto = components['schemas']['SharedSavedFilterDto'];
export type CreateSavedFilterRequestDto = components['schemas']['CreateSavedFilterRequestDto'];
export type MapExtentDto = components['schemas']['MapExtentDto'];
export type CadastralUnitDto = components['schemas']['CadastralUnitDto'];
export type AreaSearchResultDto = components['schemas']['AreaSearchResultDto'];
export type RestrictedAreaOutlineDto = components['schemas']['RestrictedAreaOutlineDto'];
export type MapLayerDto = components['schemas']['MapLayerDto'];
export type CustomAreaLookupDto = components['schemas']['CustomAreaLookupDto'];

export type SpeciesDto = components['schemas']['SpeciesDto'];
export type VernacularNameDto = components['schemas']['VernacularNameDto'];

// Export status enum
export const CSV_EXPORT_STATUS = {
  Pending: 0,
  Processing: 1,
  Complete: 2,
  Failed: 3,
  Cancelled: 4,
} as const;

export type CsvExportStatus = (typeof CSV_EXPORT_STATUS)[keyof typeof CSV_EXPORT_STATUS];

export interface TaxonTreeNodeDto {
  id: number;
  validScientificName?: string | null;
  preferredPopularName?: string | null;
  taxonRankId: number;
  taxonGroupId: number;
  cumulativeObservationCount?: number | null;
  existsInCountry: boolean;
  hasChildren: boolean;
  children: TaxonTreeNodeDto[];
}

/** Foreldrekjeden for et taxon, fra rotnivå til nærmeste forelder. */
export type TaxonAncestryDto = components['schemas']['TaxonAncestryDto'];
export type FacetBucketDto = components['schemas']['FacetBucketDto'];
export type StatisticsOverviewDto = components['schemas']['StatisticsOverviewDto'];
export type StatisticsSpeciesDto = components['schemas']['StatisticsSpeciesDto'];
export type StatisticsSpeciesPageDto = components['schemas']['StatisticsSpeciesPageDto'];
export type StatisticsSpeciesSortColumn = components['schemas']['StatisticsSpeciesSortColumn'];
