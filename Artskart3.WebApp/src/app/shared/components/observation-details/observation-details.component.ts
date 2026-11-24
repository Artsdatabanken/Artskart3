import {
  afterRenderEffect,
  Component,
  computed,
  CUSTOM_ELEMENTS_SCHEMA,
  ElementRef,
  inject,
  input,
  linkedSignal,
  model,
  output,
  viewChild,
} from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { tap } from 'rxjs';
import { ObservationAnnotationChangeDto, ObservationDetailDto } from '@shared/types/api.types';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationAssessmentDto, ObservationDetailDto } from '@shared/types/api.types';
import { LocaleDatePipe } from '@shared/pipes/locale-date.pipe';
import { FormatNumberPipe } from '@shared/pipes/format-number.pipe';
import { LoggingService } from '@shared/logging.service';
import { ViewPreferencesService } from '@shared/services/view-preferences/view-preferences.service';
import { RegistrationStatus, registrationStatusFromTags } from '@shared/helpers/registration-status/registration-status';
import { formatCollectors } from '@shared/helpers/collector/format-collectors';
import { formatPeriod } from '@shared/helpers/date-period/format-period';
import { localeFromLanguage } from '@shared/helpers/locale/locale';
import { originalLinkKey } from '@shared/helpers/original-site/original-site';
import { RegistrationMarkerComponent } from '../registration-marker/registration-marker.component';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { ObservationGalleryComponent } from '../observation-gallery/observation-gallery.component';
import { ImageViewerComponent } from '../image-viewer/image-viewer.component';
import { MapSource, ViewerImage } from '../image-viewer/image-source';

export type DetailState = 'loading' | 'ready' | 'notFound' | 'error';
type MapView = 'local' | 'overview';

interface AnnotationView {
  author: string;
  date: string;
  comment: string;
  changes: ObservationAnnotationChangeDto[];
}

interface PluralForms {
  one: string;
  other: string;
}

interface DetailRow {
  label: string;
  value: string;
  empty: boolean;
  status?: RegistrationStatus;
  note?: string;
  positionMasked?: boolean;
}

const NOT_FOUND_DESCRIPTION_KEYS: Record<Exclude<RegistrationStatus, 'found'>, string> = {
  absent: 'sidebar.registreringStatus.absentDescription',
  notRecovered: 'sidebar.registreringStatus.notrefoundDescription',
};

// The main behaviour is imported from the Artsobservasjoner activity, so these activities only repeat it.
const ACTIVITY_REPEATS_BEHAVIOR: Readonly<Record<string, string>> = { forage: 'feeding', stationary: 'stationary' };

// Kartverket's terms ask for a link to their site where possible; the images can't carry one.
const MAP_SOURCES: readonly MapSource[] = [
  { name: 'Kartverket', url: 'https://www.kartverket.no/' },
  { name: 'GEBCO', url: 'https://www.gebco.net/' },
  { name: 'Norsk Polarinstitutt', url: 'https://www.npolar.no/' },
];

@Component({
  imports: [TranslateModule, FormatNumberPipe, RegistrationMarkerComponent, RiskCategoryBadgeComponent, ObservationGalleryComponent, ImageViewerComponent],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  selector: 'app-observation-details',
  host: { '[class.fill-height]': 'fillHeight()' },
  styleUrl: './observation-details.component.css',
  templateUrl: './observation-details.component.html',
})
export class ObservationDetailsComponent {
  readonly observationId = input<number | null>(null);
  readonly detail = input<ObservationDetailDto | null>(null);
  readonly state = input<DetailState>('loading');
  readonly count = input(1);
  readonly position = input(1);
  readonly navigationError = input(false);
  readonly hasList = input(false);
  /** Fills the host's height instead of growing with the content, for a panel docked beside other content. */
  readonly fillHeight = input(false);
  readonly previous = output<void>();
  readonly next = output<void>();
  readonly dismiss = output<void>();
  readonly retry = output<void>();
  readonly expanded = model(false);
  private readonly preferences = inject(ViewPreferencesService);
  readonly openSections = this.preferences.openDetailSections;
  readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  readonly body = viewChild.required<ElementRef<HTMLElement>>('body');
  private readonly backButton = viewChild.required<ElementRef<HTMLElement>>('backButton');
  private readonly expandButton = viewChild.required<ElementRef<HTMLElement>>('expandButton');
  readonly viewer = linkedSignal<ViewerImage | null>(() => {
    this.observationId();
    return null;
  });
  readonly failedMaps = linkedSignal<Set<MapView>>(() => {
    this.observationId();
    return new Set();
  });
  readonly mapAttempts = linkedSignal<Record<MapView, number>>(() => {
    this.observationId();
    return { local: 0, overview: 0 };
  });
  readonly mapViews: MapView[] = ['local', 'overview'];
  private readonly translate = inject(TranslateService);
  private readonly logger = inject(LoggingService);
  private readonly api = inject(ObservationService);
  private readonly language = toSignal(this.translate.onLangChange);
  readonly currentLanguage = computed(() => this.language()?.lang ?? this.translate.getCurrentLang());
  // Separate from the details so a slow or unavailable annotation service never holds them back.
  // Keyed on the loaded details, which both hosts clear while loading, so retrying the details retries this too.
  private readonly annotationLoad = rxResource({
    params: () => this.detail()?.id,
    stream: ({ params }) =>
      this.api
        .getAnnotations(params)
        .pipe(tap({ error: (error: unknown) => this.logger.warn('Annotations unavailable', 'ObservationDetails', { id: params, error }) })),
  });
  readonly annotationsFailed = computed(() => this.annotationLoad.status() === 'error');
  readonly annotations = computed<AnnotationView[]>(() => {
    const language = this.currentLanguage();
    const annotations = this.annotationLoad.hasValue() ? this.annotationLoad.value() : [];
    return annotations.map((annotation) => ({
      author: annotation.author || this.translate.instant('observationDetails.annotations.unknownAuthor'),
      date: new LocaleDatePipe().transform(annotation.created, language),
      comment: annotation.comment ?? '',
      changes: annotation.changes ?? [],
    }));
  });
  private modal = false;
  readonly title = computed(() => {
    this.language();
    return this.detail()?.popularName || this.detail()?.scientificName || this.translate.instant('observationDetails.title');
  });
  readonly originalLinkKey = computed(() => originalLinkKey(this.detail()?.originalUrl ?? ''));
  readonly displayedAssessments = computed<ObservationAssessmentDto[]>(() => {
    const detail = this.detail();
    if (detail?.assessments?.length) return detail.assessments;
    if (detail?.categoryId == null || !detail.categoryCode || detail.categoryTypeId == null) return [];
    return [
      {
        categoryId: detail.categoryId,
        categoryCode: detail.categoryCode,
        categoryTypeId: detail.categoryTypeId,
        assessmentUrl: detail.assessmentUrl,
      },
    ];
  });
  readonly sections = computed(() => {
    const d = this.detail();
    const language = this.currentLanguage();
    const row = (label: string, text: unknown, emptyKey = 'notProvided'): DetailRow =>
      text == null || text === ''
        ? { label, value: this.translate.instant(`observationDetails.${emptyKey}`), empty: true }
        : { label, value: String(text), empty: false };
    const rowIfGiven = (label: string, text: string | null | undefined): DetailRow[] => (text ? [row(label, text)] : []);
    const period = formatPeriod(d?.collectedPeriod, language);
    const quality =
      d?.quality != null && d.quality >= 0 && d.quality <= 3 ? this.translate.instant(`observationDetails.qualities.${d.quality}`) : '';
    const validated = d?.tags?.includes('Validated') ? this.translate.instant('observationDetails.validated') : '';
    const warning =
      d?.hasErrors || d?.tags?.some((tag) => ['QualityIssue', 'Blocked'].includes(tag))
        ? this.translate.instant('observationDetails.qualityWarning')
        : '';
    const status = registrationStatusFromTags(d?.tags);
    const sensitive = d?.tags?.includes('Sensitive') ?? false;
    return [
      {
        id: 'observation',
        rows: [
          {
            ...row('registration', this.translate.instant(`observationList.${status}`)),
            status,
            note: status === 'found' ? '' : this.translate.instant(NOT_FOUND_DESCRIPTION_KEYS[status]).toLocaleLowerCase(language),
          },
          period ? row('period', period) : row('date', new LocaleDatePipe().transform(d?.collected, language)),
          row('collector', formatCollectors(d?.collector)),
          ...rowIfGiven('identifiedBy', d?.identifiedBy && [d.identifiedBy, d.identifiedYear].filter((part) => part != null).join(', ')),
          ...rowIfGiven('identificationRemarks', d?.identificationRemarks),
          row('basis', this.lookup('sidebar.basisOfRecordName', d?.basisOfRecord)),
          row('activity', this.activity(d, language)),
          ...rowIfGiven('count', this.countWithUnit(d, language)),
          row(
            'quality',
            [quality, validated, warning].filter(Boolean).join(' · ') || this.translate.instant('observationDetails.noKnownIssues'),
          ),
          ...rowIfGiven('habitat', d?.habitat),
          ...rowIfGiven('substrate', d?.substrate),
          ...rowIfGiven('notes', d?.notes),
        ],
      },
      {
        id: 'place',
        rows: [
          row('locality', d?.locality),
          ...rowIfGiven('protectedAreas', d?.protectedAreas?.join(', ')),
          row('municipality', d?.municipalities?.join(', ')),
          row('county', d?.counties?.join(', ')),
          row('latitude', d?.point?.latitude),
          { ...row('longitude', d?.point?.longitude), positionMasked: sensitive },
          row('precision', d?.coordinatePrecision != null ? `${d.coordinatePrecision} m` : null),
        ],
      },
      {
        id: 'dataset',
        rows: [
          row('institution', d?.institution, 'noInstitution'),
          row('projects', d?.projects?.join(', '), 'noProjects'),
          row('dataset', d?.dataset, 'noDataset'),
          row('catalogNumber', d?.catalogNumber),
          ...rowIfGiven('occurrenceId', d?.occurrenceId),
        ],
      },
    ];
  });

  constructor() {
    afterRenderEffect(() => {
      const dialog = this.dialog().nativeElement;
      const expanded = this.expanded();
      if (!dialog.open || this.modal !== expanded) {
        const changingLayout = dialog.open;
        const active = dialog.ownerDocument.activeElement;
        let restore = changingLayout && active instanceof HTMLElement && dialog.contains(active) && !active.hidden ? active : null;
        while (restore?.shadowRoot?.activeElement instanceof HTMLElement) {
          restore = restore.shadowRoot.activeElement;
        }
        if (dialog.open) dialog.close();
        this.modal = expanded;
        if (expanded) dialog.showModal();
        else dialog.show();
        if (restore) {
          restore.focus({ preventScroll: true });
        } else if (changingLayout) {
          const control = expanded ? this.backButton() : this.expandButton();
          control.nativeElement.shadowRoot?.querySelector('button')?.focus({ preventScroll: true });
        }
      }
    });
    afterRenderEffect(() => {
      this.observationId();
      this.body().nativeElement.scrollTop = 0;
      // The list and gallery switch the observation from a tab that is then hidden, taking focus with it.
      // Reopening lets the dialog move focus into itself.
      const dialog = this.dialog().nativeElement;
      if (dialog.open && !this.modal && !dialog.contains(dialog.ownerDocument.activeElement)) {
        dialog.close();
        dialog.show();
      }
    });
  }

  retryAnnotations(): void {
    this.annotationLoad.reload();
  }

  setSection(id: string, event: Event): void {
    const item = event.currentTarget;
    if (!(item instanceof HTMLElement) || !('open' in item) || typeof item.open !== 'boolean') {
      this.logger.error('Invalid accordion toggle event', 'ObservationDetails', id);
      return;
    }
    this.preferences.setDetailSectionOpen(id, item.open);
  }

  cancel(event: Event): void {
    event.preventDefault();
    this.dismiss.emit();
  }

  toggleExpanded(): void {
    this.expanded.update((value) => !value);
  }

  mapUrl(view: MapView): string {
    return `/api/observations/${this.observationId()}/maps/${view}?attempt=${this.mapAttempts()[view]}`;
  }

  mapFailed(view: MapView): void {
    this.logger.warn('Observation map unavailable', 'ObservationDetails', { id: this.observationId(), view });
    this.failedMaps.update((failed) => new Set(failed).add(view));
    this.viewer.set(null);
  }

  retryMap(view: MapView): void {
    this.mapAttempts.update((attempts) => ({ ...attempts, [view]: attempts[view] + 1 }));
    this.failedMaps.update((failed) => {
      const next = new Set(failed);
      next.delete(view);
      return next;
    });
  }

  enlargeMap(view: MapView): void {
    this.viewer.set({ src: this.mapUrl(view), alt: this.translate.instant(`observationDetails.maps.${view}`), mapSources: MAP_SOURCES });
  }

  viewerFailed(): void {
    const src = this.viewer()?.src;
    const view = this.mapViews.find((view) => this.mapUrl(view) === src);
    if (view) this.mapFailed(view);
  }

  private activity(detail: ObservationDetailDto | null, language: string): string {
    const behaviors = detail?.behaviors ?? [];
    const behaviorText = behaviors.map((name) => this.lookup('sidebar.behaviorName', name)).join(', ');
    const code = detail?.activity?.toLowerCase();
    if (!code || behaviors.some((name) => name.toLowerCase() === ACTIVITY_REPEATS_BEHAVIOR[code])) return behaviorText;
    const activity = this.lookup('observationDetails.activities', detail?.activity);
    return behaviorText ? `${behaviorText} – ${activity.charAt(0).toLocaleLowerCase(language)}${activity.slice(1)}` : activity;
  }

  private countWithUnit(detail: ObservationDetailDto | null, language: string): string | null | undefined {
    const unit = detail?.countUnit;
    if (!detail?.count || !unit) return detail?.count;
    const key = `observationDetails.countUnits.${unit.toLowerCase()}`;
    const label: unknown = this.translate.instant(key);
    const form = new Intl.PluralRules(localeFromLanguage(language)).select(Number(detail.count.replace(',', '.')));
    const translated = isPluralForms(label) ? label[form === 'one' ? 'one' : 'other'] : label === key ? unit : String(label);
    return `${detail.count} ${translated}`;
  }

  private lookup(prefix: string, name: string | null | undefined): string {
    if (!name) return '';
    const key = `${prefix}.${name.toLowerCase()}`;
    const label: string = this.translate.instant(key);
    return label === key ? name : label;
  }
}

function isPluralForms(value: unknown): value is PluralForms {
  return typeof value === 'object' && value !== null && 'one' in value && 'other' in value;
}
