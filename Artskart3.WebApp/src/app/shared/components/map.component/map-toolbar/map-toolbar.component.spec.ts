import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideTranslateService } from '@ngx-translate/core';

import { MapToolbarComponent } from './map-toolbar.component';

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

  describe('closing the menus', () => {
    const MAP_TYPES = '#map-types-heading';
    const LAYERS = '#map-layers-heading';
    const SETTINGS = '.clustering-setting';
    const LEGEND = '.map-legend-dropdown';
    const isShown = (selector: string) => fixture.nativeElement.querySelector(selector) !== null;
    const useMobileWidth = (mobile: boolean) => vi.stubGlobal('matchMedia', () => ({ matches: mobile }));

    const open = (...icons: string[]) => {
      fixture = TestBed.createComponent(MapToolbarComponent);
      fixture.detectChanges();
      for (const icon of icons) {
        (fixture.nativeElement.querySelector(`adb-icon-button:has(adb-icon[name="${icon}"])`) as HTMLElement).click();
      }
      fixture.detectChanges();
    };

    const clickOutside = (init: MouseEventInit = {}) => {
      document.body.dispatchEvent(new MouseEvent('click', { bubbles: true, ...init }));
      fixture.detectChanges();
    };

    it('closes the open menu and the legend on a click outside the toolbar on mobile', () => {
      useMobileWidth(true);
      open('list', 'layers');
      expect(isShown(LAYERS)).toBe(true);
      expect(isShown(LEGEND)).toBe(true);

      clickOutside();

      expect(isShown(LAYERS)).toBe(false);
      expect(isShown(LEGEND)).toBe(false);
    });

    it.each([
      ['map', MAP_TYPES],
      ['layers', LAYERS],
      ['tune', SETTINGS],
    ])('closes the %s menu but not the legend on a click outside the toolbar on desktop', (icon, selector) => {
      useMobileWidth(false);
      open('list', icon);
      expect(isShown(selector)).toBe(true);

      clickOutside();

      expect(isShown(selector)).toBe(false);
      expect(isShown(LEGEND)).toBe(true);
    });

    it('keeps the menu open on a click inside it', () => {
      useMobileWidth(true);
      open('list', 'layers');

      fixture.nativeElement.querySelector(LAYERS).dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 1 }));
      fixture.detectChanges();

      expect(isShown(LAYERS)).toBe(true);
      expect(isShown(LEGEND)).toBe(true);
    });

    it('ignores a click that ends a drag, but not a click from the keyboard', () => {
      useMobileWidth(true);
      open('list', 'layers');
      document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, clientX: 100, clientY: 100 }));

      clickOutside({ detail: 1, clientX: 160, clientY: 100 });
      expect(isShown(LAYERS)).toBe(true);
      expect(isShown(LEGEND)).toBe(true);

      clickOutside({ detail: 0 });
      expect(isShown(LAYERS)).toBe(false);
      expect(isShown(LEGEND)).toBe(false);
    });

    it('closes the menus when the toolbar is hidden, and leaves them closed when it is shown again', () => {
      let reportSize: (width: number) => void = () => undefined;
      vi.stubGlobal(
        'ResizeObserver',
        class {
          constructor(callback: ResizeObserverCallback) {
            reportSize = (width) => callback([{ contentRect: { width } } as ResizeObserverEntry], this as unknown as ResizeObserver);
          }
          observe = () => undefined;
          disconnect = () => undefined;
        },
      );
      open('list', 'layers');

      reportSize(0);
      fixture.detectChanges();
      expect(isShown(LAYERS)).toBe(false);
      expect(isShown(LEGEND)).toBe(false);

      reportSize(400);
      fixture.detectChanges();
      expect(isShown(LAYERS)).toBe(false);
      expect(isShown(LEGEND)).toBe(false);
    });

    it('closes only the menu that Escape is pressed in, and keeps Escape from reaching the page', () => {
      open('list', 'layers');
      const reachedPage = vi.fn();
      document.addEventListener('keydown', reachedPage);
      const pressEscapeIn = (selector: string) => {
        fixture.nativeElement.querySelector(selector).dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
        fixture.detectChanges();
      };

      try {
        pressEscapeIn(LEGEND);
        expect(isShown(LEGEND)).toBe(false);
        expect(isShown(LAYERS)).toBe(true);

        pressEscapeIn(LAYERS);
        expect(isShown(LAYERS)).toBe(false);
        expect(reachedPage).not.toHaveBeenCalled();

        pressEscapeIn('adb-icon-button');
        expect(reachedPage).toHaveBeenCalledTimes(1);
      } finally {
        document.removeEventListener('keydown', reachedPage);
      }
    });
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
