import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';
import { FilterUsageService, USED_AFTER_MS } from './filter-usage.service';

describe('FilterUsageService', () => {
  let service: FilterUsageService;
  let httpMock: HttpTestingController;
  const filter = signal<ObservationSearchFilter>({});

  /** Takes the reports sent so far, as `[used, body]`. */
  const takeReports = () =>
    httpMock
      .match((request) => request.url === '/api/FilterUsage')
      .map((request) => {
        request.flush(null);
        return [request.request.params.get('used'), request.request.body] as const;
      });

  const change = (next: ObservationSearchFilter) => {
    filter.set(next);
    TestBed.tick();
  };

  beforeEach(() => {
    vi.useFakeTimers();
    filter.set({});
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: SearchFilterService, useValue: { observationFilter: filter } },
      ],
    });
    service = TestBed.inject(FilterUsageService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.useRealTimers();
  });

  it('reports the current filter as applied when it starts', () => {
    service.start();
    TestBed.tick();

    expect(takeReports()).toEqual([['false', {}]]);
  });

  it('reports every step as applied, and only the filter that stays as used', () => {
    service.start();
    TestBed.tick();
    change({ taxonIds: [1] });
    vi.advanceTimersByTime(USED_AFTER_MS - 1);
    change({ taxonIds: [1], countyIds: ['50'] });

    expect(takeReports()).toEqual([
      ['false', {}],
      ['false', { taxonIds: [1] }],
      ['false', { taxonIds: [1], countyIds: ['50'] }],
    ]);

    vi.advanceTimersByTime(USED_AFTER_MS);

    expect(takeReports()).toEqual([['true', { taxonIds: [1], countyIds: ['50'] }]]);
  });

  it('ignores a failed report', () => {
    service.start();
    TestBed.tick();

    const [request] = httpMock.match((r) => r.url === '/api/FilterUsage');
    expect(() => request.flush('error', { status: 500, statusText: 'Server Error' })).not.toThrow();
  });

  it('reports once per step even when started twice', () => {
    service.start();
    service.start();
    TestBed.tick();

    expect(takeReports()).toHaveLength(1);
  });
});
