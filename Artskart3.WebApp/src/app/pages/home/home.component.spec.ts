import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA, signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, ParamMap, Router } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { BehaviorSubject, of } from 'rxjs';
import { HomeComponent } from './home.component';
import { MapComponent } from '../../shared/components/map.component/map.component';
import { ListViewComponent } from '../../shared/components/list-view/list-view.component';
import { GalleryViewComponent } from '../../shared/components/gallery-view/gallery-view.component';
import { SidebarComponent } from '../../shared/components/sidebar/sidebar.component';
import { ResizablePanelComponent } from '../../shared/components/resizable-panel/resizable-panel.component';
import { SaveFilterDialogComponent } from '../../shared/components/save-filter-dialog/save-filter-dialog.component';
import { ShareFilterDialogComponent } from '../../shared/components/share-filter-dialog/share-filter-dialog.component';
import { AuthService } from '../../shared/services/auth/auth.service';
import { SavedFilterService } from '../../shared/services/saved-filter/saved-filter.service';
import { AlertService } from '../../shared/services/alert/alert.service';
import { SharedSavedFilterDto } from '../../shared/types/api.types';
import { CustomAreaDrawingService } from '../../shared/services/custom-area-drawing/custom-area-drawing.service';
import { FilterLinkService } from '../../shared/services/filter-link/filter-link.service';
import { RememberedFilterService } from '../../shared/services/remembered-filter/remembered-filter.service';
import { MapViewService } from '../../shared/services/map-view/map-view.service';
import { FilterUsageService } from '../../shared/services/filter-usage/filter-usage.service';
import { FilterStateService } from '../../shared/services/filter-state/filter-state.service';
import { MapPanelStateService } from '../../shared/services/map/map-panel-state.service';

describe('HomeComponent', () => {
  let fixture: ComponentFixture<HomeComponent>;
  let queryParamMap: BehaviorSubject<ParamMap>;
  let session: unknown;

  const savedFilter: SharedSavedFilterDto = { id: 'abc', name: 'Fugler', filter: { taxonGroupIds: [1] } };
  const router = { navigate: vi.fn() };
  const authService = {
    isAuthenticated: signal(true),
    getSession: vi.fn(() => of(session)),
    login: vi.fn(),
  };
  const savedFilterService = {
    getShared: vi.fn(),
    activate: vi.fn().mockResolvedValue(undefined),
  };
  const alertService = { showError: vi.fn(), showSuccess: vi.fn(), showInfo: vi.fn() };
  const filterLinkService = { apply: vi.fn().mockResolvedValue(undefined) };
  const rememberedFilter = { start: vi.fn().mockResolvedValue(false) };
  const filterUsage = { start: vi.fn() };

  async function create(filterId: string | null): Promise<void> {
    await createWithParams(filterId ? { savedFilter: filterId } : {});
  }

  async function createWithParams(params: Record<string, string>): Promise<void> {
    queryParamMap = new BehaviorSubject(convertToParamMap(params));

    await TestBed.configureTestingModule({
      imports: [HomeComponent, TranslateModule.forRoot()],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { queryParamMap } },
        { provide: Router, useValue: router },
        { provide: AuthService, useValue: authService },
        { provide: SavedFilterService, useValue: savedFilterService },
        { provide: AlertService, useValue: alertService },
        { provide: FilterLinkService, useValue: filterLinkService },
        { provide: RememberedFilterService, useValue: rememberedFilter },
        { provide: FilterUsageService, useValue: filterUsage },
      ],
    })
      .overrideComponent(HomeComponent, {
        remove: {
          imports: [
            MapComponent,
            ListViewComponent,
            GalleryViewComponent,
            SidebarComponent,
            ResizablePanelComponent,
            SaveFilterDialogComponent,
            ShareFilterDialogComponent,
          ],
        },
        add: { schemas: [CUSTOM_ELEMENTS_SCHEMA] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(HomeComponent);
    await fixture.whenStable();
  }

  beforeEach(() => {
    vi.clearAllMocks();
    rememberedFilter.start.mockReset().mockResolvedValue(false);
    session = [{ type: 'sub', value: '1' }];
  });

  it('aktiverer filteret, viser navnet og fjerner parameteren fra URL-en', async () => {
    savedFilterService.getShared.mockReturnValue(of(savedFilter));

    await create('abc');

    expect(savedFilterService.getShared).toHaveBeenCalledWith('abc');
    expect(savedFilterService.activate).toHaveBeenCalledWith(savedFilter);
    expect(alertService.showInfo).toHaveBeenCalledWith('savedFilters.activated');
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { savedFilter: null }, replaceUrl: true }));
  });

  it('viser en feil når filteret ikke finnes, og fjerner parameteren', async () => {
    savedFilterService.getShared.mockReturnValue(of(null));

    await create('slettet');

    expect(savedFilterService.activate).not.toHaveBeenCalled();
    expect(alertService.showError).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalled();
  });

  it('korter av lange filternavn i meldingen, siden hvem som helst kan navngi et delt filter', async () => {
    const instant = vi.spyOn(TranslateService.prototype, 'instant');
    savedFilterService.getShared.mockReturnValue(of({ ...savedFilter, name: 'x'.repeat(61) }));

    await create('abc');

    expect(instant).toHaveBeenCalledWith('savedFilters.activated', { name: `${'x'.repeat(59)}…` });
    instant.mockRestore();
  });

  it('aktiverer filteret én gang selv om andre parametre endres før det fjernes', async () => {
    savedFilterService.getShared.mockReturnValue(of(savedFilter));
    await create('abc');

    queryParamMap.next(convertToParamMap({ savedFilter: 'abc', observationId: '7' }));
    await fixture.whenStable();

    expect(savedFilterService.getShared).toHaveBeenCalledTimes(1);
    expect(alertService.showInfo).toHaveBeenCalledTimes(1);
  });

  it('aktiverer delte filtre uten innlogging', async () => {
    session = null;
    savedFilterService.getShared.mockReturnValue(of(savedFilter));

    await create('abc');

    expect(authService.login).not.toHaveBeenCalled();
    expect(savedFilterService.activate).toHaveBeenCalledWith(savedFilter);
  });

  describe('husket filter', () => {
    it('henter fram filteret fra før sidelastingen', async () => {
      await create(null);

      expect(rememberedFilter.start).toHaveBeenCalledWith(true);
    });

    it('lar en filterlenke i URL-en vinne over det huskede filteret', async () => {
      await createWithParams({ filter: '{"taxonIds":[26016]}' });

      expect(rememberedFilter.start).toHaveBeenCalledWith(false);
    });

    it('lar et delt filter i URL-en vinne over det huskede filteret', async () => {
      savedFilterService.getShared.mockReturnValue(of(savedFilter));

      await create('abc');

      expect(rememberedFilter.start).toHaveBeenCalledWith(false);
    });

    it('åpner observasjonen i URL-en igjen etter at filteret er hentet fram, siden kartet lukker detaljene', async () => {
      rememberedFilter.start.mockImplementation(async () => {
        TestBed.inject(FilterStateService).periodFrom.set(2000);
        return true;
      });

      await createWithParams({ observationId: '7' });
      await render();

      expect(router.navigate.mock.calls.map(([, extras]) => extras.queryParams)).toEqual([
        { observationId: null, occurrenceId: null },
        { observationId: '7', occurrenceId: null },
      ]);
    });

    it('slår opp occurrenceId-en i URL-en igjen etter at filteret er hentet fram', async () => {
      rememberedFilter.start.mockImplementation(async () => {
        TestBed.inject(FilterStateService).periodFrom.set(2000);
        return true;
      });

      await createWithParams({ occurrenceId: 'urn:catalog:O:V:123' });
      await render();

      expect(router.navigate.mock.calls.map(([, extras]) => extras.queryParams)).toEqual([
        { observationId: null, occurrenceId: null },
        { observationId: null, occurrenceId: 'urn:catalog:O:V:123' },
      ]);
    });

    it('lar detaljene være når det huskede filteret er det samme som før', async () => {
      rememberedFilter.start.mockResolvedValue(true);

      await createWithParams({ observationId: '7' });
      await render();

      expect(router.navigate).not.toHaveBeenCalled();
    });

    it('åpner ikke delingsdialogen etter en vanlig sidelasting', async () => {
      rememberedFilter.start.mockResolvedValue(true);

      await create(null);

      expect(fixture.componentInstance.showShareFilterModal()).toBe(false);
    });
  });

  describe('deling etter innlogging', () => {
    it('åpner delingsdialogen igjen og fjerner merket fra URL-en når brukeren kommer tilbake fra innloggingen', async () => {
      rememberedFilter.start.mockResolvedValue(true);

      await createWithParams({ shareLogin: '1' });

      expect(rememberedFilter.start).toHaveBeenCalledWith(true);
      expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { shareLogin: null }, replaceUrl: true }));
      expect(fixture.componentInstance.showShareFilterModal()).toBe(true);
    });

    it('åpner dialogen uten å vente på kartet, som kanskje er skjult bak listen', async () => {
      rememberedFilter.start.mockImplementation(async () => {
        TestBed.inject(MapViewService).requestFit([1, 2, 3, 4]);
        return true;
      });

      await createWithParams({ shareLogin: '1' });

      expect(fixture.componentInstance.showShareFilterModal()).toBe(true);
      expect(TestBed.inject(MapViewService).intendedExtent()).toEqual([1, 2, 3, 4]);
    });

    it('legger filteret tilbake uten dialog når brukeren kom tilbake utlogget', async () => {
      rememberedFilter.start.mockResolvedValue(true);
      session = null;

      await createWithParams({ shareLogin: '1' });

      expect(rememberedFilter.start).toHaveBeenCalledWith(true);
      expect(fixture.componentInstance.showShareFilterModal()).toBe(false);
    });

    it('åpner ikke dialogen når det ikke fantes noe filter å hente fram', async () => {
      await createWithParams({ shareLogin: '1' });

      expect(fixture.componentInstance.showShareFilterModal()).toBe(false);
    });
  });

  describe('filterpanelet', () => {
    it('melder fra når filterpanelet åpnes og lukkes', async () => {
      await create(null);
      const state = vi.spyOn(TestBed.inject(MapPanelStateService), 'setOpen');
      fixture.componentInstance.toggleFilter();
      TestBed.tick();
      expect(state).toHaveBeenCalledWith('filter', true);
      fixture.componentInstance.toggleFilter();
      TestBed.tick();
      expect(state).toHaveBeenLastCalledWith('filter', false);
    });

    it('lukker filterpanelet og viser kartet når tegningen starter', async () => {
      await create(null);
      const component = fixture.componentInstance;
      component.isFilterOpen.set(true);
      component.activeTab.set(1);

      TestBed.inject(CustomAreaDrawingService).start();
      TestBed.tick();

      expect(component.isFilterOpen()).toBe(false);
      expect(component.activeTab()).toBe(0);
    });

    it('bruker panelhøyden under draing og lar CSS styre hvileposisjonene', async () => {
      await create(null);
      const component = fixture.componentInstance;
      const sheet: HTMLElement = fixture.nativeElement.querySelector('.sidebar');
      const handle: HTMLElement = fixture.nativeElement.querySelector('.sheet-handle');
      Object.defineProperty(sheet, 'offsetHeight', { configurable: true, value: 616 });
      handle.setPointerCapture = vi.fn();
      handle.releasePointerCapture = vi.fn();

      expect(sheet.style.transform).toBe('');
      expect(sheet.classList.contains('open')).toBe(false);

      handle.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, clientY: 600 }));
      TestBed.tick();
      expect(sheet.style.transform).toBe('translateY(560px)');
      handle.dispatchEvent(new MouseEvent('pointerup', { bubbles: true, clientY: 600 }));
      TestBed.tick();
      expect(sheet.style.transform).toBe('');
      expect(sheet.classList.contains('open')).toBe(true);

      component.isFilterOpen.set(false);
      Object.defineProperty(sheet, 'offsetHeight', { configurable: true, value: 516 });
      TestBed.tick();
      expect(sheet.classList.contains('open')).toBe(false);

      handle.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, clientY: 500 }));
      handle.dispatchEvent(new MouseEvent('pointermove', { bubbles: true, clientY: 450 }));
      TestBed.tick();
      expect(sheet.style.transform).toBe('translateY(410px)');
      handle.dispatchEvent(new MouseEvent('pointerup', { bubbles: true, clientY: 450 }));
      TestBed.tick();
      expect(sheet.style.transform).toBe('');
      expect(sheet.classList.contains('open')).toBe(false);
    });
  });

  it('gjør ingenting uten parameter', async () => {
    await create(null);

    expect(savedFilterService.getShared).not.toHaveBeenCalled();
    expect(filterLinkService.apply).not.toHaveBeenCalled();
    expect(router.navigate).not.toHaveBeenCalled();
  });

  /** The link is cleared from the URL after the render in which the map reacts to the new filter. */
  async function render(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
  }

  it('applies a filter link without login and then clears it from the URL', async () => {
    session = null;

    await createWithParams({ filter: '{"taxonIds":[26016]}', extent: '1,2,3,4' });
    await render();

    expect(filterLinkService.apply).toHaveBeenCalledWith('{"taxonIds":[26016]}', '1,2,3,4');
    expect(authService.login).not.toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { filter: null, extent: null, observationId: null }, queryParamsHandling: 'merge', replaceUrl: true }),
    );
  });

  it("opens the link's observation after the filter is applied, since the map closes the details on a filter change", async () => {
    await createWithParams({ filter: '{"taxonIds":[26016]}', observationId: '7' });
    await render();

    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { filter: null, extent: null, observationId: '7' } }));
  });

  it('opens an old ?filter=<id> link as a saved filter, not as JSON', async () => {
    await createWithParams({ filter: '0193f4d2-8c1a-7c3e-9b2a-4f5e6d7c8b9a' });

    expect(filterLinkService.apply).not.toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { filter: null, savedFilter: '0193f4d2-8c1a-7c3e-9b2a-4f5e6d7c8b9a' }, replaceUrl: true }),
    );
  });

  it('starts reporting filter usage', async () => {
    await create(null);

    expect(filterUsage.start).toHaveBeenCalledOnce();
  });
});
