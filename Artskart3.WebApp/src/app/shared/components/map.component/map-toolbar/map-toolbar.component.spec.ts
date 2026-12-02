import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { provideTranslateService } from '@ngx-translate/core';

import { MapToolbarComponent } from './map-toolbar.component';

describe('MapToolbarComponent', () => {
  let component: MapToolbarComponent;
  let fixture: ComponentFixture<MapToolbarComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MapToolbarComponent],
      schemas: [CUSTOM_ELEMENTS_SCHEMA],
      providers: [provideTranslateService()],
    }).compileComponents();
  });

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
    ['map', '#map-types-heading'],
    ['layers', '#map-layers-heading'],
    ['tune', '.clustering-setting'],
  ])('closes the %s menu and legend when the mobile filter opens', (icon, selector) => {
    fixture = TestBed.createComponent(MapToolbarComponent);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const buttonFor = (name: string) => element.querySelector(`adb-icon-button:has(adb-icon[name="${name}"])`)!;

    buttonFor('list').dispatchEvent(new Event('click'));
    buttonFor(icon).dispatchEvent(new Event('click'));
    fixture.detectChanges();
    expect(element.querySelector(selector)).not.toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).not.toBeNull();

    fixture.componentRef.setInput('mobileFilterOpen', true);
    fixture.detectChanges();
    expect(element.querySelector(selector)).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();

    fixture.componentRef.setInput('mobileFilterOpen', false);
    fixture.detectChanges();
    expect(element.querySelector(selector)).toBeNull();
    expect(element.querySelector('.map-legend-dropdown')).toBeNull();

    buttonFor(icon).dispatchEvent(new Event('click'));
    fixture.detectChanges();
    expect(element.querySelector(selector)).not.toBeNull();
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
