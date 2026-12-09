import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { RememberedFilterService } from './remembered-filter.service';
import { MapViewService } from '../map-view/map-view.service';
import { SearchFilterService } from '../search-filter/search-filter.service';
import { ObservationSearchFilter } from '../../types/api.types';

const STORAGE_KEY = 'artskart.currentFilter';

describe('RememberedFilterService', () => {
  let service: RememberedFilterService;
  let mapView: MapViewService;
  const observationFilter = signal<ObservationSearchFilter>({});
  const applyFilter = vi.fn(async (filter: ObservationSearchFilter) => observationFilter.set(filter));

  const stored = () => JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? 'null');
  const store = (value: unknown) => sessionStorage.setItem(STORAGE_KEY, JSON.stringify(value));

  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    observationFilter.set({});

    TestBed.configureTestingModule({
      providers: [{ provide: SearchFilterService, useValue: { observationFilter, applyFilter } }],
    });
    service = TestBed.inject(RememberedFilterService);
    mapView = TestBed.inject(MapViewService);
  });

  it('puts back the filter and map area from before the page load', async () => {
    store({ filter: '{"taxonIds":[31133]}', extent: '-60001,6640000,270000,6660000' });

    expect(await service.start(true)).toBe(true);

    expect(applyFilter).toHaveBeenCalledWith({ taxonIds: [31133] });
    expect(mapView.requestedExtent()).toEqual([-60001, 6640000, 270000, 6660000]);
  });

  it('remembers changes to the filter and map area once started', async () => {
    await service.start(true);
    observationFilter.set({ taxonGroupIds: [1] });
    mapView.currentExtent.set([100000.5, 6600000, 200000, 6700000]);
    TestBed.tick();

    expect(stored()).toEqual({ filter: '{"taxonGroupIds":[1]}', extent: '100000,6600000,200000,6700000' });
  });

  it('remembers nothing before it starts, so the default filter never replaces the stored one', () => {
    store({ filter: '{"taxonIds":[31133]}' });
    TestBed.tick();

    expect(stored()).toEqual({ filter: '{"taxonIds":[31133]}' });
  });

  it('keeps the filter a link sets, and remembers that one instead', async () => {
    store({ filter: '{"taxonIds":[31133]}' });

    expect(await service.start(false)).toBe(false);
    observationFilter.set({ taxonIds: [26016] });
    TestBed.tick();

    expect(applyFilter).not.toHaveBeenCalled();
    expect(stored()).toEqual({ filter: '{"taxonIds":[26016]}' });
  });

  it('restores only once per page load', async () => {
    store({ filter: '{"taxonIds":[31133]}' });
    await service.start(true);
    store({ filter: '{"taxonIds":[26016]}' });

    expect(await service.start(true)).toBe(false);
    expect(applyFilter).toHaveBeenCalledTimes(1);
  });

  it.each(['{not json', '"text"', '{"extent":"1,2,3,4"}', '{"filter":"[1]"}'])('ignores a stored value it cannot read: %s', async (value) => {
    sessionStorage.setItem(STORAGE_KEY, value);

    expect(await service.start(true)).toBe(false);
    expect(applyFilter).not.toHaveBeenCalled();
    expect(mapView.requestedExtent()).toBeNull();
  });
});
