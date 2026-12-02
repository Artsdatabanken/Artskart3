import { Service, effect, inject, signal } from '@angular/core';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { EXTENT_LINK_PARAM, FILTER_LINK_PARAM, filterLinkParams, parseExtent, parseFilterLink } from '../../utils/filter-link';

const STORAGE_KEY = 'artskart.currentFilter';

/** Keeps the filter and map area of this tab in sessionStorage, so a reload or a login brings them back. */
@Service()
export class RememberedFilterService {
  private readonly searchFilter = inject(SearchFilterService);
  private readonly mapView = inject(MapViewService);
  private readonly remembering = signal(false);
  private started = false;

  private readonly _remember = effect(() => {
    if (!this.remembering()) return;
    const params = filterLinkParams(this.searchFilter.observationFilter(), this.mapView.intendedExtent());
    try {
      sessionStorage.setItem(STORAGE_KEY, JSON.stringify(params));
    } catch {
      // sessionStorage can be unavailable.
    }
  });

  /**
   * Puts back what the tab had before this page load, unless a link sets the filter instead, and remembers
   * every change from then on. Only the first call in a page load does anything.
   */
  async start(restore: boolean): Promise<boolean> {
    if (this.started) return false;
    this.started = true;
    try {
      return restore && (await this.restore());
    } finally {
      this.remembering.set(true);
    }
  }

  private async restore(): Promise<boolean> {
    const stored = this.read();
    const link = stored ? parseFilterLink(stored[FILTER_LINK_PARAM]) : null;
    if (!stored || !link) return false;

    await this.searchFilter.applyFilter(link.filter);
    const extent = stored[EXTENT_LINK_PARAM] ? parseExtent(stored[EXTENT_LINK_PARAM]) : null;
    if (extent) this.mapView.requestFit(extent);
    return true;
  }

  private read(): Record<string, string> | null {
    try {
      const stored: unknown = JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? 'null');
      if (typeof stored !== 'object' || stored === null) return null;
      const { [FILTER_LINK_PARAM]: filter, [EXTENT_LINK_PARAM]: extent } = stored as Record<string, unknown>;
      if (typeof filter !== 'string') return null;
      return typeof extent === 'string' ? { [FILTER_LINK_PARAM]: filter, [EXTENT_LINK_PARAM]: extent } : { [FILTER_LINK_PARAM]: filter };
    } catch {
      return null;
    }
  }
}
