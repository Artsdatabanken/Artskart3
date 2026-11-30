import { Component, CUSTOM_ELEMENTS_SCHEMA, signal, computed, inject, DestroyRef, effect, afterNextRender, ChangeDetectorRef, Injector, viewChild, untracked } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject, filter, map, switchMap, takeUntil } from 'rxjs';
import { ResizablePanelComponent } from '../../shared/components/resizable-panel/resizable-panel.component';
import { MapComponent } from '../../shared/components/map.component/map.component';
import { ListViewComponent } from '../../shared/components/list-view/list-view.component';
import { GalleryViewComponent } from '../../shared/components/gallery-view/gallery-view.component';
import { SidebarComponent } from '../../shared/components/sidebar/sidebar.component';
import { ModalComponent } from '../../shared/components/modal/modal.component';
import { SaveFilterDialogComponent } from '../../shared/components/save-filter-dialog/save-filter-dialog.component';
import { SavedFilterService } from '../../shared/services/saved-filter/saved-filter.service';
import { FilterLinkService } from '../../shared/services/filter-link/filter-link.service';
import { SearchFilterService } from '../../shared/services/search-filter/search-filter.service';
import { CustomAreaDrawingService } from '../../shared/services/custom-area-drawing/custom-area-drawing.service';
import { ExportService } from '../../shared/services/export/export.service';
import { AlertService } from '../../shared/services/alert/alert.service';
import { AuthService } from '../../shared/services/auth/auth.service';
import { ObservationSearchFilter } from '../../shared/types/api.types';
import { apiErrorMessage } from '../../shared/utils/api-error';
import { EXTENT_LINK_PARAM, FILTER_LINK_PARAM, isSavedFilterId, SAVED_FILTER_LINK_PARAM } from '../../shared/utils/filter-link';
import { FormatNumberPipe } from '../../shared/pipes/format-number.pipe';
import { FormatFileSizePipe } from '../../shared/pipes/format-file-size.pipe';
import { FormsModule } from '@angular/forms';

const SKIP_EXPORT_INFO_KEY = 'artskart.export.skipInfoModal';
const SAVED_FILTER_LOGIN_ATTEMPTED_KEY = 'artskart.savedFilter.loginAttempted';
// En omdirigeringsløkke går på sekunder. Etter dette regnes et nytt forsøk som et nytt
// besøk, så en avbrutt innlogging ikke blokkerer senere lenker i samme fane.
const SAVED_FILTER_LOGIN_RETRY_MS = 2 * 60 * 1000;

@Component({
  selector: 'app-home',
  imports: [
    TranslateModule,
    ResizablePanelComponent,
    MapComponent,
    ListViewComponent,
    GalleryViewComponent,
    SidebarComponent,
    ModalComponent,
    SaveFilterDialogComponent,
    FormsModule,
    FormatNumberPipe,
    FormatFileSizePipe,
  ],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  host: {
    '(window:resize)': 'onWindowResize()',
  },
  templateUrl: './home.component.html',
  styleUrl: './home.component.css',
})
export class HomeComponent {
  private readonly document = inject(DOCUMENT);
  private readonly searchFilter = inject(SearchFilterService);
  private readonly exportService = inject(ExportService);
  protected readonly translate = inject(TranslateService);
  readonly alertService = inject(AlertService);
  readonly authService = inject(AuthService);
  private readonly savedFilterService = inject(SavedFilterService);
  private readonly filterLinkService = inject(FilterLinkService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  readonly minWidth = this.getCSSVar('--panel-min-width', 300);
  readonly maxWidth = this.getCSSVar('--panel-max-width', 500);
  readonly filterPanelWidth = signal(this.minWidth);

  private readonly HEADER_HEIGHT = this.getCSSVar('--home-header-height', 80);
  private readonly HANDLE_HEIGHT = this.getCSSVar('--home-handle-height', 56);
  private readonly MOBILE_BREAKPOINT = this.getCSSVar('--home-mobile-breakpoint', 768);
  private readonly OPEN_GAP = this.getCSSVar('--home-open-gap', 24);
  readonly isFilterOpen = signal(false);
  readonly isDragging = signal(false);
  private readonly dragTranslatePx = signal<number | null>(null);
  private readonly viewportTick = signal(0);
  private dragStartY = 0;
  private dragStartTranslate = 0;

  readonly sheetTransform = computed(() => {
    this.viewportTick();
    if (!this.isMobileViewport()) {
      return 'none';
    }
    const dragValue = this.dragTranslatePx();
    if (dragValue !== null) {
      return `translateY(${dragValue}px)`;
    }
    return `translateY(${this.isFilterOpen() ? this.OPEN_GAP : this.getCollapsedTranslateY()}px)`;
  });

  activeTab = signal(0);
  private readonly listView = viewChild(ListViewComponent);
  private noResultsAlert: number | null = null;

  private readonly customAreaDrawing = inject(CustomAreaDrawingService);
  // On mobile the filter sheet would cover the map, so it is closed too.
  private readonly _showMapWhileDrawing = effect(() => {
    if (!this.customAreaDrawing.isDrawing()) return;
    this.activeTab.set(0);
    this.isFilterOpen.set(false);
  });
  exporting = signal(false);

  // Modal state
  showNameModal = signal(false);
  showInfoModal = signal(false);
  showLimitModal = signal(false);
  exportName = signal('');
  estimatedFileSizeBytes = signal(0);
  limitTotalRows = signal(0);
  summaryLoading = signal(false);
  limitHardLimit = signal(0);
  dontShowAgain = signal(false);
  showSaveFilterModal = signal(false);

  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly cancelSummary$ = new Subject<void>();

  constructor() {
    effect(() => {
      const noResults = this.listView()?.hasNoResults() ?? false;
      untracked(() => this.setNoResultsAlert(noResults));
    });
    this.destroyRef.onDestroy(() => this.setNoResultsAlert(false));

    this.route.queryParamMap
      .pipe(
        map((params) => params.get(SAVED_FILTER_LINK_PARAM)),
        filter((id): id is string => !!id),
        switchMap((id) => this.authService.getSession().pipe(map((session) => ({ id, session })))),
        takeUntilDestroyed(),
      )
      .subscribe(({ id, session }) => {
        if (session) {
          sessionStorage.removeItem(SAVED_FILTER_LOGIN_ATTEMPTED_KEY);
          this.activateSavedFilterFromUrl(id);
          return;
        }

        // Innloggingen sender brukeren tilbake til samme URL, så filteret aktiveres etterpå.
        // Bare ett forsøk: feiler sesjonsoppslaget også etter innlogging, ville vi ellers
        // sendt brukeren i ring.
        const attemptedAt = Number(sessionStorage.getItem(SAVED_FILTER_LOGIN_ATTEMPTED_KEY));
        if (attemptedAt && Date.now() - attemptedAt < SAVED_FILTER_LOGIN_RETRY_MS) {
          sessionStorage.removeItem(SAVED_FILTER_LOGIN_ATTEMPTED_KEY);
          this.alertService.showError(this.translate.instant('savedFilters.loginRequired'));
          this.clearSavedFilterQueryParam();
          return;
        }
        sessionStorage.setItem(SAVED_FILTER_LOGIN_ATTEMPTED_KEY, String(Date.now()));
        this.authService.login();
      });

    this.route.queryParamMap
      .pipe(
        filter((params) => params.has(FILTER_LINK_PARAM)),
        takeUntilDestroyed(),
      )
      .subscribe(async (params) => {
        const filterParam = params.get(FILTER_LINK_PARAM)!;
        if (isSavedFilterId(filterParam)) {
          this.router.navigate([], {
            queryParams: { [FILTER_LINK_PARAM]: null, [SAVED_FILTER_LINK_PARAM]: filterParam },
            queryParamsHandling: 'merge',
            replaceUrl: true,
          });
          return;
        }

        const observationId = params.get('observationId');
        await this.filterLinkService.apply(filterParam, params.get(EXTENT_LINK_PARAM));
        // The map closes the details when the filter changes, so an observation from the same link opens after that.
        afterNextRender(
          () =>
            this.router.navigate([], {
              queryParams: { [FILTER_LINK_PARAM]: null, [EXTENT_LINK_PARAM]: null, observationId },
              queryParamsHandling: 'merge',
              replaceUrl: true,
            }),
          { injector: this.injector },
        );
        this.changeDetector.markForCheck();
      });
  }

  private setNoResultsAlert(show: boolean): void {
    if (show && this.noResultsAlert === null) {
      this.noResultsAlert = this.alertService.showWarning(this.translate.instant('home.noResults'), { autoDismissMs: 0 });
    } else if (!show && this.noResultsAlert !== null) {
      this.alertService.dismiss(this.noResultsAlert);
      this.noResultsAlert = null;
    }
  }

  private activateSavedFilterFromUrl(id: string): void {
    this.savedFilterService.findById(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: async (savedFilter) => {
        if (savedFilter) {
          await this.savedFilterService.activate(savedFilter);
        } else {
          this.alertService.showError(this.translate.instant('savedFilters.notFound'));
        }
        this.clearSavedFilterQueryParam();
      },
      error: (error: unknown) => {
        this.alertService.showError(apiErrorMessage(error, this.translate.instant('savedFilters.activateFailed')));
        this.clearSavedFilterQueryParam();
      },
    });
  }

  private clearSavedFilterQueryParam(): void {
    this.router.navigate([], { queryParams: { [SAVED_FILTER_LINK_PARAM]: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  onTabChange(event: Event) {
    const customEvent = event as CustomEvent<{ index: number }>;
    this.activeTab.set(customEvent.detail.index);
  }

  onExport() {
    if (this.exporting()) return;
    this.exportName.set('');
    this.showNameModal.set(true);
  }

  onNameModalConfirm() {
    const name = this.exportName().trim();
    if (!name || this.summaryLoading()) return;

    this.summaryLoading.set(true);

    const filter = this.buildFilter();

    this.exportService
      .getSummary(filter, name)
      .pipe(takeUntil(this.cancelSummary$), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (summary) => {
          this.summaryLoading.set(false);
          this.showNameModal.set(false);

          if (summary.exceedsHardLimit) {
            this.limitTotalRows.set(summary.totalRows ?? 0);
            this.limitHardLimit.set(summary.hardLimit ?? 0);
            this.showLimitModal.set(true);
            return;
          }

          this.estimatedFileSizeBytes.set(summary.estimatedFileSizeBytes ?? 0);
          this.exporting.set(true);
          this.startExportWithName(filter, name);
        },
        error: (error: unknown) => {
          this.summaryLoading.set(false);
          this.showNameModal.set(false);
          this.alertService.showError(apiErrorMessage(error, this.translate.instant('export.summaryFailed')));
        },
      });
  }

  onNameModalCancel() {
    this.cancelSummary$.next();
    this.summaryLoading.set(false);
    this.showNameModal.set(false);
  }

  onInfoModalClose() {
    if (this.dontShowAgain()) {
      localStorage.setItem(SKIP_EXPORT_INFO_KEY, 'true');
    }
    this.showInfoModal.set(false);
    this.dontShowAgain.set(false);
  }

  onLimitModalClose() {
    this.showLimitModal.set(false);
  }

  onFilterPanelResize(newWidth: number) {
    const validatedWidth = Math.max(this.minWidth, Math.min(newWidth, this.maxWidth));
    this.filterPanelWidth.set(validatedWidth);
  }

  toggleFilter(): void {
    this.isFilterOpen.update((open) => !open);
  }

  onWindowResize(): void {
    this.viewportTick.update((tick) => tick + 1);
  }

  onHandlePointerDown(event: PointerEvent): void {
    this.isDragging.set(true);
    this.dragStartY = event.clientY;
    this.dragStartTranslate = this.isFilterOpen() ? this.OPEN_GAP : this.getCollapsedTranslateY();
    this.dragTranslatePx.set(this.dragStartTranslate);

    const handle = event.currentTarget as Element | null;
    handle?.setPointerCapture(event.pointerId);
  }

  onHandlePointerMove(event: PointerEvent): void {
    if (!this.isDragging()) return;
    const collapsedTranslateY = this.getCollapsedTranslateY();
    const deltaY = event.clientY - this.dragStartY;
    const nextTranslateY = Math.min(Math.max(this.dragStartTranslate + deltaY, this.OPEN_GAP), collapsedTranslateY);
    this.dragTranslatePx.set(nextTranslateY);
  }

  onHandlePointerUp(event: PointerEvent): void {
    if (!this.isDragging()) return;
    this.isDragging.set(false);
    const collapsedTranslateY = this.getCollapsedTranslateY();
    const currentTranslateY = this.dragTranslatePx() ?? this.dragStartTranslate;
    const movedDistance = Math.abs(currentTranslateY - this.dragStartTranslate);

    if (movedDistance < 5) {
      this.toggleFilter();
    } else {
      this.isFilterOpen.set(currentTranslateY < collapsedTranslateY / 2);
    }
    this.dragTranslatePx.set(null);
    const handle = event.currentTarget as Element | null;
    handle?.releasePointerCapture(event.pointerId);
  }

  private getCollapsedTranslateY(): number {
    const viewportHeight = this.document.defaultView?.innerHeight ?? 0;
    return Math.max(viewportHeight - this.HEADER_HEIGHT - this.HANDLE_HEIGHT, 0);
  }

  private isMobileViewport(): boolean {
    return (this.document.defaultView?.innerWidth ?? 0) <= this.MOBILE_BREAKPOINT;
  }

  private startExportWithName(filter: ObservationSearchFilter, name: string): void {
    this.exportService.startExport(filter, name).subscribe({
      next: (response) => {
        this.exporting.set(false);
        this.exportService.trackExport(response.jobId);

        const skipInfo = localStorage.getItem(SKIP_EXPORT_INFO_KEY) === 'true';
        if (skipInfo) {
          // Har brukeren huket av «ikke vis igjen», sto det tidligere ingenting
          // igjen som bekreftet at eksporten faktisk ble startet — vellykket
          // start så nøyaktig ut som ingenting.
          this.alertService.showSuccess(this.translate.instant('export.started', { jobId: response.jobId }));
        } else {
          this.showInfoModal.set(true);
        }
      },
      error: (error: unknown) => {
        this.exporting.set(false);
        // Serveren har en konkret grunn — for mange samtidige jobber, for mange
        // rader, utløpt sesjon. Den skal vises, ikke erstattes med «prøv igjen
        // senere», som gjorde alle tre umulige å skille fra hverandre.
        this.alertService.showError(apiErrorMessage(error, this.translate.instant('export.startFailed')));
      },
    });
  }

  /**
   * Eksporten skal bruke NØYAKTIG samme filter som listevisningen søker med.
   * Filteret bygges derfor i SearchFilterService — her lå det tidligere en egen
   * kopi som manglet `taxonIds` og `registrationStatusId`.
   */
  private buildFilter(): ObservationSearchFilter {
    return this.searchFilter.observationFilter();
  }

  private getCSSVar(name: string, fallback: number): number {
    const value = this.document.documentElement ? getComputedStyle(this.document.documentElement).getPropertyValue(name).trim() : '';

    const parsedValue = Number.parseFloat(value);
    return Number.isFinite(parsedValue) ? parsedValue : fallback;
  }
}
