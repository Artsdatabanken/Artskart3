import { HttpClient } from '@angular/common/http';
import { Service, computed, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, debounceTime, distinctUntilChanged, map, switchMap } from 'rxjs';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';
import { FacetCountsResponse } from '../facet-count/facet-count.service';

interface LoadedTotal {
  filter: ObservationSearchFilter;
  total: number | null;
  first: boolean;
}

/** Follows the filter, not the map extent. */
@Service()
export class FilterTotalService {
  private readonly http = inject(HttpClient);
  private readonly searchFilter = inject(SearchFilterService);

  private readonly loaded = toSignal(
    toObservable(this.searchFilter.observationFilter).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      debounceTime(200),
      switchMap((filter) =>
        this.http.post<FacetCountsResponse>('/api/Search/FacetCounts', filter, { params: { includeTotal: 'true' } }).pipe(
          map((response) => ({ filter, total: response.total })),
          // No emission, so the previous total stays and isStale marks it.
          catchError(() => EMPTY),
        ),
      ),
      map((loaded, index): LoadedTotal | null => ({ ...loaded, first: index === 0 })),
    ),
    { initialValue: null },
  );

  readonly total = computed(() => this.loaded()?.total ?? null);

  /** True when the total shown belongs to another filter than the selected one. */
  readonly isStale = computed(() => {
    const loaded = this.loaded();
    return loaded !== null && JSON.stringify(loaded.filter) !== JSON.stringify(this.searchFilter.observationFilter());
  });

  /** The total for the status message: null for the first total and while a new one loads. */
  readonly totalAfterFilterChange = computed(() => {
    const loaded = this.loaded();
    return loaded && !loaded.first && !this.isStale() ? loaded.total : null;
  });
}
