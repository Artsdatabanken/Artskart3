import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ObservationSearchFilter, StatisticsOverviewDto, StatisticsSpeciesPageDto } from '../../types/api.types';

@Service()
export class StatisticsService {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/Statistics';

  getOverview(filter: ObservationSearchFilter): Observable<StatisticsOverviewDto> {
    return this.http.post<StatisticsOverviewDto>(`${this.endpoint}/Overview`, filter);
  }

  getSpecies(filter: ObservationSearchFilter, skip: number, take: number): Observable<StatisticsSpeciesPageDto> {
    return this.http.post<StatisticsSpeciesPageDto>(`${this.endpoint}/Species`, filter, { params: { skip, take } });
  }
}
