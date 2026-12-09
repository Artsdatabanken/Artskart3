import { createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { LoggingService } from '@shared/logging.service';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationSummaryItemDto, ObservationSummaryPageRequestDto } from '@shared/types/api.types';
import { SpeciesQuery } from './observation-list.model';
import { OBSERVATION_PAGE_SIZE, ObservationPages, speciesQueryKey } from './observation-pages';

const items = (first: number, length: number): ObservationSummaryItemDto[] =>
  Array.from({ length }, (_, index) => ({ id: first + index, locationId: 5 }));

describe('ObservationPages', () => {
  const query: SpeciesQuery = { locationIds: [5], taxonId: 1, registrationStatusId: 1, categoryIds: [null, 10] };
  let request: ReturnType<typeof vi.fn<(request: ObservationSummaryPageRequestDto) => Observable<ObservationSummaryItemDto[]>>>;
  let pages: ObservationPages;

  beforeEach(() => {
    request = vi.fn((page: ObservationSummaryPageRequestDto) => of(items((page.skip ?? 0) + 1, OBSERVATION_PAGE_SIZE)));
    TestBed.configureTestingModule({
      providers: [ObservationPages, { provide: ObservationService, useValue: { getObservationSummaryPage: request } }],
    });
    pages = TestBed.inject(ObservationPages);
    pages.reset({ taxonIds: [7] });
  });

  it('requests a page once with the filter of the selection and shares it', () => {
    const first = vi.fn();
    pages.load(query, 1).subscribe(first);
    pages.load(query, 1).subscribe();
    expect(request).toHaveBeenCalledExactlyOnceWith({
      locationIds: [5],
      taxonId: 1,
      registrationStatusId: 1,
      categoryIds: [null, 10],
      filter: { taxonIds: [7] },
      skip: 25,
      take: 25,
    });
    expect(first).toHaveBeenCalledWith(items(26, 25));
  });

  it('lists the observations loaded from the first page and the page after them', () => {
    expect(pages.observationsOf(query, 60)).toEqual({ items: [], next: { page: 0, state: 'idle' } });
    pages.load(query, 0);
    pages.load(query, 2);
    expect(pages.observationsOf(query, 60)).toEqual({ items: items(1, 25), next: { page: 1, state: 'idle' } });
    pages.load(query, 1);
    expect(pages.observationsOf(query, 60).items).toHaveLength(75);
    expect(pages.observationsOf(query, 60).next).toBeNull();
    expect(pages.observationsOf(query, 25)).toEqual({ items: items(1, 25), next: null });
  });

  it('stops at a short page even if the count said there were more', () => {
    request.mockReturnValueOnce(of(items(1, 3)));
    pages.load(query, 0);
    expect(pages.observationsOf(query, 10)).toEqual({ items: items(1, 3), next: null });
  });

  it('shows a page as loading, and as failed until it is asked for again', () => {
    const pending = new Subject<ObservationSummaryItemDto[]>();
    request.mockReturnValueOnce(pending).mockReturnValueOnce(throwError(() => new Error('Failed')));
    pages.load(query, 0);
    expect(pages.observationsOf(query, 30).next).toEqual({ page: 0, state: 'loading' });
    pending.next(items(1, 25));
    pending.complete();
    const failed = vi.fn();
    const logError = vi.spyOn(TestBed.inject(LoggingService), 'error').mockImplementation(() => undefined);
    pages.load(query, 1).subscribe({ error: failed });
    expect(failed).toHaveBeenCalledOnce();
    expect(logError).toHaveBeenCalledWith('Failed to load observations of a species', 'ObservationPages', expect.any(Error));
    expect(pages.observationsOf(query, 30).next).toEqual({ page: 1, state: 'error' });
    pages.load(query, 1);
    expect(request).toHaveBeenCalledTimes(3);
    expect(pages.observationsOf(query, 30).next).toBeNull();
  });

  it('finds loaded observations by ID and by index', () => {
    pages.load(query, 1);
    expect(pages.positions().get(27)).toEqual([{ queryKey: speciesQueryKey(query), index: 26, locationId: 5 }]);
    expect(pages.observationAt(query, 26)?.id).toBe(27);
    expect(pages.observationAt(query, 0)).toBeUndefined();
  });

  it('lists an observation once when a later page repeats it', () => {
    request.mockReturnValueOnce(of(items(1, 25))).mockReturnValueOnce(of(items(25, 25)));
    pages.load(query, 0);
    pages.load(query, 1);
    const { items: listed, next } = pages.observationsOf(query, 60);
    expect(listed.map(({ id }) => id)).toEqual(Array.from({ length: 49 }, (_, index) => index + 1));
    expect(next).toEqual({ page: 2, state: 'idle' });
  });

  it('cancels pending pages when the panel that owns them goes away', () => {
    const pending = new Subject<ObservationSummaryItemDto[]>();
    request.mockReturnValueOnce(pending);
    const injector = createEnvironmentInjector(
      [ObservationPages, { provide: ObservationService, useValue: { getObservationSummaryPage: request } }],
      TestBed.inject(EnvironmentInjector),
    );
    injector.get(ObservationPages).load(query, 0);
    expect(pending.observed).toBe(true);
    injector.destroy();
    expect(pending.observed).toBe(false);
  });

  it('cancels pending pages and forgets loaded ones when reset', () => {
    const pending = new Subject<ObservationSummaryItemDto[]>();
    request.mockReturnValueOnce(pending);
    const completed = vi.fn();
    pages.load(query, 0).subscribe({ complete: completed });
    pages.load({ ...query, taxonId: 2 }, 0);
    pages.reset({});
    expect(pending.observed).toBe(false);
    expect(completed).toHaveBeenCalledOnce();
    expect(pages.positions().size).toBe(0);
    pages.load(query, 0);
    expect(request).toHaveBeenLastCalledWith(expect.objectContaining({ filter: {}, skip: 0 }));
  });
});
