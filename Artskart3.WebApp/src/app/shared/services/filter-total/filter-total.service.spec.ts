import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';
import { FacetCountsResponse } from '../facet-count/facet-count.service';
import { FilterTotalService } from './filter-total.service';

describe('FilterTotalService', () => {
  let service: FilterTotalService;
  let httpMock: HttpTestingController;
  const filter = signal<ObservationSearchFilter>({});

  const response = (total: number): FacetCountsResponse => ({ dimensions: [], boolFilters: [], areas: [], total });

  const settle = () => {
    TestBed.tick();
    vi.advanceTimersByTime(200);
  };

  const expectTotalRequest = () => httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');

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
    service = TestBed.inject(FilterTotalService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    httpMock.verify();
  });

  it('asks for the total only, with the selected filter', () => {
    filter.set({ taxonGroupIds: [8] });
    settle();

    const req = expectTotalRequest();
    expect(req.request.params.get('includeTotal')).toBe('true');
    expect(req.request.params.has('dimensions')).toBe(false);
    expect(req.request.body).toEqual({ taxonGroupIds: [8] });

    req.flush(response(42));
    expect(service.total()).toBe(42);
    expect(service.isStale()).toBe(false);
  });

  it('is null before the first answer', () => {
    expect(service.total()).toBeNull();
    expect(service.isStale()).toBe(false);
  });

  it('keeps the previous total, marked stale, while the next one loads and when it fails', () => {
    settle();
    expectTotalRequest().flush(response(42));

    filter.set({ taxonGroupIds: [8] });
    expect(service.total()).toBe(42);
    expect(service.isStale()).toBe(true);

    settle();
    expectTotalRequest().flush('error', { status: 503, statusText: 'Service Unavailable' });
    expect(service.total()).toBe(42);
    expect(service.isStale()).toBe(true);

    filter.set({ taxonGroupIds: [9] });
    settle();
    expectTotalRequest().flush(response(7));
    expect(service.total()).toBe(7);
    expect(service.isStale()).toBe(false);
  });

  it('does not ask again for the same filter', () => {
    filter.set({ taxonGroupIds: [8] });
    settle();
    expectTotalRequest().flush(response(42));

    filter.set({ taxonGroupIds: [8] });
    settle();

    httpMock.expectNone((r) => r.url === '/api/Search/FacetCounts');
  });

  it('offers the total for the status message only after the filter has changed, and not while it loads', () => {
    settle();
    expectTotalRequest().flush(response(42));
    expect(service.totalAfterFilterChange()).toBeNull();

    filter.set({ taxonGroupIds: [8] });
    settle();
    expect(service.totalAfterFilterChange()).toBeNull();

    expectTotalRequest().flush(response(0));
    expect(service.totalAfterFilterChange()).toBe(0);
  });
});
