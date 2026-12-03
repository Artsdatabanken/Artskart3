import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { ShareFilterService } from './share-filter.service';
import { AuthService } from '../auth/auth.service';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';
import { MAX_SHARE_LINK_LENGTH } from '../../utils/filter-link';

describe('ShareFilterService', () => {
  let service: ShareFilterService;
  let mapView: MapViewService;
  const observationFilter = signal<ObservationSearchFilter>({});
  const applyFilter = vi.fn().mockResolvedValue(undefined);
  const authService = { login: vi.fn() };

  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    observationFilter.set({ taxonIds: [31133] });

    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: authService },
        { provide: SearchFilterService, useValue: { observationFilter, applyFilter } },
      ],
    });
    service = TestBed.inject(ShareFilterService);
    mapView = TestBed.inject(MapViewService);
    mapView.currentExtent.set([-60000.4, 6640000, 270000, 6660000]);
  });

  it('links to the filter and map area on the home page', () => {
    const link = new URL(service.currentFilterLink()!);

    expect(link.origin).toBe(new URL(document.baseURI).origin);
    expect(link.pathname).toBe('/');
    expect(link.searchParams.get('filter')).toBe('{"taxonIds":[31133]}');
    expect(link.searchParams.get('extent')).toBe('-60001,6640000,270000,6660000');
  });

  it('gives no link when it would be too long to share', () => {
    const corners = Array.from({ length: 200 }, (_, i) => `${100000 + i} ${6600000 + i}`);
    observationFilter.set({ customAreaWkt: `POLYGON((${[...corners, corners[0]].join(',')}))` });

    expect(service.currentFilterLink()).toBeNull();
  });

  it('allows a link of exactly the maximum length, and no longer', () => {
    const withName = (length: number) => observationFilter.set({ municipalityIds: ['x'.repeat(length)] });
    withName(1);
    const room = MAX_SHARE_LINK_LENGTH - service.currentFilterLink()!.length;

    withName(1 + room);
    expect(service.currentFilterLink()?.length).toBe(MAX_SHARE_LINK_LENGTH);

    withName(2 + room);
    expect(service.currentFilterLink()).toBeNull();
  });

  it('uses a requested map area before the map has moved there', () => {
    mapView.requestFit([100000, 6600000, 200000, 6700000]);

    expect(new URL(service.currentFilterLink()!).searchParams.get('extent')).toBe('100000,6600000,200000,6700000');
  });

  it('links to a saved filter by its ID', () => {
    const link = new URL(service.savedFilterLink('0193f4d2-8c1a-7c3e-9b2a-4f5e6d7c8b9a'));

    expect(link.pathname).toBe('/');
    expect(link.search).toBe('?savedFilter=0193f4d2-8c1a-7c3e-9b2a-4f5e6d7c8b9a');
  });

  it('logs in with a return URL that marks the share login', () => {
    service.loginToSave();

    const returnUrl = new URL(authService.login.mock.calls[0][0] as string, document.baseURI);
    expect(returnUrl.searchParams.get('shareLogin')).toBe('1');
  });

  it('puts the filter back once when the page load returns from that login', async () => {
    service.loginToSave();

    expect(await service.restoreAfterLogin(true)).toBe(true);
    expect(applyFilter).toHaveBeenCalledWith({ taxonIds: [31133] });
    expect(mapView.requestedExtent()).toEqual([-60001, 6640000, 270000, 6660000]);

    expect(await service.restoreAfterLogin(true)).toBe(false);
    expect(applyFilter).toHaveBeenCalledTimes(1);
  });

  it('discards the filter on any other page load, so an abandoned login never brings it back', async () => {
    service.loginToSave();

    expect(await service.restoreAfterLogin(false)).toBe(false);
    expect(await service.restoreAfterLogin(true)).toBe(false);
    expect(applyFilter).not.toHaveBeenCalled();
  });

  it('does nothing without a stored filter, or with an unreadable one', async () => {
    expect(await service.restoreAfterLogin(true)).toBe(false);

    sessionStorage.setItem('artskart.shareFilter.pendingLogin', '{not json');
    expect(await service.restoreAfterLogin(true)).toBe(false);
    expect(applyFilter).not.toHaveBeenCalled();
  });
});
