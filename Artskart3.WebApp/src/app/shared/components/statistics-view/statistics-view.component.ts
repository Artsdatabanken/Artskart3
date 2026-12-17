import { Component, computed, CUSTOM_ELEMENTS_SCHEMA, inject, input, linkedSignal, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { rxResource, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { catchError, concat, debounceTime, exhaustMap, map, Observable, of, startWith, Subject, switchMap, tap } from 'rxjs';
import { localeFromLanguage } from '@shared/helpers/locale/locale';
import { TableSort, keepWhileSorting, sortRows } from '@shared/helpers/table-sort/table-sort';
import { LoggingService } from '@shared/logging.service';
import { CategoryService, categoryIdsInFilterOrder } from '../../services/category/category.service';
import { InstitutionService } from '../../services/institution/institution.service';
import { SearchFilterService } from '../../services/search-filter/search-filter.service';
import { SpeciesSort, StatisticsService } from '../../services/statistics/statistics.service';
import { TaxonGroupService } from '../../services/taxon-group/taxon-group.service';
import { ViewPreferencesService } from '../../services/view-preferences/view-preferences.service';
import {
  CategoryDto,
  CategoryTypeDto,
  InstitutionDto,
  ObservationSearchFilter,
  StatisticsOverviewDto,
  StatisticsSpeciesDto,
  StatisticsSpeciesSortColumn,
  TaxonGroupDto,
} from '../../types/api.types';
import { FormatNumberPipe } from '../../pipes/format-number.pipe';
import { LookupNamePipe } from '../../pipes/lookup-name.pipe';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';
import { SortHeaderComponent } from '../sort-header/sort-header.component';

export const STATISTICS_PAGE_SIZE = 15;

/** Same wait as the filter panel's counts, so quick clicks don't each start a count. */
export const STATISTICS_FILTER_DEBOUNCE_MS = 200;

interface SpeciesList {
  total: number;
  species: StatisticsSpeciesDto[];
  loadingMore: boolean;
  loadMoreFailed: boolean;
}

type ShortTable = 'years' | 'institutions' | 'taxonGroups';

const SPECIES_COLUMN_LABELS: Record<StatisticsSpeciesSortColumn, string> = {
  PopularName: 'statistics.columns.popularName',
  ScientificName: 'statistics.columns.scientificName',
  Author: 'statistics.columns.author',
  Category: 'statistics.columns.category',
  Count: 'statistics.columns.count',
};

@Component({
  selector: 'app-statistics-view',
  imports: [
    TranslateModule,
    NgTemplateOutlet,
    FormatNumberPipe,
    LookupNamePipe,
    RiskCategoryBadgeComponent,
    LoadingIndicatorComponent,
    SortHeaderComponent,
  ],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './statistics-view.component.html',
  styleUrl: './statistics-view.component.css',
})
export class StatisticsViewComponent {
  protected readonly translate = inject(TranslateService);
  private readonly statistics = inject(StatisticsService);
  private readonly searchFilter = inject(SearchFilterService);
  private readonly categoryService = inject(CategoryService);
  private readonly institutionService = inject(InstitutionService);
  private readonly taxonGroupService = inject(TaxonGroupService);
  private readonly preferences = inject(ViewPreferencesService);
  private readonly logger = inject(LoggingService);

  /** While hidden the tables keep their last result and nothing is fetched. */
  readonly active = input(true);
  readonly openStatisticsSections = this.preferences.openStatisticsSections;

  private readonly language = toSignal(this.translate.onLangChange.pipe(map((event) => event.lang)), {
    initialValue: this.translate.currentLang,
  });
  private readonly locale = computed(() => localeFromLanguage(this.language()));

  private readonly filter = computed(() => this.searchFilter.observationFilter(), {
    equal: (a, b) => JSON.stringify(a) === JSON.stringify(b),
  });

  private readonly settledFilter = toSignal(toObservable(this.filter).pipe(debounceTime(STATISTICS_FILTER_DEBOUNCE_MS)), {
    initialValue: this.filter(),
  });

  private readonly activeFilter = linkedSignal<ObservationSearchFilter | null, ObservationSearchFilter | undefined>({
    source: () => (this.active() ? this.settledFilter() : null),
    computation: (filter, previous) => filter ?? previous?.value,
  });

  readonly overview = rxResource<StatisticsOverviewDto, ObservationSearchFilter | undefined>({
    params: () => this.activeFilter(),
    stream: ({ params }) => this.statistics.getOverview(params),
  });

  private readonly loadMoreSpecies$ = new Subject<void>();

  readonly speciesSort = signal<TableSort<StatisticsSpeciesSortColumn>>({ column: 'Count', descending: true });
  readonly yearsSort = signal<TableSort<'year' | 'count'>>({ column: 'year', descending: true });
  readonly institutionsSort = signal<TableSort<'name' | 'count' | 'speciesCount'>>({ column: 'count', descending: true });
  readonly taxonGroupsSort = signal<TableSort<'name' | 'count' | 'share'>>({ column: 'name', descending: false });

  readonly species = rxResource<SpeciesList, { filter: ObservationSearchFilter; sort: SpeciesSort } | undefined>({
    params: () => {
      const filter = this.activeFilter();
      return filter && { filter, sort: { ...this.speciesSort(), categoryOrder: this.categoryOrder() } };
    },
    stream: ({ params }) => this.speciesPages(params.filter, params.sort),
  });

  private readonly shownSpecies = keepWhileSorting(this.species, this.speciesSort, this.activeFilter);
  readonly speciesList = this.shownSpecies.value;
  readonly isSortingSpecies = this.shownSpecies.isSorting;
  readonly speciesSortLabel = computed(() => SPECIES_COLUMN_LABELS[this.speciesSort().column]);

  private readonly categoriesResource = rxResource<CategoryTypeDto[], void>({
    stream: () => this.categoryService.getCategories().pipe(catchError(() => of([]))),
  });

  private readonly institutionsResource = rxResource<InstitutionDto[], void>({
    stream: () => this.institutionService.getInstitutions().pipe(catchError(() => of([]))),
  });

  private readonly taxonGroupsResource = rxResource<TaxonGroupDto[], void>({
    stream: () => this.taxonGroupService.getTaxonGroups().pipe(catchError(() => of([]))),
  });

  private readonly categoryById = computed(() => {
    const categories = new Map<number, CategoryDto>();
    for (const type of this.categoriesResource.value() ?? []) {
      for (const category of type.categories ?? []) {
        if (category.id != null) categories.set(category.id, category);
      }
    }
    return categories;
  });

  readonly institutionNames = computed(() => namesById(this.institutionsResource.value()));
  private readonly taxonGroupNames = computed(() => namesById(this.taxonGroupsResource.value()));

  private readonly overviewValue = computed(() => (this.overview.hasValue() ? this.overview.value() : undefined));

  private readonly shown = linkedSignal<Record<ShortTable, number>>(() => {
    this.overviewValue();
    return { years: STATISTICS_PAGE_SIZE, institutions: STATISTICS_PAGE_SIZE, taxonGroups: STATISTICS_PAGE_SIZE };
  });

  private readonly allYears = computed(() =>
    sortRows(this.overviewValue()?.years ?? [], this.yearsSort(), (row, column) => row[column], this.locale()),
  );

  private readonly allInstitutions = computed(() => {
    const names = this.institutionNames();
    return sortRows(
      this.overviewValue()?.institutions ?? [],
      this.institutionsSort(),
      (row, column) => (column === 'name' ? (names.get(row.id ?? 0) ?? String(row.id ?? '')) : row[column]),
      this.locale(),
    );
  });

  /** With each group's share of the selection. */
  private readonly allTaxonGroups = computed(() => {
    const groups = this.overviewValue()?.taxonGroups ?? [];
    const names = this.taxonGroupNames();
    const locale = this.locale();
    const percent = new Intl.NumberFormat(locale, { style: 'percent', minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const total = groups.reduce((sum, group) => sum + (group.count ?? 0), 0);

    const rows = groups.map((group) => ({
      id: group.id ?? 0,
      name: names.get(group.id ?? 0) ?? String(group.id ?? ''),
      count: group.count ?? 0,
      share: total > 0 ? percent.format((group.count ?? 0) / total) : '',
    }));
    return sortRows(rows, this.taxonGroupsSort(), (row, column) => (column === 'name' ? row.name : row.count), locale);
  });

  readonly years = computed(() => this.allYears().slice(0, this.shown().years));
  readonly institutions = computed(() => this.allInstitutions().slice(0, this.shown().institutions));
  readonly taxonGroups = computed(() => this.allTaxonGroups().slice(0, this.shown().taxonGroups));

  readonly totals = computed<Record<ShortTable, number>>(() => ({
    years: this.allYears().length,
    institutions: this.allInstitutions().length,
    taxonGroups: this.allTaxonGroups().length,
  }));

  /** Read by screen readers after "Load more", since the new rows appear without moving focus. */
  readonly announcement = linkedSignal(() => {
    this.activeFilter();
    return '';
  });

  showMore(table: ShortTable): void {
    const shown = Math.min(this.shown()[table] + STATISTICS_PAGE_SIZE, this.totals()[table]);
    this.shown.update((current) => ({ ...current, [table]: shown }));
    this.announceShowing(table, shown, this.totals()[table]);
  }

  loadMoreSpecies(): void {
    this.loadMoreSpecies$.next();
  }

  setStatisticsSection(section: string, event: Event): void {
    const item = event.currentTarget;
    if (!(item instanceof HTMLElement) || !('open' in item) || typeof item.open !== 'boolean') {
      this.logger.error('Invalid accordion toggle event', 'StatisticsViewComponent', section);
      return;
    }
    this.preferences.setStatisticsSectionOpen(section, item.open);
  }

  categoryFor(id: number | null | undefined): CategoryDto | undefined {
    return id == null ? undefined : this.categoryById().get(id);
  }

  private categoryOrder(): number[] | undefined {
    return this.speciesSort().column === 'Category' ? categoryIdsInFilterOrder(this.categoriesResource.value()) : undefined;
  }

  /** Later pages are appended. A failed page keeps the rows already loaded. */
  private speciesPages(filter: ObservationSearchFilter, sort: SpeciesSort): Observable<SpeciesList> {
    const page = (skip: number) => this.statistics.getSpecies(filter, sort, skip, STATISTICS_PAGE_SIZE);

    return page(0).pipe(
      switchMap((first) => {
        let list: SpeciesList = { total: first.total ?? 0, species: first.species, loadingMore: false, loadMoreFailed: false };

        return this.loadMoreSpecies$.pipe(
          // Clicks while a page is loading are ignored.
          exhaustMap(() =>
            concat(
              of({ ...list, loadingMore: true, loadMoreFailed: false }),
              page(list.species.length).pipe(
                map((next): SpeciesList => {
                  // The list can change between pages, for example after a cache rebuild.
                  const loaded = new Set(list.species.map((row) => row.taxonId));
                  const species = [...list.species, ...next.species.filter((row) => !loaded.has(row.taxonId))];
                  this.announceShowing('species', species.length, next.total ?? list.total);
                  return { total: next.total ?? list.total, species, loadingMore: false, loadMoreFailed: false };
                }),
                catchError(() => of({ ...list, loadingMore: false, loadMoreFailed: true })),
              ),
            ),
          ),
          tap((next) => (list = next)),
          startWith(list),
        );
      }),
    );
  }

  private announceShowing(table: ShortTable | 'species', shown: number, total: number): void {
    const format = new Intl.NumberFormat(this.locale());
    this.announcement.set(
      this.translate.instant(`statistics.${table}.showing`, { shown: format.format(shown), total: format.format(total) }),
    );
  }
}

function namesById(items: { id?: number; name?: string | null }[] | undefined): Map<number, string> {
  const names = new Map<number, string>();
  for (const item of items ?? []) {
    if (item.id != null && item.name) names.set(item.id, item.name);
  }
  return names;
}
