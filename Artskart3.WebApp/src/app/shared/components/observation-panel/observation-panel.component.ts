import { DOCUMENT, Location } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, concat, EMPTY, ignoreElements, map, merge, of, Subject, switchMap, takeUntil, tap, throwIfEmpty } from 'rxjs';
import { RegistrationStatus, registrationStatusFromTags } from '@shared/helpers/registration-status/registration-status';
import { LoggingService } from '@shared/logging.service';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationDetailDto, ObservationPointDto, ObservationSummaryRowDto } from '@shared/types/api.types';
import { ObservationListComponent } from '../observation-list.component/observation-list.component';
import {
  ObservationRequestState,
  ObservationSelection,
  SpeciesQuery,
  totalCount,
} from '../observation-list.component/observation-list.model';
import { OBSERVATION_PAGE_SIZE, ObservationPages, speciesQueryKey } from '../observation-list.component/observation-pages';
import { ObservationDetailsComponent, DetailState } from '../observation-details/observation-details.component';
import { detailLoadFailed, loadObservationDetail } from '../observation-details/observation-detail-load';

export type ActiveObservationPoint = ObservationPointDto & { readonly registrationStatus: RegistrationStatus };

@Component({
  imports: [ObservationListComponent, ObservationDetailsComponent],
  providers: [ObservationPages],
  selector: 'app-observation-panel',
  styleUrl: './observation-panel.component.css',
  templateUrl: './observation-panel.component.html',
})
export class ObservationPanelComponent {
  readonly rows = input<readonly ObservationSummaryRowDto[]>([]);
  readonly selection = input<ObservationSelection | null>(null);
  readonly requestState = input<ObservationRequestState>('ready');
  readonly retry = output<void>();
  readonly activePoint = output<ActiveObservationPoint | null>();
  readonly detailsOpened = output<void>();
  readonly closed = output<void>();
  readonly list = viewChild(ObservationListComponent);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly api = inject(ObservationService);
  private readonly logger = inject(LoggingService);
  private readonly pages = inject(ObservationPages);
  private readonly retryDetail = new Subject<void>();
  private readonly moveTo = new Subject<number>();
  private readonly cancelMove = new Subject<void>();
  private readonly dismissRequest = new Subject<void>();
  private readonly contextSeed = crypto.randomUUID();
  private readonly contextKey = computed(() => (this.selection() ? `${this.contextSeed}/${this.selection()!.key}` : null));
  private readonly activeContext = signal<string | null>(null);
  readonly rawId = signal<string | null>(null);
  private readonly rawIsOccurrenceId = signal(false);
  readonly detailsOpen = computed(() => this.rawId() !== null);
  readonly singleObservation = computed(
    () => this.selection() !== null && this.requestState() === 'ready' && totalCount(this.rows()) === 1,
  );
  readonly selectedId = computed(() => {
    const value = this.rawId();
    return !this.rawIsOccurrenceId() && value && /^[1-9]\d*$/.test(value) && Number(value) <= 2147483647 ? Number(value) : null;
  });
  readonly state = signal<DetailState>('loading');
  readonly detail = signal<ObservationDetailDto | null>(null);
  readonly navigationError = signal(false);
  /** The species of the list the open observation was opened from, in tree order. */
  private readonly species = computed(() =>
    this.activeContext() === this.contextKey() && this.activeContext() !== null ? (this.list()?.speciesNodes() ?? []) : [],
  );
  private readonly total = computed(() => this.species().reduce((sum, node) => sum + node.count, 0));
  private readonly offsets = computed(() => {
    const offsets = new Map<string, number>();
    let start = 0;
    for (const node of this.species()) {
      if (node.query) offsets.set(speciesQueryKey(node.query), start);
      start += node.count;
    }
    return offsets;
  });
  /** Where a step lands while its page loads, so the counter moves at once. */
  private readonly pendingPosition = signal<number | null>(null);
  readonly position = computed(() => {
    const pending = this.pendingPosition();
    if (pending !== null) return pending;
    const id = this.selectedId();
    if (id === null) return -1;
    const offsets = this.offsets();
    const loaded = this.pages
      .positions()
      .get(id)
      ?.find(({ queryKey }) => offsets.has(queryKey));
    return loaded ? offsets.get(loaded.queryKey)! + loaded.index : -1;
  });
  readonly count = computed(() => (this.position() >= 0 ? this.total() : 1));
  readonly selectedLocationId = computed(() => {
    const id = this.selectedId();
    if (id === null) return null;
    return this.pages.positions().get(id)?.[0]?.locationId ?? this.detail()?.locationId ?? null;
  });
  private returnFocus: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const filter = this.selection()?.filter ?? {};
      this.rows();
      untracked(() => this.pages.reset(filter));
    });
    this.moveTo
      .pipe(
        switchMap((target) => {
          const located = this.locate(target);
          if (!located) return EMPTY;
          const loaded = this.pages.observationAt(located.query, located.index)?.id;
          if (loaded != null) {
            this.cancelPendingMove();
            if (loaded !== this.selectedId()) return of(loaded);
            // The router ignores a navigation to the URL already open, so reload the details the pending step cleared.
            this.retryDetail.next();
            return EMPTY;
          }
          this.pendingPosition.set(target);
          this.detail.set(null);
          this.state.set('loading');
          this.navigationError.set(false);
          this.activePoint.emit(null);
          return this.pages.load(located.query, Math.floor(located.index / OBSERVATION_PAGE_SIZE)).pipe(
            throwIfEmpty(() => new Error('The observation page was dropped before it loaded')),
            takeUntil(this.cancelMove),
            map((items) => {
              const id = items[located.index % OBSERVATION_PAGE_SIZE]?.id;
              if (id == null) throw new Error('The observation page is shorter than the summary counted');
              return id;
            }),
            catchError((error: unknown) => {
              this.failedNavigation(error);
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((id) => this.navigate(id, false, this.contextKey()));
    merge(this.route.queryParamMap.pipe(map(() => undefined)), this.retryDetail)
      .pipe(
        switchMap(() => {
          const params = this.route.snapshot.queryParamMap;
          // External apps link by occurrenceId. observationId wins, since in-app navigation merges query params.
          const observationId = params.get('observationId') || null;
          const occurrenceId = observationId === null ? params.get('occurrenceId') || null : null;
          const raw = observationId ?? occurrenceId;
          const history: unknown = this.location.getState();
          this.activeContext.set(
            history && typeof history === 'object' && 'observationContext' in history && typeof history.observationContext === 'string'
              ? history.observationContext
              : null,
          );
          const closing = this.rawId() !== null && raw === null;
          this.cancelPendingMove();
          this.rawIsOccurrenceId.set(occurrenceId !== null);
          this.rawId.set(raw);
          this.detail.set(null);
          this.activePoint.emit(null);
          this.navigationError.set(false);
          if (raw === null) {
            if (closing) this.restoreFocus();
            if (closing && this.singleObservation()) this.closed.emit();
            return of({ state: 'loading' as const, detail: null });
          }
          this.detailsOpened.emit();
          if (occurrenceId?.trim()) {
            return concat(
              of({ state: 'loading' as const, detail: null }),
              this.api.findIdByOccurrenceId(occurrenceId).pipe(
                takeUntil(this.dismissRequest),
                tap((id) => this.navigate(id, true, null)),
                ignoreElements(),
                catchError((error: unknown) => of(detailLoadFailed(error, this.logger, 'ObservationPanel'))),
              ),
            );
          }
          const id = this.selectedId();
          if (id === null) {
            this.logger.warn('Invalid observation URL parameter', 'ObservationPanel', raw);
            return of({ state: 'notFound' as const, detail: null });
          }
          return concat(
            of({ state: 'loading' as const, detail: null }),
            loadObservationDetail(this.api, this.logger, id, 'ObservationPanel').pipe(takeUntil(this.dismissRequest)),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe(({ state, detail }) => {
        this.state.set(state);
        this.detail.set(detail);
        this.activePoint.emit(detail?.point ? { ...detail.point, registrationStatus: registrationStatusFromTags(detail.tags) } : null);
      });
  }

  open(id: number): void {
    const active = this.document.activeElement;
    this.returnFocus =
      this.host.nativeElement.querySelector<HTMLElement>(`[data-observation-id="${id}"]`) ??
      (active instanceof HTMLElement ? active : null);
    this.navigate(id, false, this.contextKey());
  }

  move(direction: number): void {
    const total = this.total();
    const position = this.position();
    if (total < 2 || position < 0) return;
    this.moveTo.next((position + direction + total) % total);
  }

  dismiss(invalidate = false): void {
    this.dismissRequest.next();
    this.cancelPendingMove();
    this.detail.set(null);
    this.activePoint.emit(null);
    const detailsOpen = this.rawId() !== null;
    if (invalidate) {
      this.activeContext.set(null);
      this.returnFocus = null;
      // The parent is replacing the selection, so the URL change must not count as the user closing it.
      this.rawId.set(null);
    }
    if (detailsOpen) this.navigate(null, true, null);
  }

  closeList(): void {
    this.closed.emit();
    this.restoreFocus(null);
  }

  retryDetails(): void {
    this.retryDetail.next();
  }

  private cancelPendingMove(): void {
    this.cancelMove.next();
    this.pendingPosition.set(null);
  }

  private locate(position: number): { query: SpeciesQuery; index: number } | null {
    let start = 0;
    for (const { query, count } of this.species()) {
      if (position < start + count) return query ? { query, index: position - start } : null;
      start += count;
    }
    return null;
  }

  private navigate(id: number | null, replaceUrl: boolean, context: string | null): void {
    void this.router
      .navigate([], {
        relativeTo: this.route,
        queryParams: { observationId: id, occurrenceId: null },
        queryParamsHandling: 'merge',
        replaceUrl,
        state: { observationContext: context },
      })
      .then((success) => {
        if (!success) this.failedNavigation(new Error('Observation navigation was cancelled'));
      })
      .catch((error: unknown) => this.failedNavigation(error));
  }

  private failedNavigation(error: unknown): void {
    this.pendingPosition.set(null);
    this.logger.error('Failed to navigate to observation', 'ObservationPanel', error);
    this.navigationError.set(true);
    this.state.set('error');
  }

  private restoreFocus(target = this.returnFocus): void {
    afterNextRender(
      () => {
        if (target?.isConnected) target.focus({ preventScroll: true });
        else this.host.nativeElement.closest('.map-container')?.querySelector<HTMLElement>('button')?.focus();
      },
      { injector: this.injector },
    );
  }
}
