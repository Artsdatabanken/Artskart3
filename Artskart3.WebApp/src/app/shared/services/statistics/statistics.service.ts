import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { TableSort } from '../../helpers/table-sort/table-sort';
import {
  ObservationSearchFilter,
  StatisticsOverviewDto,
  StatisticsSpeciesPageDto,
  StatisticsSpeciesSortColumn,
} from '../../types/api.types';

/** `categoryOrder`: category ids in the order of the filter panel, which only the client knows. */
export type SpeciesSort = TableSort<StatisticsSpeciesSortColumn> & { categoryOrder?: number[] };

@Service()
export class StatisticsService {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/Statistics';

  getOverview(filter: ObservationSearchFilter): Observable<StatisticsOverviewDto> {
    return this.http.post<StatisticsOverviewDto>(`${this.endpoint}/Overview`, filter);
  }

  getSpecies(filter: ObservationSearchFilter, sort: SpeciesSort, skip: number, take: number): Observable<StatisticsSpeciesPageDto> {
    return this.http.post<StatisticsSpeciesPageDto>(`${this.endpoint}/Species`, filter, {
      params: { skip, take, sortBy: sort.column, descending: sort.descending, categoryOrder: sort.categoryOrder ?? [] },
    });
  }
}
