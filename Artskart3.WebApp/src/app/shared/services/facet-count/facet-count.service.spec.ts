import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';
import { FacetCountService, FacetCountsResponse } from './facet-count.service';

/**
 * Tester for når tjenesten henter, og for at et manglende tall betyr null treff.
 */
describe('FacetCountService', () => {
  let service: FacetCountService;
  let httpMock: HttpTestingController;
  const filter = signal<ObservationSearchFilter>({});

  const svar: FacetCountsResponse = {
    dimensions: [{ key: 'taxonGroup', source: 'cache', buckets: [{ id: 8, count: 42 }] }],
    boolFilters: [{ key: 'withImages', whenTrue: 5, whenFalse: 95 }],
    areas: [{ fid: '50', count: 7976997 }],
    total: null,
  };

  const settle = () => {
    TestBed.tick();
    vi.advanceTimersByTime(200);
  };

  /** Bare kall til fasett-endepunktet; andre tjenester har sine egne. */
  const facetRequests = () => httpMock.match((r) => r.url === '/api/Search/FacetCounts');

  beforeEach(() => {
    vi.useFakeTimers();
    filter.set({});
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        // Den ekte SearchFilterService drar inn AreaService, som laster områdelista
        // over HTTP ved oppstart. Her er filteret inndata, ikke noe som testes.
        { provide: SearchFilterService, useValue: { observationFilter: filter } },
      ],
    });
    service = TestBed.inject(FacetCountService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    httpMock.verify();
  });

  it('henter ingenting når ingen grupper er åpne', () => {
    settle();

    expect(facetRequests()).toHaveLength(0);
  });

  it('henter bildekning for filteret uten sideparametere', () => {
    filter.set({ categoryIds: [9], withImages: true });
    service.setImageCoverageRequested(true);
    settle();

    const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
    expect(req.request.params.get('boolFilters')).toBe('withImages');
    expect(req.request.body).toEqual({ categoryIds: [9], withImages: true });
    expect(req.request.body).not.toHaveProperty('pageNumber');
    expect(req.request.body).not.toHaveProperty('resultsPerPage');
    req.flush(svar);

    expect(service.imageCoverage()).toEqual({ withImages: 5, total: 100 });
  });

  it('gjenbruker samme withImages-fasett for galleriet og sidepanelet', () => {
    service.setImageCoverageRequested(true);
    service.setBoolGroupOpen('withImages', true);
    settle();

    const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
    expect(req.request.params.get('boolFilters')).toBe('withImages');
    req.flush(svar);

    expect(service.boolCountFor('withImages', true)).toBe(5);
    expect(service.imageCoverage()).toEqual({ withImages: 5, total: 100 });
    expect(facetRequests()).toHaveLength(0);
  });

  it('henter når en gruppe åpnes, og bare for den', () => {
    service.setDimensionOpen('taxonGroup', true);
    settle();

    const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
    expect(req.request.params.get('dimensions')).toBe('taxonGroup');
    expect(req.request.params.has('boolFilters')).toBe(false);
    req.flush(svar);
  });

  it('samler flere åpne grupper i ett kall', () => {
    service.setDimensionOpen('taxonGroup', true);
    service.setDimensionOpen('category', true);
    service.setBoolGroupOpen('withImages', true);
    settle();

    const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
    expect(req.request.params.get('dimensions')).toBe('category,taxonGroup');
    expect(req.request.params.get('boolFilters')).toBe('withImages');
    req.flush(svar);
  });

  it('slutter å hente når gruppen lukkes', () => {
    service.setDimensionOpen('taxonGroup', true);
    settle();
    httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);

    service.setDimensionOpen('taxonGroup', false);
    settle();

    expect(facetRequests()).toHaveLength(0);
  });

  it('gjør svaret om til oppslag per bøtte', () => {
    service.setDimensionOpen('taxonGroup', true);
    settle();
    httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);

    expect(service.hasCountsFor('taxonGroup')).toBe(true);
    expect(service.countsFor('taxonGroup').get(8)).toBe(42);

    // En bøtte som ikke står i svaret har null treff — serveren utelater dem.
    expect(service.countsFor('taxonGroup').get(19)).toBeUndefined();

    expect(service.boolCountFor('withImages', true)).toBe(5);
    expect(service.boolCountFor('withImages', false)).toBe(95);
  });

  it('henter omraadelistene naar omraadegruppen aapnes', () => {
    service.setAreasOpen(true);
    settle();

    const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
    expect(req.request.params.get('includeAreas')).toBe('true');
    req.flush(svar);

    expect(service.areaCountFor('50')).toBe(7976997);

    // Et omraade som ikke staar i svaret har null treff, ikke ukjent antall.
    expect(service.areaCountFor('42')).toBe(0);
  });

  it('har ingen omraadetall foer listene er hentet', () => {
    expect(service.areaCountFor('50')).toBeNull();
  });

  it('har ingen tall for en gruppe som ikke er hentet', () => {
    expect(service.hasCountsFor('category')).toBe(false);
    expect(service.countsFor('category').size).toBe(0);
    expect(service.boolCountFor('sensitive', true)).toBeNull();
  });

  /**
   * Et feilet kall skal ikke blanke panelet. Tallene er en hjelp, ikke funksjonalitet
   * brukeren er avhengig av.
   */
  it('beholder forrige svar når et kall feiler', () => {
    service.setDimensionOpen('taxonGroup', true);
    settle();
    httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);

    service.setDimensionOpen('category', true);
    settle();
    httpMock
      .expectOne((r) => r.url === '/api/Search/FacetCounts')
      .flush('feil', { status: 500, statusText: 'Server Error' });

    expect(service.countsFor('taxonGroup').get(8)).toBe(42);
    expect(service.updateFailed()).toBe(true);
    // Filteret er det samme, så tallene som alt er hentet, gjelder fortsatt.
    expect(service.isStale()).toBe(false);
  });

  it('har ingen områdetall når områdene ikke ble etterspurt', () => {
    service.setDimensionOpen('taxonGroup', true);
    settle();
    httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush({ ...svar, areas: [] });

    expect(service.areaCountFor('50')).toBeNull();

    service.setAreasOpen(true);
    expect(service.areaCountFor('50')).toBeNull();
    settle();
    httpMock
      .expectOne((r) => r.url === '/api/Search/FacetCounts')
      .flush('feil', { status: 500, statusText: 'Server Error' });

    expect(service.areaCountFor('50')).toBeNull();
  });

  describe('når filteret endres', () => {
    const nyttSvar: FacetCountsResponse = {
      ...svar,
      dimensions: [{ key: 'taxonGroup', source: 'cache', buckets: [{ id: 8, count: 7 }] }],
    };

    beforeEach(() => {
      service.setDimensionOpen('taxonGroup', true);
      settle();
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);
    });

    it('henter på nytt og bytter ut tallene', () => {
      expect(service.isStale()).toBe(false);

      filter.set({ categoryIds: [9] });

      // Også under debouncen, før kallet er sendt.
      expect(service.isStale()).toBe(true);
      settle();
      const req = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');
      expect(req.request.body).toEqual({ categoryIds: [9] });
      expect(service.countsFor('taxonGroup').get(8)).toBe(42);
      req.flush(nyttSvar);

      expect(service.countsFor('taxonGroup').get(8)).toBe(7);
      expect(service.isStale()).toBe(false);
    });

    it('henter på nytt når filteret tømmes', () => {
      filter.set({ categoryIds: [9] });
      settle();
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(nyttSvar);

      filter.set({});
      settle();
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);

      expect(service.countsFor('taxonGroup').get(8)).toBe(42);
      expect(service.isStale()).toBe(false);
    });

    it('avbryter kallet som er underveis', () => {
      filter.set({ categoryIds: [9] });
      settle();
      const first = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');

      filter.set({ categoryIds: [10] });
      settle();

      expect(first.cancelled).toBe(true);
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(nyttSvar);
      expect(service.isStale()).toBe(false);
    });

    it('regner et svar som kommer under debouncen, som utdatert', () => {
      filter.set({ categoryIds: [9] });
      settle();
      const first = httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts');

      filter.set({ categoryIds: [10] });
      first.flush(nyttSvar);

      expect(service.countsFor('taxonGroup').get(8)).toBe(7);
      expect(service.isStale()).toBe(true);

      settle();
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(svar);
      expect(service.isStale()).toBe(false);
    });

    it('holder tallene merket som utdaterte etter en feil, til et nytt kall lykkes', () => {
      filter.set({ categoryIds: [9] });
      settle();
      httpMock
        .expectOne((r) => r.url === '/api/Search/FacetCounts')
        .flush('feil', { status: 500, statusText: 'Server Error' });

      expect(service.countsFor('taxonGroup').get(8)).toBe(42);
      expect(service.isStale()).toBe(true);
      expect(service.updateFailed()).toBe(true);

      service.setDimensionOpen('category', true);
      settle();
      httpMock.expectOne((r) => r.url === '/api/Search/FacetCounts').flush(nyttSvar);

      expect(service.isStale()).toBe(false);
      expect(service.updateFailed()).toBe(false);
    });
  });
});
