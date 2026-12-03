import { HttpClient, HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import { Service, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { Observable, catchError, of, tap, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { CreateSavedFilterRequestDto, SavedFilterDto, SharedSavedFilterDto } from '../../types/api.types';
import { isSavedFilterId } from '../../utils/filter-link';

@Service()
export class SavedFilterService {
  private readonly http = inject(HttpClient);
  private readonly authService = inject(AuthService);
  private readonly searchFilter = inject(SearchFilterService);
  private readonly mapView = inject(MapViewService);
  private readonly baseUrl = '/api/User/SavedFilters';

  readonly filtersResource = rxResource({
    params: () => (this.authService.isAuthenticated() ? true : undefined),
    stream: () => this.http.get<SavedFilterDto[]>(this.baseUrl),
  });

  readonly filters = computed(() => (this.filtersResource.hasValue() ? this.filtersResource.value() : []));
  readonly defaultFilter = computed(() => this.filters().find((f) => f.isDefault) ?? null);

  getShared(id: string): Observable<SharedSavedFilterDto | null> {
    if (!isSavedFilterId(id)) return of(null);
    return this.http.get<SharedSavedFilterDto>(`/api/SavedFilters/${encodeURIComponent(id)}`).pipe(
      catchError((error: unknown) =>
        error instanceof HttpErrorResponse && error.status === HttpStatusCode.NotFound ? of(null) : throwError(() => error),
      ),
    );
  }

  /** Lagrer filteret som er satt nå, sammen med kartutsnittet. */
  create(name: string, isDefault: boolean): Observable<SavedFilterDto> {
    const extent = this.mapView.intendedExtent();
    const request: CreateSavedFilterRequestDto = {
      name,
      filter: this.searchFilter.observationFilter(),
      extent: extent ? { minX: extent[0], minY: extent[1], maxX: extent[2], maxY: extent[3] } : undefined,
      isDefault,
    };
    return this.http.post<SavedFilterDto>(this.baseUrl, request).pipe(tap(() => this.filtersResource.reload()));
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`).pipe(tap(() => this.filtersResource.reload()));
  }

  setDefault(id: string): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/${id}/default`, null).pipe(tap(() => this.filtersResource.reload()));
  }

  clearDefault(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}/default`).pipe(tap(() => this.filtersResource.reload()));
  }

  /** Setter filteret i filterpanelet og ber kartet zoome til utsnittet som ble lagret. */
  async activate(savedFilter: Pick<SharedSavedFilterDto, 'filter' | 'extent'>): Promise<void> {
    await this.searchFilter.applyFilter(savedFilter.filter ?? {});
    const extent = savedFilter.extent;
    if (extent?.minX != null && extent.minY != null && extent.maxX != null && extent.maxY != null) {
      this.mapView.requestFit([extent.minX, extent.minY, extent.maxX, extent.maxY]);
    }
  }
}
