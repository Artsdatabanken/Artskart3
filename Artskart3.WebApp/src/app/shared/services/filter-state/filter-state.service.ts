import { Injectable, computed, signal } from '@angular/core';
import { AreaSearchResultDto, HiddenObservationFilter } from '../../types/api.types';

export type ImageFilterOption = 'all' | 'withImage' | 'withoutImage';
export type AnnotationFilterOption = 'all' | 'excludeHidden' | 'hidden' | 'annotated';

/** The API excludes hidden observations unless told otherwise, so this option sends nothing. */
export const DEFAULT_ANNOTATION_FILTER: AnnotationFilterOption = 'excludeHidden';

export type SensitiveFilterOption = 'all' | 'sensitive' | 'notSensitive';

/**
 * Artsbestemmelse og opprinnelse. Backend og filterbyggingen støtter begge;
 * sidebaren har ennå ingen kontroll som setter dem, så de står alltid på 'all'
 * inntil den kobles på.
 *
 * Polariteten følger taggene, slik gamle Artskart tolket dem: 'uncertain' er
 * funn merket med UnsureIdentification, og 'certain' er fravær av den taggen.
 * Tilsvarende er 'introduced' taggen Unspontaneus, og 'natural' fravær av den.
 */
export type IdentificationFilterOption = 'all' | 'uncertain' | 'certain';
export type OriginFilterOption = 'all' | 'introduced' | 'natural';

/** A filter value picked by searching. The name is only for display; the id is what gets sent. */
export interface NamedId {
  id: number;
  name: string;
}

export function imageFilterToWithImages(option: ImageFilterOption): boolean | undefined {
  if (option === 'withImage') return true;
  if (option === 'withoutImage') return false;
  return undefined;
}

export function withImagesToImageFilter(withImages: boolean | null | undefined): ImageFilterOption {
  if (withImages === true) return 'withImage';
  if (withImages === false) return 'withoutImage';
  return 'all';
}

export function annotationFilterToHiddenObservations(option: AnnotationFilterOption): HiddenObservationFilter | undefined {
  if (option === 'all') return 'Include';
  if (option === 'hidden') return 'Only';
  return undefined;
}

export function annotationFilterToChangedByAnnotation(option: AnnotationFilterOption): boolean | undefined {
  return option === 'annotated' ? true : undefined;
}

/** Saved filters may have `changedByAnnotation: false`, which no longer has an option and falls back to the default. */
export function toAnnotationFilter(
  hiddenObservations: HiddenObservationFilter | null | undefined,
  changedByAnnotation: boolean | null | undefined,
): AnnotationFilterOption {
  if (hiddenObservations === 'Include') return 'all';
  if (hiddenObservations === 'Only') return 'hidden';
  return changedByAnnotation === true ? 'annotated' : DEFAULT_ANNOTATION_FILTER;
}

export function sensitiveFilterToSensitive(option: SensitiveFilterOption): boolean | undefined {
  if (option === 'sensitive') return true;
  if (option === 'notSensitive') return false;
  return undefined;
}

export function sensitiveToSensitiveFilter(sensitive: boolean | null | undefined): SensitiveFilterOption {
  if (sensitive === true) return 'sensitive';
  if (sensitive === false) return 'notSensitive';
  return 'all';
}

export function identificationFilterToUncertainIdentification(option: IdentificationFilterOption): boolean | undefined {
  if (option === 'uncertain') return true;
  if (option === 'certain') return false;
  return undefined;
}

export function uncertainIdentificationToIdentificationFilter(
  uncertainIdentification: boolean | null | undefined,
): IdentificationFilterOption {
  if (uncertainIdentification === true) return 'uncertain';
  if (uncertainIdentification === false) return 'certain';
  return 'all';
}

export function originFilterToIntroduced(option: OriginFilterOption): boolean | undefined {
  if (option === 'introduced') return true;
  if (option === 'natural') return false;
  return undefined;
}

export function introducedToOriginFilter(introduced: boolean | null | undefined): OriginFilterOption {
  if (introduced === true) return 'introduced';
  if (introduced === false) return 'natural';
  return 'all';
}

@Injectable({
  providedIn: 'root',
})
export class FilterStateService {
  readonly selectedCategoryIds = signal<number[]>([]);
  readonly selectedCountyIds = signal<string[]>([]);
  readonly selectedMunicipalityIds = signal<string[]>([]);
  readonly selectedInstitutionIds = signal<number[]>([]);
  readonly selectedBehaviorIds = signal<number[]>([]);
  readonly selectedBasisOfRecordIds = signal<number[]>([]);
  readonly selectedRegistrationStatusId = signal<number | null>(null);
  readonly selectedTaxonGroupIds = signal<number[]>([]);
  readonly selectedOceanAreaIds = signal<string[]>([]);
  // Protected areas by fid, like "Naturbase VV00001234". AreaService has the names.
  readonly selectedRestrictedAreaIds = signal<string[]>([]);
  // Matrikkelnummer like 1101-1/2. The id doubles as the label.
  readonly selectedCadastralUnitIds = signal<string[]>([]);
  // Historical counties and municipalities. Only the id is sent; the rest is for the chip,
  // and is empty until a saved filter's areas have been looked up.
  readonly selectedHistoricalAreas = signal<AreaSearchResultDto[]>([]);
  readonly selectedHistoricalAreaIds = computed(() => this.selectedHistoricalAreas().map((area) => area.id!), { equal: sameIds });
  // A polygon drawn on the map, as WKT in EPSG:25833. Narrows down all the other filters.
  readonly customAreaWkt = signal<string | null>(null);
  // Counts every time the polygon is set or cleared, also to the same value, so an answer
  // to an older size check, or a polygon rejected by one, can be told apart from the current one.
  private readonly customAreaChanges = signal(0);
  readonly customAreaVersion = this.customAreaChanges.asReadonly();
  readonly selectedTaxonIds = signal<number[]>([]);
  readonly includeDescendantTaxa = signal(true);
  // Without selected taxa the setting changes nothing, so it only counts as a filter with them.
  readonly excludesDescendantTaxa = computed(() => !this.includeDescendantTaxa() && this.selectedTaxonIds().length > 0);
  readonly coordinatePrecisionFrom = signal<number | null>(null);
  readonly coordinatePrecisionTo = signal<number | null>(null);
  readonly periodFrom = signal<number | null>(null);
  readonly periodTo = signal<number | null>(null);
  readonly selectedProjects = signal<NamedId[]>([]);
  readonly selectedDatasets = signal<NamedId[]>([]);
  // Only the ids, so a name arriving later doesn't count as a filter change.
  readonly selectedProjectIds = computed(() => idsOf(this.selectedProjects()), { equal: sameIds });
  readonly selectedDatasetIds = computed(() => idsOf(this.selectedDatasets()), { equal: sameIds });
  // The selected datasets are left out instead. Only links and saved filters set this.
  readonly excludeDatasets = signal(false);
  readonly excludesSelectedDatasets = computed(() => this.excludeDatasets() && this.selectedDatasets().length > 0);
  // The catalog number is only for display; the observation ids are what gets sent.
  readonly catalogNumber = signal<string>('');
  readonly catalogObservationIds = signal<number[]>([]);
  readonly imageFilter = signal<ImageFilterOption>('all');
  readonly annotationFilter = signal<AnnotationFilterOption>(DEFAULT_ANNOTATION_FILTER);
  readonly sensitiveFilter = signal<SensitiveFilterOption>('all');
  readonly identificationFilter = signal<IdentificationFilterOption>('all');
  readonly originFilter = signal<OriginFilterOption>('all');
  readonly selectedMonths = signal<number[]>([]);

  toggleCategory(id: number): void {
    this.selectedCategoryIds.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  addCategory(id: number): void {
    this.selectedCategoryIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  addCategories(ids: readonly number[]): void {
    this.selectedCategoryIds.update((current) => withIds(current, ids));
  }

  removeCategory(id: number): void {
    this.selectedCategoryIds.update((ids) => {
      if (!ids.includes(id)) return ids;
      return ids.filter((i) => i !== id);
    });
  }

  removeCategories(ids: ReadonlySet<number>): void {
    this.selectedCategoryIds.update((current) => current.filter((id) => !ids.has(id)));
  }

  clearCategories(): void {
    this.selectedCategoryIds.set([]);
  }

  toggleCounty(fid: string): void {
    this.selectedCountyIds.update((ids) => (ids.includes(fid) ? ids.filter((i) => i !== fid) : [...ids, fid]));
  }

  addCounty(fid: string): void {
    this.selectedCountyIds.update((ids) => (ids.includes(fid) ? ids : [...ids, fid]));
  }

  removeCounty(fid: string): void {
    this.selectedCountyIds.update((ids) => {
      if (!ids.includes(fid)) return ids;
      return ids.filter((i) => i !== fid);
    });
  }

  toggleMunicipality(fid: string): void {
    this.selectedMunicipalityIds.update((ids) => (ids.includes(fid) ? ids.filter((i) => i !== fid) : [...ids, fid]));
  }

  addMunicipality(fid: string): void {
    this.selectedMunicipalityIds.update((ids) => (ids.includes(fid) ? ids : [...ids, fid]));
  }

  removeMunicipality(fid: string): void {
    this.selectedMunicipalityIds.update((ids) => {
      if (!ids.includes(fid)) return ids;
      return ids.filter((i) => i !== fid);
    });
  }

  toggleInstitution(id: number): void {
    this.selectedInstitutionIds.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  addInstitution(id: number): void {
    this.selectedInstitutionIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  removeInstitution(id: number): void {
    this.selectedInstitutionIds.update((ids) => {
      if (!ids.includes(id)) return ids;
      return ids.filter((i) => i !== id);
    });
  }

  clearInstitutions(): void {
    this.selectedInstitutionIds.set([]);
  }

  toggleBehavior(id: number): void {
    this.selectedBehaviorIds.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  addBehavior(id: number): void {
    this.selectedBehaviorIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  addBehaviors(ids: readonly number[]): void {
    this.selectedBehaviorIds.update((current) => withIds(current, ids));
  }

  removeBehavior(id: number): void {
    this.selectedBehaviorIds.update((ids) => {
      if (!ids.includes(id)) return ids;
      return ids.filter((i) => i !== id);
    });
  }

  clearBehaviors(): void {
    this.selectedBehaviorIds.set([]);
  }

  toggleBasisOfRecord(id: number): void {
    this.selectedBasisOfRecordIds.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  addBasisOfRecord(id: number): void {
    this.selectedBasisOfRecordIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  addBasisOfRecords(ids: readonly number[]): void {
    this.selectedBasisOfRecordIds.update((current) => withIds(current, ids));
  }

  removeBasisOfRecord(id: number): void {
    this.selectedBasisOfRecordIds.update((ids) => {
      if (!ids.includes(id)) return ids;
      return ids.filter((i) => i !== id);
    });
  }

  clearBasisOfRecords(): void {
    this.selectedBasisOfRecordIds.set([]);
  }

  setRegistrationStatus(id: number | null): void {
    this.selectedRegistrationStatusId.set(id);
  }

  clearRegistrationStatus(): void {
    this.selectedRegistrationStatusId.set(null);
  }

  toggleTaxonGroup(id: number): void {
    this.selectedTaxonGroupIds.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  addTaxonGroup(id: number): void {
    this.selectedTaxonGroupIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  addTaxonGroups(ids: readonly number[]): void {
    this.selectedTaxonGroupIds.update((current) => withIds(current, ids));
  }

  removeTaxonGroup(id: number): void {
    this.selectedTaxonGroupIds.update((ids) => {
      if (!ids.includes(id)) return ids;
      return ids.filter((i) => i !== id);
    });
  }

  clearTaxonGroups(): void {
    this.selectedTaxonGroupIds.set([]);
  }

  toggleOceanArea(fid: string): void {
    this.selectedOceanAreaIds.update((ids) => (ids.includes(fid) ? ids.filter((i) => i !== fid) : [...ids, fid]));
  }

  addOceanArea(fid: string): void {
    this.selectedOceanAreaIds.update((ids) => (ids.includes(fid) ? ids : [...ids, fid]));
  }

  clearOceanAreas(): void {
    this.selectedOceanAreaIds.set([]);
  }

  addRestrictedArea(fid: string): void {
    this.selectedRestrictedAreaIds.update((ids) => (ids.includes(fid) ? ids : [...ids, fid]));
  }

  removeRestrictedArea(fid: string): void {
    this.selectedRestrictedAreaIds.update((ids) => ids.filter((i) => i !== fid));
  }

  addCadastralUnit(id: string): void {
    this.selectedCadastralUnitIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
  }

  removeCadastralUnit(id: string): void {
    this.selectedCadastralUnitIds.update((ids) => ids.filter((i) => i !== id));
  }

  addHistoricalArea(area: AreaSearchResultDto): void {
    this.selectedHistoricalAreas.update((areas) => (areas.some((a) => a.id === area.id) ? areas : [...areas, area]));
  }

  removeHistoricalArea(id: number): void {
    this.selectedHistoricalAreas.update((areas) => areas.filter((a) => a.id !== id));
  }

  /** Fills in a selected area once it has been looked up. Does nothing if it was removed meanwhile. */
  setHistoricalArea(area: AreaSearchResultDto): void {
    this.selectedHistoricalAreas.update((areas) => areas.map((a) => (a.id === area.id ? area : a)));
  }

  setCustomArea(wkt: string | null): void {
    this.customAreaWkt.set(wkt);
    this.customAreaChanges.update((n) => n + 1);
  }

  clearCustomArea(): void {
    this.setCustomArea(null);
  }

  addTaxon(taxonId: number): void {
    this.selectedTaxonIds.update((ids) => (ids.includes(taxonId) ? ids : [...ids, taxonId]));
  }

  removeTaxon(taxonId: number): void {
    this.selectedTaxonIds.update((ids) => ids.filter((id) => id !== taxonId));
  }

  setTaxons(ids: number[]): void {
    this.selectedTaxonIds.set([...ids]);
  }

  clearTaxons(): void {
    this.selectedTaxonIds.set([]);
  }

  setIncludeDescendantTaxa(value: boolean): void {
    this.includeDescendantTaxa.set(value);
  }

  clearAreas(): void {
    this.selectedCountyIds.set([]);
    this.selectedMunicipalityIds.set([]);
    this.selectedOceanAreaIds.set([]);
    this.selectedRestrictedAreaIds.set([]);
    this.selectedCadastralUnitIds.set([]);
    this.selectedHistoricalAreas.set([]);
    this.clearCustomArea();
  }

  clearMunicipalities(): void {
    this.selectedMunicipalityIds.set([]);
  }

  removeCounties(fids: ReadonlySet<string>): void {
    this.selectedCountyIds.update((ids) => ids.filter((id) => !fids.has(id)));
  }

  setCoordinatePrecision(from: number | null, to: number | null): void {
    this.coordinatePrecisionFrom.set(from);
    this.coordinatePrecisionTo.set(to);
  }

  clearCoordinatePrecision(): void {
    this.coordinatePrecisionFrom.set(null);
    this.coordinatePrecisionTo.set(null);
  }

  setPeriod(from: number | null, to: number | null): void {
    this.periodFrom.set(from);
    this.periodTo.set(to);
  }

  toggleMonth(month: number): void {
    this.selectedMonths.update((months) => (months.includes(month) ? months.filter((m) => m !== month) : [...months, month]));
  }

  clearMonths(): void {
    this.selectedMonths.set([]);
  }

  clearPeriodYears(): void {
    this.periodFrom.set(null);
    this.periodTo.set(null);
  }

  clearPeriod(): void {
    this.clearPeriodYears();
    this.clearMonths();
  }

  addProject(project: NamedId): void {
    this.selectedProjects.update((projects) => addNamed(projects, project));
  }

  removeProject(id: number): void {
    this.selectedProjects.update((projects) => projects.filter((p) => p.id !== id));
  }

  setProjectName(id: number, name: string): void {
    this.selectedProjects.update((projects) => renameNamed(projects, id, name));
  }

  /** Picking a dataset means showing it, so it replaces datasets that were excluded. */
  addDataset(dataset: NamedId): void {
    const included = this.excludeDatasets() ? [] : this.selectedDatasets();
    this.excludeDatasets.set(false);
    this.selectedDatasets.set(addNamed(included, dataset));
  }

  removeDataset(id: number): void {
    this.selectedDatasets.update((datasets) => datasets.filter((d) => d.id !== id));
  }

  setExcludeDatasets(value: boolean): void {
    this.excludeDatasets.set(value);
  }

  setDatasetName(id: number, name: string): void {
    this.selectedDatasets.update((datasets) => renameNamed(datasets, id, name));
  }

  setCatalogNumber(value: string): void {
    this.catalogNumber.set(value);
  }

  setCatalogObservationIds(ids: number[]): void {
    this.catalogObservationIds.set(ids);
  }

  setImageFilter(value: ImageFilterOption): void {
    this.imageFilter.set(value);
  }

  setAnnotationFilter(value: AnnotationFilterOption): void {
    this.annotationFilter.set(value);
  }

  setSensitiveFilter(value: SensitiveFilterOption): void {
    this.sensitiveFilter.set(value);
  }

  setIdentificationFilter(value: IdentificationFilterOption): void {
    this.identificationFilter.set(value);
  }

  setOriginFilter(value: OriginFilterOption): void {
    this.originFilter.set(value);
  }

  clearOtherFindProperties(): void {
    this.selectedProjects.set([]);
    this.selectedDatasets.set([]);
    this.setExcludeDatasets(false);
    this.catalogNumber.set('');
    this.catalogObservationIds.set([]);
    this.imageFilter.set('all');
    this.annotationFilter.set(DEFAULT_ANNOTATION_FILTER);
    this.sensitiveFilter.set('all');
    this.identificationFilter.set('all');
    this.originFilter.set('all');
  }

  clearAll(): void {
    this.clearCategories();
    this.clearAreas();
    this.clearInstitutions();
    this.clearBehaviors();
    this.clearBasisOfRecords();
    this.clearRegistrationStatus();
    this.clearTaxonGroups();
    this.clearCoordinatePrecision();
    this.clearPeriod();
    this.clearTaxons();
    this.setIncludeDescendantTaxa(true);
    this.clearOtherFindProperties();
  }
}

function idsOf(items: NamedId[]): number[] {
  return items.map((item) => item.id);
}

export function sameIds(a: number[], b: number[]): boolean {
  return a.length === b.length && a.every((id, i) => id === b[i]);
}

// Returns the same array when nothing is missing, so the signal doesn't fire a new search.
function withIds(current: number[], ids: readonly number[]): number[] {
  const missing = ids.filter((id) => !current.includes(id));
  return missing.length === 0 ? current : [...current, ...missing];
}

function addNamed(items: NamedId[], item: NamedId): NamedId[] {
  return items.some((existing) => existing.id === item.id) ? items : [...items, item];
}

function renameNamed(items: NamedId[], id: number, name: string): NamedId[] {
  return items.map((item) => (item.id === id ? { ...item, name } : item));
}
