import {
  afterNextRender,
  Component,
  CUSTOM_ELEMENTS_SCHEMA,
  DestroyRef,
  ElementRef,
  inject,
  input,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { TranslateModule } from '@ngx-translate/core';
import { MapLayerService } from '@shared/services/map/map-layer.service';
import { ClusteringLock, MapToolbarMenu, MapToolbarMenuItemChange } from './map-toolbar.constants';
import { MapTypeSelectorComponent } from './map-type-selector/map-type-selector.component';
import { MapLayersComponent } from './map-layers/map-layers.component';
import { MapSettingsComponent } from './map-settings/map-settings.component';
import { MapLegendComponent } from './map-legend/map-legend.component';

const DRAG_TOLERANCE_PX = 5;

@Component({
  selector: 'app-map-toolbar',
  imports: [TranslateModule, MapTypeSelectorComponent, MapLayersComponent, MapSettingsComponent, MapLegendComponent],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './map-toolbar.component.html',
  styleUrl: './map-toolbar.component.css',
  host: {
    '(document:pointerdown)': 'rememberPointerDown($event)',
    '(document:click)': 'closeMenusOnOutsideClick($event)',
    '(keydown.escape)': 'closeMenuOnEscape($event)',
  },
})
export class MapToolbarComponent {
  readonly iconClick = output<string>();
  readonly mapToolbarMenuItemChange = output<MapToolbarMenuItemChange>();
  readonly clusteringEnabled = model(true);
  readonly clusteringLock = input<ClusteringLock | null>(null);
  readonly geolocationActive = input(false);
  readonly legendHidden = input(false);

  protected readonly openMenu = signal<MapToolbarMenu | null>(null);
  protected readonly legendOpen = signal(false);
  protected readonly activeLayers = inject(MapLayerService).activeLayers;

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly container = viewChild.required<ElementRef<HTMLElement>>('container');
  private pointerDownAt: { x: number; y: number } | null = null;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const view = this.host.nativeElement.ownerDocument.defaultView;
      if (!view?.ResizeObserver) return;
      // styles.css hides the toolbar on mobile while a panel covers the map
      const observer = new view.ResizeObserver(([entry]) => {
        if (entry.contentRect.width === 0) this.closeMenus();
      });
      observer.observe(this.container().nativeElement);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  protected rememberPointerDown(event: PointerEvent): void {
    this.pointerDownAt = { x: event.clientX, y: event.clientY };
  }

  protected closeMenusOnOutsideClick(event: MouseEvent): void {
    if (event.composedPath().includes(this.host.nativeElement) || this.endsDrag(event)) return;
    this.openMenu.set(null);
    const view = this.host.nativeElement.ownerDocument.defaultView;
    if (view?.matchMedia?.('(max-width: 768px)').matches) this.legendOpen.set(false);
  }

  protected closeMenuOnEscape(event: Event): void {
    const control = event
      .composedPath()
      .find((target): target is HTMLElement => target instanceof HTMLElement && target.matches('.map-toolbar-menu-container'));
    if (!control) return;
    const inLegend = control.closest('app-map-legend') !== null;
    if (inLegend ? !this.legendOpen() : this.openMenu() === null) return;
    if (inLegend) this.legendOpen.set(false);
    else this.openMenu.set(null);
    event.stopPropagation();
    // Focus may have been inside the menu that just closed
    control.querySelector('adb-icon-button')?.shadowRoot?.querySelector('button')?.focus();
  }

  onButtonClick(iconName: string): void {
    this.iconClick.emit(iconName);
  }

  onMapTypeSelected(layerId: string): void {
    this.iconClick.emit(`map-type:${layerId}`);
  }

  onMapTypesOpenChange(isOpen: boolean): void {
    this.setMenuState('mapTypes', isOpen);
  }

  onMapLayersOpenChange(isOpen: boolean): void {
    this.setMenuState('mapLayers', isOpen);
  }

  onMapSettingsOpenChange(isOpen: boolean): void {
    this.setMenuState('mapSettings', isOpen);
  }

  onMapToolbarMenuItemChange(event: MapToolbarMenuItemChange): void {
    this.mapToolbarMenuItemChange.emit(event);
  }

  private setMenuState(menu: MapToolbarMenu, isOpen: boolean): void {
    this.openMenu.set(isOpen ? menu : null);
  }

  private closeMenus(): void {
    this.openMenu.set(null);
    this.legendOpen.set(false);
  }

  // A mouse drag on the map still ends in a click; keyboard clicks (detail 0) have no pointer position
  private endsDrag(event: MouseEvent): boolean {
    const start = this.pointerDownAt;
    return event.detail > 0 && start !== null && Math.hypot(event.clientX - start.x, event.clientY - start.y) > DRAG_TOLERANCE_PX;
  }
}
