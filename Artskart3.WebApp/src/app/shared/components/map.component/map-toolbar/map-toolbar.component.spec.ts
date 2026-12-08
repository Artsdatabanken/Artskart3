import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideTranslateService } from '@ngx-translate/core';

import { MapToolbarComponent } from './map-toolbar.component';
import { MapPanelStateService } from '@shared/services/map/map-panel-state.service';

describe('MapToolbarComponent', () => {
  let component: MapToolbarComponent;
  let fixture: ComponentFixture<MapToolbarComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MapToolbarComponent],
      schemas: [CUSTOM_ELEMENTS_SCHEMA],
      providers: [provideTranslateService(), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  afterEach(() => vi.unstubAllGlobals());

  it('should create', () => {
    fixture = TestBed.createComponent(MapToolbarComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    expect(component).toBeTruthy();
  });

  it('holds the legend open while the other menus are toggled', () => {
    fixture = TestBed.createComponent(MapToolbarComponent);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const buttonFor = (label: string) => element.querySelector(`adb-icon-button[aria-label="${label}"]`)!;
    const legendOpen = () => element.querySelector('.map-legend-dropdown') !== null;

    buttonFor('mapToolbar.legendHeading').dispatchEvent(new Event('click'));
    fixture.detectChanges();
    buttonFor('mapToolbar.layersAriaLabel').dispatchEvent(new Event('click'));
    fixture.detectChanges();
    expect(element.querySelector('adb-checkbox, .map-layers-empty')).not.toBeNull();
    expect(legendOpen()).toBe(true);

    buttonFor('mapToolbar.settingsAriaLabel').dispatchEvent(new Event('click'));
    fixture.detectChanges();
    expect(legendOpen()).toBe(true);

    buttonFor('mapToolbar.legendHeading').dispatchEvent(new Event('click'));
    fixture.detectChanges();
    expect(legendOpen()).toBe(false);
  });

  it.each([
    ['map', '#map-types-heading', 'filter'],
    ['layers', '#map-layers-heading', 'feedback'],
    ['tune', '.clustering-setting', 'navigation'],
    ['layers', '#map-layers-heading', 'observation'],
  ] as const)('closes the %s menu (%s) and legend when %s opens on mobile', (icon, selector, panel) => {
    vi.stubGlobal('matchMedia', () => ({ matches: true, addEventListener: vi.fn(), removeEventListener: vi.fn() }));
    fixture = TestBed.createComponent(MapToolbarComponent);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const buttonFor = (name: string) => element.querySelector<HTMLElement>(`adb-icon-button:has(adb-icon[name="${name}"])`)!;
    buttonFor('list').click();
    buttonFor(icon).click();
    fixture.detectChanges();
    expect(element.querySelector(selector)).not.toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).not.toBeNull();

    const panels = TestBed.inject(MapPanelStateService);
    panels.setOpen(panel, true);
    fixture.detectChanges();
    expect(element.querySelector(selector)).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();

    panels.setOpen(panel, false);
    fixture.detectChanges();
    expect(element.querySelector(selector)).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();
    buttonFor(icon).click();
    buttonFor('list').click();
    fixture.detectChanges();
    expect(element.querySelector(selector)).not.toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).not.toBeNull();
  });

  it('keeps menus open on desktop until a panel is open at mobile width', () => {
    let change: ((event: { matches: boolean }) => void) | undefined;
    vi.stubGlobal('matchMedia', () => ({
      matches: false,
      addEventListener: (_: string, listener: (event: { matches: boolean }) => void) => (change = listener),
      removeEventListener: vi.fn(),
    }));
    fixture = TestBed.createComponent(MapToolbarComponent);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    element.querySelector<HTMLElement>('adb-icon-button[aria-label="mapToolbar.layersAriaLabel"]')!.click();
    element.querySelector<HTMLElement>('adb-icon-button[aria-label="mapToolbar.legendHeading"]')!.click();
    fixture.detectChanges();
    const panels = TestBed.inject(MapPanelStateService);
    panels.setOpen('feedback', true);
    fixture.detectChanges();
    expect(element.querySelector('#map-layers-heading')).not.toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).not.toBeNull();
    change!({ matches: true });
    fixture.detectChanges();
    expect(element.querySelector('#map-layers-heading')).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();
    panels.setOpen('filter', true);
    panels.setOpen('feedback', false);
    fixture.detectChanges();
    expect(panels.closeMapMenus()).toBe(true);
    panels.setOpen('filter', false);
    fixture.detectChanges();
    expect(element.querySelector('#map-layers-heading')).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();
  });

  it('gives each toolbar button a tooltip', () => {
    fixture = TestBed.createComponent(MapToolbarComponent);
    fixture.detectChanges();
    const tooltips = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('.map-control-tooltip-anchor > .map-control-tooltip'));
    expect(tooltips.map((tooltip) => tooltip.textContent?.trim())).toEqual([
      'mapToolbar.mapTypeTooltip',
      'mapToolbar.layersTooltip',
      'mapToolbar.settingsTooltip',
      'mapToolbar.legendTooltip',
    ]);
    expect(tooltips[3].classList.contains('map-control-tooltip--right')).toBe(true);
  });
});
