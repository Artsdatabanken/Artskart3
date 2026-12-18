import { Service, WritableSignal, inject, signal } from '@angular/core';
import { LoggingService } from '@shared/logging.service';
import { FilterSection } from '@shared/components/filter-chips/filter-chips.component';
import { OBSERVATION_GROUPINGS, ObservationGrouping } from '@shared/components/observation-list.component/observation-list.model';

const GROUPING_KEY = 'artskart.observationList.grouping';
const DETAIL_SECTIONS_KEY = 'artskart.observationDetails.openSections';
const FILTER_SECTIONS_KEY = 'artskart.filter.openSections';
const STATISTICS_SECTIONS_KEY = 'artskart.statistics.openSections';

@Service()
export class ViewPreferencesService {
  private readonly logger = inject(LoggingService);
  private readonly grouping = signal<ObservationGrouping>(
    this.read(GROUPING_KEY, (value) => OBSERVATION_GROUPINGS.find((grouping) => grouping === value)) ?? 'taxonGroup',
  );
  private readonly detailSections = signal<ReadonlySet<string>>(new Set(this.read(DETAIL_SECTIONS_KEY, sectionIds) ?? ['observation']));
  private readonly filterSections = signal<ReadonlySet<string>>(new Set(this.read(FILTER_SECTIONS_KEY, sectionIds) ?? []));
  private readonly statisticsSections = signal<ReadonlySet<string>>(new Set(this.read(STATISTICS_SECTIONS_KEY, sectionIds) ?? ['species']));

  readonly observationGrouping = this.grouping.asReadonly();
  readonly openDetailSections = this.detailSections.asReadonly();
  readonly openFilterSections = this.filterSections.asReadonly();
  readonly openStatisticsSections = this.statisticsSections.asReadonly();

  setObservationGrouping(grouping: ObservationGrouping): void {
    this.grouping.set(grouping);
    this.write(GROUPING_KEY, grouping);
  }

  setDetailSectionOpen(id: string, open: boolean): void {
    this.setOpen(this.detailSections, DETAIL_SECTIONS_KEY, id, open);
  }

  setFilterSectionOpen(section: FilterSection, open: boolean): void {
    this.setOpen(this.filterSections, FILTER_SECTIONS_KEY, section, open);
  }

  setStatisticsSectionOpen(section: string, open: boolean): void {
    this.setOpen(this.statisticsSections, STATISTICS_SECTIONS_KEY, section, open);
  }

  private setOpen(sections: WritableSignal<ReadonlySet<string>>, key: string, id: string, open: boolean): void {
    if (sections().has(id) === open) return;
    const next = new Set(sections());
    if (open) next.add(id);
    else next.delete(id);
    sections.set(next);
    this.write(key, [...next]);
  }

  private read<T>(key: string, parse: (value: unknown) => T | undefined): T | undefined {
    try {
      const stored = localStorage.getItem(key);
      return stored === null ? undefined : parse(JSON.parse(stored));
    } catch (e: unknown) {
      this.logger.warn(`Failed to read ${key} from localStorage:`, 'ViewPreferencesService', e);
      return undefined;
    }
  }

  private write(key: string, value: unknown): void {
    try {
      localStorage.setItem(key, JSON.stringify(value));
    } catch (e: unknown) {
      this.logger.warn(`Failed to save ${key} to localStorage:`, 'ViewPreferencesService', e);
    }
  }
}

function sectionIds(value: unknown): string[] | undefined {
  return Array.isArray(value) ? value.filter((id): id is string => typeof id === 'string') : undefined;
}
