import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { Observable, ReplaySubject, share, Subject, takeUntil, tap } from 'rxjs';
import { LoggingService } from '@shared/logging.service';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationSearchFilter, ObservationSummaryItemDto } from '@shared/types/api.types';
import { PageState, SpeciesObservations, SpeciesQuery } from './observation-list.model';

export const OBSERVATION_PAGE_SIZE = 25;

export interface ObservationPosition {
  readonly queryKey: string;
  readonly index: number;
  readonly locationId?: number;
}

interface Page {
  readonly queryKey: string;
  readonly page: number;
  readonly state: Exclude<PageState, 'idle'> | 'loaded';
  readonly items: readonly ObservationSummaryItemDto[];
}

export const speciesQueryKey = (query: SpeciesQuery): string => JSON.stringify(query);
const pageKey = (queryKey: string, page: number) => `${queryKey}#${page}`;

/** Pages of observations per species in the summary box, shared by the tree and the details pager. */
@Injectable()
export class ObservationPages {
  private readonly api = inject(ObservationService);
  private readonly logger = inject(LoggingService);
  private readonly reset$ = new Subject<void>();
  private readonly requests = new Map<string, Observable<readonly ObservationSummaryItemDto[]>>();
  private readonly pages = signal<ReadonlyMap<string, Page>>(new Map());
  private filter: ObservationSearchFilter = {};

  constructor() {
    inject(DestroyRef).onDestroy(() => this.reset$.next());
  }

  /** Every loaded observation by ID. An ID is in one query per grouping it was loaded under. */
  readonly positions = computed(() => {
    const positions = new Map<number, ObservationPosition[]>();
    for (const { queryKey, page, items } of this.pages().values()) {
      items.forEach(({ id, locationId }, offset) => {
        if (id == null) return;
        const position = { queryKey, index: page * OBSERVATION_PAGE_SIZE + offset, locationId };
        positions.set(id, [...(positions.get(id) ?? []), position]);
      });
    }
    return positions;
  });

  reset(filter: ObservationSearchFilter): void {
    this.reset$.next();
    this.requests.clear();
    this.filter = filter;
    this.pages.set(new Map());
  }

  /** Fetches a page once and replays it to later callers. Completes without a value if reset first. */
  load(query: SpeciesQuery, page: number): Observable<readonly ObservationSummaryItemDto[]> {
    const queryKey = speciesQueryKey(query);
    const key = pageKey(queryKey, page);
    const existing = this.requests.get(key);
    if (existing) return existing;
    const request = this.api
      .getObservationSummaryPage({
        ...query,
        locationIds: [...query.locationIds],
        categoryIds: query.categoryIds ? [...query.categoryIds] : undefined,
        alienSpeciesCategoryIds: query.alienSpeciesCategoryIds ? [...query.alienSpeciesCategoryIds] : undefined,
        filter: this.filter,
        skip: page * OBSERVATION_PAGE_SIZE,
        take: OBSERVATION_PAGE_SIZE,
      })
      .pipe(
        takeUntil(this.reset$),
        tap({
          next: (items) => this.setPage(key, { queryKey, page, state: 'loaded', items }),
          error: (error: unknown) => {
            this.requests.delete(key);
            this.setPage(key, { queryKey, page, state: 'error', items: [] });
            this.logger.error('Failed to load observations of a species', 'ObservationPages', error);
          },
        }),
        share({ connector: () => new ReplaySubject(1), resetOnError: false, resetOnComplete: false, resetOnRefCountZero: false }),
      );
    this.requests.set(key, request);
    this.setPage(key, { queryKey, page, state: 'loading', items: [] });
    request.subscribe({ error: () => undefined });
    return request;
  }

  /**
   * The observations loaded in order from the first page, and the page that comes after them.
   * Pages are fetched by offset, so data changing between loads can repeat an observation; it is listed once.
   */
  observationsOf(query: SpeciesQuery, count: number): SpeciesObservations {
    const queryKey = speciesQueryKey(query);
    const pages = this.pages();
    const items: ObservationSummaryItemDto[] = [];
    const ids = new Set<number | undefined>();
    for (let page = 0; items.length < count; page++) {
      const entry = pages.get(pageKey(queryKey, page));
      if (entry?.state !== 'loaded') return { items, next: { page, state: entry?.state ?? 'idle' } };
      for (const item of entry.items) {
        if (ids.has(item.id)) continue;
        ids.add(item.id);
        items.push(item);
      }
      if (entry.items.length < OBSERVATION_PAGE_SIZE) break;
    }
    return { items, next: null };
  }

  observationAt(query: SpeciesQuery, index: number): ObservationSummaryItemDto | undefined {
    const entry = this.pages().get(pageKey(speciesQueryKey(query), Math.floor(index / OBSERVATION_PAGE_SIZE)));
    return entry?.items[index % OBSERVATION_PAGE_SIZE];
  }

  private setPage(key: string, page: Page): void {
    this.pages.update((pages) => new Map(pages).set(key, page));
  }
}
