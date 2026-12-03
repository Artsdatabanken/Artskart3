import { DOCUMENT } from '@angular/common';
import { Service, inject } from '@angular/core';
import { Params, Router } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { MAX_SHARE_LINK_LENGTH, SAVED_FILTER_LINK_PARAM, filterLinkParams } from '../../utils/filter-link';

export const SHARE_LOGIN_PARAM = 'shareLogin';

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

  /** Returns from the login with a mark that reopens the share dialog. */
  loginToSave(): void {
    const returnUrl = new URL(this.document.location.href);
    returnUrl.searchParams.set(SHARE_LOGIN_PARAM, '1');
    this.authService.login(returnUrl.pathname + returnUrl.search);
  }

  private currentFilterParams(): Record<string, string> {
    return filterLinkParams(this.searchFilter.observationFilter(), this.mapView.intendedExtent());
  }

  private absoluteUrl(queryParams: Params): string {
    const path = this.router.serializeUrl(this.router.createUrlTree(['/'], { queryParams }));
    return new URL(path, this.document.baseURI).href;
  }
}
