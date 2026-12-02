import { DOCUMENT } from '@angular/common';
import { Service, inject } from '@angular/core';
import { Params, Router } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import {
  EXTENT_LINK_PARAM,
  FILTER_LINK_PARAM,
  MAX_SHARE_LINK_LENGTH,
  SAVED_FILTER_LINK_PARAM,
  filterLinkParams,
  parseExtent,
  parseFilterLink,
} from '../../utils/filter-link';

export const SHARE_LOGIN_PARAM = 'shareLogin';

const PENDING_LOGIN_KEY = 'artskart.shareFilter.pendingLogin';

interface PendingLogin {
  filter: string;
  extent: string | null;
}

@Service()
export class ShareFilterService {
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly authService = inject(AuthService);
  private readonly searchFilter = inject(SearchFilterService);
  private readonly mapView = inject(MapViewService);

  currentFilterLink(): string | null {
    const link = this.absoluteUrl(this.currentFilterParams());
    return link.length <= MAX_SHARE_LINK_LENGTH ? link : null;
  }

  savedFilterLink(id: string): string {
    return this.absoluteUrl({ [SAVED_FILTER_LINK_PARAM]: id });
  }

  loginToSave(): void {
    const params = this.currentFilterParams();
    const pending: PendingLogin = { filter: params[FILTER_LINK_PARAM], extent: params[EXTENT_LINK_PARAM] ?? null };
    try {
      sessionStorage.setItem(PENDING_LOGIN_KEY, JSON.stringify(pending));
    } catch {
      // sessionStorage can be unavailable.
    }
    const returnUrl = new URL(this.document.location.href);
    returnUrl.searchParams.set(SHARE_LOGIN_PARAM, '1');
    this.authService.login(returnUrl.pathname + returnUrl.search);
  }

  async restoreAfterLogin(returnedFromLogin: boolean): Promise<boolean> {
    const pending = this.takePendingLogin();
    const link = pending && returnedFromLogin ? parseFilterLink(pending.filter) : null;
    if (!link) return false;
    await this.searchFilter.applyFilter(link.filter);
    const extent = pending?.extent ? parseExtent(pending.extent) : null;
    if (extent) this.mapView.requestFit(extent);
    return true;
  }

  private takePendingLogin(): PendingLogin | null {
    try {
      const stored = sessionStorage.getItem(PENDING_LOGIN_KEY);
      sessionStorage.removeItem(PENDING_LOGIN_KEY);
      const pending = stored ? (JSON.parse(stored) as PendingLogin) : null;
      return typeof pending?.filter === 'string' ? pending : null;
    } catch {
      return null;
    }
  }

  private currentFilterParams(): Record<string, string> {
    return filterLinkParams(this.searchFilter.observationFilter(), this.mapView.intendedExtent());
  }

  private absoluteUrl(queryParams: Params): string {
    const path = this.router.serializeUrl(this.router.createUrlTree(['/'], { queryParams }));
    return new URL(path, this.document.baseURI).href;
  }
}
