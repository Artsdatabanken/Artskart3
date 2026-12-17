import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ObservationAnnotationDto,
  ObservationDetailDto,
  ObservationListRequest,
  ObservationSearchFilter,
  ObservationSummaryItemDto,
  ObservationSummaryPageRequestDto,
  ObservationSummaryRowDto,
  PagedObservationImageResponse,
  PagedObservationResponse,
} from '../../types/api.types';

@Injectable({
  providedIn: 'root',
})
export class ObservationService {
  private readonly http = inject(HttpClient);
  private readonly SearchObservationEndpoint = '/api/Search/';

  getDetail(id: number): Observable<ObservationDetailDto> {
    return this.http.get<ObservationDetailDto>(`/api/observations/${id}`);
  }

  getAnnotations(id: number): Observable<ObservationAnnotationDto[]> {
    return this.http.get<ObservationAnnotationDto[]>(`/api/observations/${id}/annotations`);
  }

  findIdByOccurrenceId(occurrenceId: string): Observable<number> {
    return this.http.get<number>('/api/observations/by-occurrence-id', { params: { occurrenceId } });
  }

  searchObservations(request: ObservationListRequest): Observable<PagedObservationResponse> {
    return this.http.post<PagedObservationResponse>(`${this.SearchObservationEndpoint}Observation`, request);
  }

  searchObservationImages(filter: ObservationSearchFilter): Observable<PagedObservationImageResponse> {
    return this.http.post<PagedObservationImageResponse>(`${this.SearchObservationEndpoint}ObservationImages`, filter);
  }

  getObservationSummary(locationIds: readonly number[], filter: ObservationSearchFilter): Observable<ObservationSummaryRowDto[]> {
    return this.http.post<ObservationSummaryRowDto[]>(`${this.SearchObservationEndpoint}ObservationSummary`, { locationIds, filter });
  }

  getObservationSummaryPage(request: ObservationSummaryPageRequestDto): Observable<ObservationSummaryItemDto[]> {
    return this.http.post<ObservationSummaryItemDto[]>(`${this.SearchObservationEndpoint}ObservationSummary/Observations`, request);
  }
}
