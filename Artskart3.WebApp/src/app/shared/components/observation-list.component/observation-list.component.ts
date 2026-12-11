import { Component, computed, CUSTOM_ELEMENTS_SCHEMA, effect, inject, input, output } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { LoggingService } from '@shared/logging.service';
import { LocaleDatePipe } from '@shared/pipes/locale-date.pipe';
import { MeterUnitPipe } from '@shared/pipes/meter-unit.pipe';
import { FormatNumberPipe } from '@shared/pipes/format-number.pipe';
import { ViewPreferencesService } from '@shared/services/view-preferences/view-preferences.service';
import { ObservationSummaryRowDto } from '@shared/types/api.types';
import { ObservationTreeComponent } from '../observation-tree/observation-tree.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';
import {
  buildObservationTree,
  hasUnknownCategory,
  OBSERVATION_GROUPINGS,
  ObservationRequestState,
  ObservationSelection,
  speciesNodes,
  SpeciesQuery,
  totalCount,
} from './observation-list.model';
import { ObservationPages } from './observation-pages';

@Component({
  selector: 'app-observation-list',
  imports: [TranslateModule, MeterUnitPipe, FormatNumberPipe, ObservationTreeComponent, LoadingIndicatorComponent],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './observation-list.component.html',
  styleUrl: './observation-list.component.css',
})
export class ObservationListComponent {
  readonly rows = input<readonly ObservationSummaryRowDto[]>([]);
  readonly selection = input.required<ObservationSelection>();
  readonly requestState = input<ObservationRequestState>('ready');
  readonly retry = output<void>();
  readonly dismiss = output<void>();
  readonly observationActivated = output<number>();
  readonly filters = OBSERVATION_GROUPINGS;

  private readonly preferences = inject(ViewPreferencesService);
  readonly currentFilter = this.preferences.observationGrouping;
  private readonly translate = inject(TranslateService);
  private readonly logger = inject(LoggingService);
  private readonly pages = inject(ObservationPages);
  private readonly languageChange = toSignal(this.translate.onLangChange);
  private readonly datePipe = new LocaleDatePipe();

  readonly language = computed(() => this.languageChange()?.lang ?? this.translate.getCurrentLang());
  readonly groups = computed(() => {
    const language = this.language();
    return buildObservationTree(
      this.rows(),
      this.currentFilter(),
      language,
      (key, params) => this.translate.instant(key, params),
      (date) => this.datePipe.transform(date, language),
      (query, count) => this.pages.observationsOf(query, count),
    );
  });
  readonly resetKey = computed(() => `${this.selection().key}/${this.currentFilter()}`);
  readonly speciesNodes = computed(() => speciesNodes(this.groups()));
  readonly total = computed(() => totalCount(this.rows()));
  readonly location = computed(() => {
    if (this.selection().locationIds.length !== 1) return null;
    const rows = this.rows();
    const unique = (field: 'locality' | 'municipalityName' | 'countyName') => {
      const names = new Set(rows.map((o) => o[field]?.trim() || null));
      return names.size === 1 ? [...names][0] : null;
    };
    return {
      name: unique('locality'),
      areas: [unique('municipalityName'), unique('countyName')].filter(Boolean).join(', '),
      coordinatePrecision: rows[0]?.coordinatePrecision ?? null,
    };
  });

  constructor() {
    effect(() => {
      const unknown = this.rows().filter(hasUnknownCategory);
      if (unknown.length)
        this.logger.warn('Unknown observation assessment metadata', 'ObservationList', [
          ...new Set(unknown.map((o) => `${o.categoryCode} (${o.categoryTypeId})`)),
        ]);
    });
  }

  loadPage({ query, page }: { query: SpeciesQuery; page: number }): void {
    this.pages.load(query, page);
  }

  setGrouping(event: Event): void {
    const value = (event as CustomEvent<{ value: string }>).detail.value;
    const grouping = this.filters.find((filter) => filter === value);
    if (!grouping) {
      this.logger.error('Invalid observation grouping', 'ObservationList', value);
      return;
    }

    this.preferences.setObservationGrouping(grouping);
  }
}
