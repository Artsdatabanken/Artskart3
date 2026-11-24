import {
  afterNextRender,
  Component,
  CUSTOM_ELEMENTS_SCHEMA,
  ElementRef,
  Injector,
  signal,
  inject,
  computed,
  linkedSignal,
  input,
  output,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { ObservationService } from '../../services/observation/observation.service';
import { AreaService } from '../../services/area/area.service';
import { CategoryService, categoryIdsInFilterOrder } from '../../services/category/category.service';
import { TaxonGroupService } from '../../services/taxon-group/taxon-group.service';
import { BasisOfRecordService, basisOfRecordDisplayName } from '../../services/basis-of-record/basis-of-record.service';
import { BehaviorService, behaviorDisplayName } from '../../services/behavior/behavior.service';
import { FilterTotalService } from '../../services/filter-total/filter-total.service';
import { SearchFilterService } from '../../services/search-filter/search-filter.service';
import { MapViewService } from '../../services/map-view/map-view.service';
import {
  BasisOfRecordDto,
  BehaviorDto,
  CategoryDto,
  CategoryTypeDto,
  ObservationDto,
  ObservationListRequest,
  ObservationSortColumn,
  PagedObservationResponse,
  TaxonGroupDto,
} from '../../types/api.types';
import { LocaleDatePipe } from '../../pipes/locale-date.pipe';
import { MeterUnitPipe } from '../../pipes/meter-unit.pipe';
import { LookupNamePipe } from '../../pipes/lookup-name.pipe';
import { formatCollectors } from '../../helpers/collector/format-collectors';
import { localeFromLanguage } from '../../helpers/locale/locale';
import { registrationStatusFromId } from '../../helpers/registration-status/registration-status';
import { TableSort, idsInNameOrder, keepWhileSorting } from '../../helpers/table-sort/table-sort';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { RegistrationMarkerComponent } from '../registration-marker/registration-marker.component';
import { TooltipComponent } from '../tooltip/tooltip.component';
import { ListObservationDetailsComponent } from '../list-observation-details/list-observation-details.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';
import { SortHeaderComponent } from '../sort-header/sort-header.component';

/** Same limit as SearchConstants.MaxSortableObservations in the API. */
export const MAX_SORTABLE_OBSERVATIONS = 100_000;

const NEWEST_FIRST: TableSort<ObservationSortColumn> = { column: 'Date', descending: true };

interface ListColumn {
  id: ObservationSortColumn;
  label: string;
  class?: string;
  descendingFirst?: boolean;
}

const COLUMNS: readonly ListColumn[] = [
  { id: 'RegistrationStatus', label: 'listView.registrationStatus', class: 'registration-status-column' },
  { id: 'PopularName', label: 'listView.name' },
  { id: 'ScientificName', label: 'listView.scientificName' },
  { id: 'Author', label: 'listView.author' },
  { id: 'TaxonGroup', label: 'listView.taxonGroup' },
  { id: 'Category', label: 'listView.riskCategory' },
  { id: 'BasisOfRecord', label: 'listView.basisOfRecord' },
  { id: 'IndividualCount', label: 'listView.individualCount', class: 'right', descendingFirst: true },
  { id: 'Behavior', label: 'listView.behavior' },
  { id: 'Date', label: 'listView.date', descendingFirst: true },
  { id: 'Collector', label: 'listView.collector' },
  { id: 'Locality', label: 'listView.locality' },
  { id: 'CoordinatePrecision', label: 'listView.precision', class: 'right' },
  { id: 'Municipality', label: 'listView.municipality' },
  { id: 'County', label: 'listView.county' },
  { id: 'Institution', label: 'listView.institution' },
  { id: 'Dataset', label: 'listView.dataset' },
];

@Component({
  selector: 'app-list-view',
  imports: [
    TranslateModule,
    RouterLink,
    NgTemplateOutlet,
    LocaleDatePipe,
    MeterUnitPipe,
    LookupNamePipe,
    RiskCategoryBadgeComponent,
    RegistrationMarkerComponent,
    TooltipComponent,
    ListObservationDetailsComponent,
    LoadingIndicatorComponent,
    SortHeaderComponent,
  ],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './list-view.component.html',
  styleUrl: './list-view.component.css',
})
export class ListViewComponent {
  protected readonly translate = inject(TranslateService);
  private readonly observationService = inject(ObservationService);
  private readonly areaService = inject(AreaService);
  private readonly categoryService = inject(CategoryService);
  private readonly taxonGroupService = inject(TaxonGroupService);
  private readonly basisOfRecordService = inject(BasisOfRecordService);
  private readonly behaviorService = inject(BehaviorService);
  private readonly searchFilter = inject(SearchFilterService);
  private readonly filterTotal = inject(FilterTotalService);
  private readonly mapView = inject(MapViewService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly formatCollectors = formatCollectors;
  protected readonly registrationStatusFromId = registrationStatusFromId;
  protected readonly columns = COLUMNS;

  readonly active = input(true);

  /** Needed besides the URL change, which doesn't happen when the observation is already open. */
  readonly observationShown = output<void>();

  private readonly categoriesResource = rxResource<CategoryTypeDto[], void>({
    stream: () => this.categoryService.getCategories().pipe(catchError(() => of([]))),
  });

  private readonly taxonGroupsResource = rxResource<TaxonGroupDto[], void>({
    stream: () => this.taxonGroupService.getTaxonGroups().pipe(catchError(() => of([]))),
  });

  private readonly basisOfRecordsResource = rxResource<BasisOfRecordDto[], void>({
    stream: () => this.basisOfRecordService.getBasisOfRecords().pipe(catchError(() => of([]))),
  });

  private readonly behaviorsResource = rxResource<BehaviorDto[], void>({
    stream: () => this.behaviorService.getBehaviors().pipe(catchError(() => of([]))),
  });

  private readonly language = toSignal(this.translate.onLangChange);

  readonly categoryById = computed(() => {
    const map = new Map<number, CategoryDto>();
    for (const type of this.categoriesResource.value() ?? []) {
      for (const category of type.categories ?? []) {
        if (category.id !== undefined) {
          map.set(category.id, category);
        }
      }
    }
    return map;
  });

  readonly taxonGroupNameMap = computed(() => {
    const map = new Map<number, string>();
    for (const group of this.taxonGroupsResource.value() ?? []) {
      if (group.id != null && group.name) {
        map.set(group.id, group.name);
      }
    }
    return map;
  });

  readonly basisOfRecordNameMap = computed(() => {
    this.language();
    const translate = (key: string): string => this.translate.instant(key);
    const map = new Map<number, string>();
    for (const basisOfRecord of this.basisOfRecordsResource.value() ?? []) {
      if (basisOfRecord.id != null) map.set(basisOfRecord.id, basisOfRecordDisplayName(basisOfRecord, translate));
    }
    return map;
  });

  readonly behaviorNameMap = computed(() => {
    this.language();
    const translate = (key: string): string => this.translate.instant(key);
    const map = new Map<number, string>();
    for (const behavior of this.behaviorsResource.value() ?? []) {
      if (behavior.id != null) map.set(behavior.id, behaviorDisplayName(behavior, translate));
    }
    return map;
  });

  readonly areaNameMap = computed(() => {
    const map = new Map<string, string>();
    for (const m of this.areaService.municipalities()) {
      map.set(m.fid, m.name ?? m.fid);
    }
    for (const c of this.areaService.counties()) {
      map.set(c.fid, c.name ?? c.fid);
    }
    return map;
  });

  // Back to page 1 whenever the filter changes.
  readonly pageNumber = linkedSignal(() => {
    this.searchFilter.observationFilter();
    return 1;
  });
  readonly pageSizeOptions = [10, 25, 50];
  readonly resultsPerPage = signal(this.pageSizeOptions[0]);

  private readonly sort = signal(NEWEST_FIRST);

  /**
   * Selve filteret bygges i SearchFilterService, som deles med eksporten. Her
   * legges kun pagineringen og sorteringen på — de er unike for listevisningen.
   */
  private readonly searchParams = computed<ObservationListRequest>(
    () => ({
      ...this.searchFilter.observationFilter(),
      pageNumber: this.pageNumber(),
      resultsPerPage: this.resultsPerPage(),
      sort: this.isNewestFirst() ? undefined : { ...this.sort(), valueOrder: this.valueOrder() },
    }),
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  readonly observationsResource = rxResource<PagedObservationResponse, ObservationListRequest>({
    params: () => this.searchParams(),
    stream: ({ params }) => this.observationService.searchObservations(params),
  });

  private readonly response = keepWhileSorting(this.observationsResource, this.sort, () => [
    this.searchFilter.observationFilter(),
    this.resultsPerPage(),
  ]);
  readonly page = this.response.value;
  readonly isSorting = this.response.isSorting;

  private readonly sortLimitExceeded = computed(
    () => this.observationsResource.hasValue() && !!this.observationsResource.value().sortLimitExceeded,
  );

  /** With too many observations to sort, the API returns the newest first instead. */
  readonly shownSort = computed(() => (this.sortLimitExceeded() ? NEWEST_FIRST : this.sort()));

  readonly tooManyToSort = computed(() => {
    const total = this.filterTotal.isStale() ? null : this.filterTotal.total();
    return this.sortLimitExceeded() || (total ?? 0) > MAX_SORTABLE_OBSERVATIONS;
  });

  readonly sortColumnLabel = computed(() => COLUMNS.find((column) => column.id === this.sort().column)?.label ?? '');

  readonly hasNoResults = computed(() => {
    if (this.observationsResource.isLoading() || this.observationsResource.error() || !this.observationsResource.hasValue()) return false;
    return (this.observationsResource.value().items?.length ?? 0) === 0;
  });

  readonly totalVisiblePages = computed(() => {
    const lookahead = this.page()?.lookaheadCount ?? 0;
    return this.pageNumber() + lookahead;
  });

  readonly openObservationId = signal<number | null>(null);

  readonly pageObservationIds = computed(() => (this.page()?.items ?? []).flatMap((obs) => obs.id ?? []));

  readonly hasMorePages = computed(() => this.page()?.hasMorePages ?? false);

  changeSort(sort: TableSort<ObservationSortColumn>): void {
    this.sort.set(sort);
    this.pageNumber.set(1);
  }

  onPageChange(page: number) {
    this.pageNumber.set(page);
  }

  onPageSizeChange(size: number) {
    this.resultsPerPage.set(size);
    this.pageNumber.set(1);
  }

  openDetails(observation: ObservationDto): void {
    if (observation.id != null) this.openObservationId.set(observation.id);
  }

  closeDetails(): void {
    const id = this.openObservationId();
    this.openObservationId.set(null);
    afterNextRender(
      () => {
        const host = this.host.nativeElement;
        const button = host.querySelector(`.show-details[data-observation-id="${id}"]`) ?? host.querySelector('.show-details');
        button?.shadowRoot?.querySelector('button')?.focus();
      },
      { injector: this.injector },
    );
  }

  showOnMap(observation: ObservationDto, event: MouseEvent): void {
    // A modified click opens the link in a new tab or window, so this one stays as it is.
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    const { east, north } = observation.point ?? {};
    if (east != null && north != null) this.mapView.requestFitPoint(east, north, observation.coordinatePrecisionInMeters);
    this.observationShown.emit();
  }

  private isNewestFirst(): boolean {
    const { column, descending } = this.sort();
    return column === NEWEST_FIRST.column && descending === NEWEST_FIRST.descending;
  }

  /** The API doesn't know the category order or the names from the language files, so it needs to be told. */
  private valueOrder(): number[] | undefined {
    this.language();
    const translate = (key: string): string => this.translate.instant(key);
    const order = (names: ReadonlyMap<number, string>) => idsInNameOrder(names, localeFromLanguage(this.translate.currentLang));

    switch (this.sort().column) {
      case 'RegistrationStatus':
        return order(new Map([1, 2, 3].map((id) => [id, translate('observationList.' + registrationStatusFromId(id))])));
      case 'Category':
        return categoryIdsInFilterOrder(this.categoriesResource.value());
      case 'BasisOfRecord':
        return order(this.basisOfRecordNameMap());
      case 'Behavior':
        return order(this.behaviorNameMap());
      default:
        return undefined;
    }
  }

  getAreaName(fid: string | null | undefined): string {
    if (!fid) return '';
    return this.areaNameMap().get(fid) ?? fid;
  }

  getCategory(id: number | null | undefined): CategoryDto | undefined {
    if (id === null || id === undefined) return undefined;
    return this.categoryById().get(id);
  }

  getCategories(observation: ObservationDto): CategoryDto[] {
    return [...new Set([observation.categoryId, observation.alienSpeciesCategoryId])]
      .map((id) => this.getCategory(id))
      .filter((category): category is CategoryDto => category !== undefined);
  }
}
