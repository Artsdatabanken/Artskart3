import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, debounceTime } from 'rxjs';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';

/** How long a filter has to stay unchanged before it counts as used. */
export const USED_AFTER_MS = 10_000;

/**
 * Reports every filter the user applies, and again once it has stayed unchanged for `USED_AFTER_MS`,
 * so the API can count which combinations of filter types are used.
 */
@Service()
export class FilterUsageService {
  private readonly http = inject(HttpClient);
  private readonly filter$ = toObservable(inject(SearchFilterService).observationFilter);
  private started = false;

  start(): void {
    if (this.started) return;
    this.started = true;

    this.filter$.subscribe((filter) => this.report(filter, false));
    this.filter$.pipe(debounceTime(USED_AFTER_MS)).subscribe((filter) => this.report(filter, true));
  }

  private report(filter: ObservationSearchFilter, used: boolean): void {
    this.http
      .post<void>('/api/FilterUsage', filter, { params: { used } })
      .pipe(catchError(() => EMPTY))
      .subscribe();
  }
}
