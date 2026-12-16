import { TestBed } from '@angular/core/testing';
import { LoggingService } from '../../logging.service';
import { ViewPreferencesService } from './view-preferences.service';

describe('ViewPreferencesService', () => {
  afterEach(() => localStorage.clear());

  it('groups by taxon group and opens only the first detail section by default', () => {
    const service = TestBed.inject(ViewPreferencesService);

    expect(service.observationGrouping()).toBe('taxonGroup');
    expect([...service.openDetailSections()]).toEqual(['observation']);
    expect([...service.openFilterSections()]).toEqual([]);
    expect([...service.openStatisticsSections()]).toEqual(['species']);
  });

  it('restores the choices saved in an earlier session', () => {
    const first = TestBed.inject(ViewPreferencesService);
    first.setObservationGrouping('redList');
    first.setDetailSectionOpen('observation', false);
    first.setDetailSectionOpen('dataset', true);
    first.setFilterSectionOpen('period', true);
    first.setFilterSectionOpen('areas', true);
    first.setFilterSectionOpen('period', false);
    first.setStatisticsSectionOpen('species', false);
    first.setStatisticsSectionOpen('years', true);

    TestBed.resetTestingModule();
    const restored = TestBed.inject(ViewPreferencesService);

    expect(restored.observationGrouping()).toBe('redList');
    expect([...restored.openDetailSections()]).toEqual(['dataset']);
    expect([...restored.openFilterSections()]).toEqual(['areas']);
    expect([...restored.openStatisticsSections()]).toEqual(['years']);
  });

  it('falls back to the defaults when the saved values are unusable', () => {
    localStorage.setItem('artskart.observationList.grouping', JSON.stringify('species'));
    localStorage.setItem('artskart.observationDetails.openSections', '{not json');
    localStorage.setItem('artskart.filter.openSections', JSON.stringify({ period: true }));
    const logWarn = vi.spyOn(TestBed.inject(LoggingService), 'warn').mockImplementation(() => undefined);

    const service = TestBed.inject(ViewPreferencesService);

    expect(service.observationGrouping()).toBe('taxonGroup');
    expect([...service.openDetailSections()]).toEqual(['observation']);
    expect([...service.openFilterSections()]).toEqual([]);
    expect(logWarn).toHaveBeenCalledWith(
      'Failed to read artskart.observationDetails.openSections from localStorage:',
      'ViewPreferencesService',
      expect.any(SyntaxError),
    );
  });

  it('keeps the choices for the session when localStorage is unavailable', () => {
    const setItem = vi.fn(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError');
    });
    vi.stubGlobal('localStorage', { getItem: () => null, setItem });
    const logWarn = vi.spyOn(TestBed.inject(LoggingService), 'warn').mockImplementation(() => undefined);
    try {
      const service = TestBed.inject(ViewPreferencesService);
      service.setObservationGrouping('location');
      expect(service.observationGrouping()).toBe('location');
      expect(setItem).toHaveBeenCalled();
      expect(logWarn).toHaveBeenCalledWith(
        'Failed to save artskart.observationList.grouping to localStorage:',
        'ViewPreferencesService',
        expect.any(DOMException),
      );
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
