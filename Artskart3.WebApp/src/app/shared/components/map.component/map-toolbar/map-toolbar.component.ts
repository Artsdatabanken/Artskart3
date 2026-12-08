import { Component, CUSTOM_ELEMENTS_SCHEMA, effect, inject, input, model, output, signal } from '@angular/core';
import { TranslateModule } from '@ngx-translate/core';
import { MapLayerService } from '@shared/services/map/map-layer.service';
import { ClusteringLock, MapToolbarMenu, MapToolbarMenuItemChange } from './map-toolbar.constants';
import { MapTypeSelectorComponent } from './map-type-selector/map-type-selector.component';
import { MapLayersComponent } from './map-layers/map-layers.component';
import { MapSettingsComponent } from './map-settings/map-settings.component';
import { MapLegendComponent } from './map-legend/map-legend.component';
import { MapPanelStateService } from '@shared/services/map/map-panel-state.service';

@Component({
  selector: 'app-map-toolbar',
  imports: [TranslateModule, MapTypeSelectorComponent, MapLayersComponent, MapSettingsComponent, MapLegendComponent],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './map-toolbar.component.html',
  styleUrl: './map-toolbar.component.css',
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

  private readonly panelState = inject(MapPanelStateService);
  private readonly closeMenus = effect(() => {
    if (this.panelState.closeMapMenus()) {
      this.openMenu.set(null);
      this.legendOpen.set(false);
    }
  });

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
}
