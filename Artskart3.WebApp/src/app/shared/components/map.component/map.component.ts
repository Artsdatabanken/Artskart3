import {
  createMap,
  MapEvents,
  MapEventPayload,
  NbicMapComponent,
  nbicMapPresets,
  type LayerDef,
} from '@artsdatabanken/nbic-map-component';
import type { Style } from 'ol/style';
import type { FeatureLike } from 'ol/Feature';
import {
  AfterViewInit,
  Component,
  DestroyRef,
  ElementRef,
  output,
  ViewChild,
  OnDestroy,
  inject,
  computed,
  effect,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { LoggingService } from '@shared/logging.service';
import { Observable, Subject, EMPTY, merge, concat as rxConcat, defer, forkJoin, of } from 'rxjs';
import { catchError, debounceTime, map as rxMap, finalize, switchMap, takeUntil, tap } from 'rxjs/operators';
import { AreasService, LocationPoint, LocationSearchFilter } from '@core/services/areas/areas.service';
import { LocationCountResult } from '@shared/types/api.types';
import { AreaMarkerDto } from '@shared/types/api.types'
import { AreaTypeId } from '@shared/models/area/area-marker.model';
import { MapLayerDto } from '@shared/types/api.types';
import { ZoomConfig } from '@shared/helpers/zoom/zoom-config';
import { registrationStatusFromTags } from '@shared/helpers/registration-status/registration-status';
import { AbbreviateNumberHelper } from '@shared/helpers/number/abbreviate-number.helper';
import { LanguageService } from '@shared/services/languages/language.service';
import { MAP_CONFIG } from '@shared/config/map.config';
import { CommonModule } from '@angular/common';
import { SharedMapService } from '../../services/shared-map.service';
import { MapToolbarComponent } from './map-toolbar/map-toolbar.component';
import type { AutocompleteSearch } from '../autocomplete/autocomplete-option.directive';
import { Feature } from 'ol';
import type OlMap from 'ol/Map';
import type { Pixel } from 'ol/pixel';
import type { Coordinate } from 'ol/coordinate';
import Point from 'ol/geom/Point';
import DragRotate from 'ol/interaction/DragRotate';
import PinchRotate from 'ol/interaction/PinchRotate';
import WKT from 'ol/format/WKT';
import { getTransform, transform } from 'ol/proj';
import { unByKey } from 'ol/Observable';
import type { EventsKey } from 'ol/events';
import { ApiZoomLevel, LocationFeatureProperties, PointerClickFeature } from './map.types';
import {
  annotationFilterToChangedByAnnotation,
  annotationFilterToHiddenObservations,
  FilterStateService,
  imageFilterToWithImages,
  sensitiveFilterToSensitive,
} from '../../services/filter-state/filter-state.service';
import { AreaService } from '../../services/area/area.service';
import { ArtskartZoomControl, ZoomControlLabels } from './controls/zoom.control';
import { ArtskartFullscreenControl, FullscreenControlLabels } from './controls/fullscreen.control';
import { createGeolocationControl, GeolocationControlLabels, GeolocationMapControl } from './controls/geolocation.control';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ActiveObservationPoint, ObservationPanelComponent } from '../observation-panel/observation-panel.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';
import { CadastralUnitDto, ObservationSummaryRowDto, RestrictedAreaOutlineDto } from '@shared/types/api.types';
import { SearchFilterService } from '@shared/services/search-filter/search-filter.service';
import { ObservationRequestState, ObservationSelection } from '../observation-list.component/observation-list.model';
import { MapViewService } from '@shared/services/map-view/map-view.service';
import { CadastralUnitService } from '@shared/services/cadastral-unit/cadastral-unit.service';
import { CustomAreaDrawingService } from '@shared/services/custom-area-drawing/custom-area-drawing.service';
import { CustomAreaDraw } from './custom-area-draw';
import { ClusteringLock, MapToolbarMenuItemChange } from './map-toolbar/map-toolbar.constants';
import TileLayer from 'ol/layer/Tile';
import type { LoadFunction } from 'ol/Tile';
import { loadTileWithTimeout } from './tile-load-timeout';
import Layer from 'ol/layer/Layer';
import type WebGLVectorLayer from 'ol/layer/WebGLVector';
import VectorSource from 'ol/source/Vector';
import Cluster from 'ol/source/Cluster';
import TileWMS from 'ol/source/TileWMS';
import ImageLayer from 'ol/layer/Image';
import ImageWMS from 'ol/source/ImageWMS';
import WMTS from 'ol/source/WMTS';
import XYZ from 'ol/source/XYZ';
import WMTSTileGrid from 'ol/tilegrid/WMTS';
import TileGrid from 'ol/tilegrid/TileGrid';
import { createForProjection } from 'ol/tilegrid';
import { getTopLeft, getWidth } from 'ol/extent';
import type ImageWrapper from 'ol/Image';
import { PlaceSearchComponent } from './place-search/place-search.component';
import type { PlaceSearchResult } from '@artsdatabanken/nbic-map-component';
import { MapLayerService } from '@shared/services/map/map-layer.service';
import {
  UNCLUSTERED_LOCATION_RADIUS,
  UNCLUSTERED_POLYGON_MARKER_REACH,
  MapFeatureStyles,
  MapFeatureState,
  hasPolygonMarker,
  isSensitivePolygon,
  popOuts,
  registrationStatusOf,
} from './map-feature-styles';
import { MAP_CONSTANTS } from '@core/constants/map-constants';

const npolarUtm33Resolutions = (levels: number): number[] =>
  Array.from({ length: levels }, (_, z) => MAP_CONSTANTS.NPOLAR_UTM33_LEVEL0_RESOLUTION / 2 ** z);

@Component({
  selector: 'app-map',
  imports: [CommonModule, MapToolbarComponent, PlaceSearchComponent, ObservationPanelComponent, LoadingIndicatorComponent, TranslateModule],
  templateUrl: './map.component.html',
  styleUrl: './map.component.css',
})
export class MapComponent implements AfterViewInit, OnDestroy {
  @ViewChild('mapEl', { static: false }) mapEl!: ElementRef<HTMLDivElement>;
  private readonly mapControls = viewChild.required<ElementRef<HTMLDivElement>>('mapControls');
  readonly mapReadyAction = output<boolean>();
  readonly detailsOpened = output<void>();
  readonly observationPanel = viewChild(ObservationPanelComponent);
  private activeObservationPoint: ActiveObservationPoint | null = null;
  private observationFilterInitialized = false;
  readonly searchPlaces: AutocompleteSearch<PlaceSearchResult> = (term) =>
    new Observable((subscriber) => {
      const controller = new AbortController();
      this.map.searchPlaces(term, { signal: controller.signal }).then(
        (places) => {
          subscriber.next(places);
          subscriber.complete();
        },
        (error) => subscriber.error(error),
      );
      return () => controller.abort();
    });

  goToPlace(place: PlaceSearchResult): void {
    const { lon, lat } = place.coordinates;
    const center = this.map.transformCoordsFrom([lon, lat], 'EPSG:4326', MAP_CONFIG.projection);
    this.map.setCenter(center);
    this.map.setZoom(place.zoomLevel);
  }

  private readonly mapOverlayLayers = new Map<number, TileLayer<TileWMS> | ImageLayer<ImageWMS>>();
  private readonly mapOverlayLoadKeys: EventsKey[] = [];
  private readonly mapOverlayRefreshTimers = new Map<number, ReturnType<typeof setTimeout>>();
  private readonly mapLayerService = inject(MapLayerService);
  private readonly restoreActiveLayersEffect = effect(() => {
    const activeLayers = this.mapLayerService.activeLayers();
    if (this.mapReady) this.restoreActiveLayers(activeLayers);
  });
  private featureStyles?: MapFeatureStyles;
  private hoveredLocationIds = new Set<number>();
  private hoveredAreaKey: string | null = null;
  private readonly loadTile = loadTileWithTimeout(MAP_CONFIG.tileLoadTimeoutMs);

  public map!: NbicMapComponent;
  private zoomControl?: ArtskartZoomControl;
  private fullscreenControl?: ArtskartFullscreenControl;
  private geolocationControl?: GeolocationMapControl;

  // Geometri-cache: persistent for hele sesjonen, tømmes aldri ved filterendring
  private geometryCacheByApiZoom = new Map<number, AreaMarkerDto[]>();
  // Antall-cache: nøkkel = `${zoomLevel}_${selectionKey}_${attrHash}` slik at hver
  // kombinasjon av områdevalg og attributtfiltre beholder sin ETag
  private countsCache = new Map<
    string,
    {
      counts: Map<string, number>;
      etag: string | null;
    }
  >();
  private readonly boundaryOverlayFeatureCache = new WeakMap<AreaMarkerDto, unknown[]>();
  private mapReady = false;
  private lastValidExtent: [number, number, number, number] | null = null;
  private selectedAreaOverlay?: string;
  private mapVisible = true;
  private visibilityObserver?: ResizeObserver;
  private initializationTimer?: ReturnType<typeof setTimeout>;

  private readonly pendingAreaDataRequests = signal(0);
  protected readonly geolocationActive = signal(false);
  readonly isLoadingAreaData = computed(() => this.pendingAreaDataRequests() > 0);

  private fetchGeneration = 0;

  private destroy$ = new Subject<void>();
  private cameraChanged$ = new Subject<void>();
  private fetchCounts$ = new Subject<{
    requests: { dataZoomLevel: number; apiZoomLevel: number; visible: boolean }[];
    extent: [number, number, number, number];
  }>();
  private locationClick$ = new Subject<ObservationSelection>();
  private readonly observationDismiss$ = new Subject<void>();
  private selectionGeneration = 0;
  private locationCountFetch$ = new Subject<LocationSearchFilter>();

  private readonly areasService = inject(AreasService);
  private readonly sharedMapService = inject(SharedMapService);
  private readonly observationService = inject(ObservationService);
  private readonly logger = inject(LoggingService);
  private readonly filterState = inject(FilterStateService);
  private readonly areaService = inject(AreaService);
  private readonly translate = inject(TranslateService);
  private readonly languageService = inject(LanguageService);
  private readonly searchFilterService = inject(SearchFilterService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly mapView = inject(MapViewService);
  private readonly cadastralUnitService = inject(CadastralUnitService);
  private readonly customAreaDrawing = inject(CustomAreaDrawingService);
  private customAreaDraw?: CustomAreaDraw;

  private readonly _onCustomAreaDrawingCommand = this.customAreaDrawing.commands
    .pipe(takeUntilDestroyed())
    .subscribe((command) => {
      if (this.customAreaDraw) this.customAreaDraw.run(command);
      else this.customAreaDrawing.stopped();
    });

  private readonly _onCustomAreaChange = effect(() => {
    const rejected = this.customAreaDrawing.rejected();
    const wkt = rejected?.wkt ?? this.filterState.customAreaWkt();
    untracked(() => this.customAreaDraw?.show(wkt, rejected !== null));
  });

  private readonly selectedCadastralUnits = rxResource({
    params: () => this.filterState.selectedCadastralUnitIds(),
    stream: ({ params: ids }) =>
      ids.length ? forkJoin(ids.map((id) => this.cadastralUnitService.get(id).pipe(catchError(() => of(null))))) : of([]),
  });

  /**
   * Holder på forrige omriss mens ressursen laster etter en endring, så de ikke blinker bort.
   */
  private readonly cadastralUnitOutlines = linkedSignal<(CadastralUnitDto | null)[] | undefined, CadastralUnitDto[]>({
    source: this.selectedCadastralUnits.value,
    computation: (units, previous) => (units ? units.filter((unit) => unit != null) : (previous?.value ?? [])),
  });

  private readonly selectedRestrictedAreas = rxResource({
    params: () => this.filterState.selectedRestrictedAreaIds(),
    stream: ({ params: fids }) =>
      fids.length ? forkJoin(fids.map((fid) => this.areaService.getRestrictedAreaOutline(fid).pipe(catchError(() => of(null))))) : of([]),
  });

  private readonly restrictedAreaOutlines = linkedSignal<(RestrictedAreaOutlineDto | null)[] | undefined, RestrictedAreaOutlineDto[]>({
    source: this.selectedRestrictedAreas.value,
    computation: (outlines, previous) => (outlines ? outlines.filter((outline) => outline != null) : (previous?.value ?? [])),
  });

  private readonly cadastralUnitFeatures = computed(() => this.areasService.buildCadastralUnitOverlayFeatures(this.cadastralUnitOutlines()));
  private readonly restrictedAreaFeatures = computed(() =>
    this.areasService.buildRestrictedAreaOverlayFeatures(this.restrictedAreaOutlines()),
  );

  private readonly _onOutlinesLoaded = effect(() => {
    this.cadastralUnitFeatures();
    this.restrictedAreaFeatures();
    untracked(() => this.updateSelectedAreaOverlays());
  });

  /**
   * Observasjonsattributtfiltre som påvirker antall per område.
   */
  private readonly attributeFilter = computed(
    () => {
      const coordinatePrecisionFrom = this.filterState.coordinatePrecisionFrom();
      const coordinatePrecisionTo = this.filterState.coordinatePrecisionTo();
      const periodFrom = this.filterState.periodFrom();
      const periodTo = this.filterState.periodTo();
      const datasetOrgIds = this.filterState.selectedDatasetIds();
      const projectOrgIds = this.filterState.selectedProjectIds();
      const catalogObservationIds = this.filterState.catalogObservationIds();
      const cadastralUnitIds = this.filterState.selectedCadastralUnitIds();
      const restrictedAreaIds = this.filterState.selectedRestrictedAreaIds();
      const historicalAreaIds = this.filterState.selectedHistoricalAreaIds();
      const withImages = imageFilterToWithImages(this.filterState.imageFilter());
      const changedByAnnotation = annotationFilterToChangedByAnnotation(this.filterState.annotationFilter());
      const hiddenObservations = annotationFilterToHiddenObservations(this.filterState.annotationFilter());
      const sensitive = sensitiveFilterToSensitive(this.filterState.sensitiveFilter());
      const periodMonths = this.filterState.selectedMonths();

      return {
        categoryIds: this.filterState.selectedCategoryIds().length ? this.filterState.selectedCategoryIds() : undefined,
        organizationIds: this.filterState.selectedInstitutionIds().length ? this.filterState.selectedInstitutionIds() : undefined,
        behaviorIds: this.filterState.selectedBehaviorIds().length ? this.filterState.selectedBehaviorIds() : undefined,
        basisOfRecordIds: this.filterState.selectedBasisOfRecordIds().length ? this.filterState.selectedBasisOfRecordIds() : undefined,
        registrationStatusId: this.filterState.selectedRegistrationStatusId() ?? undefined,
        taxonGroupIds: this.filterState.selectedTaxonGroupIds().length ? this.filterState.selectedTaxonGroupIds() : undefined,
        taxonIds: this.filterState.selectedTaxonIds().length ? this.filterState.selectedTaxonIds() : undefined,
        includeDescendantTaxa: this.filterState.excludesDescendantTaxa() ? false : undefined,
        coordinatePrecisionFrom,
        coordinatePrecisionTo,
        periodFrom,
        periodTo,
        datasetOrgIds: datasetOrgIds.length ? datasetOrgIds : undefined,
        projectOrgIds: projectOrgIds.length ? projectOrgIds : undefined,
        observationIds: catalogObservationIds.length ? catalogObservationIds : undefined,
        // Ikke et attributt, men matrikkelenheter er ikke forhåndstalt, så antallene må hentes fra API-et.
        cadastralUnitIds: cadastralUnitIds.length ? cadastralUnitIds : undefined,
        // Not pre-counted per county or municipality either.
        restrictedAreaIds: restrictedAreaIds.length ? restrictedAreaIds : undefined,
        historicalAreaIds: historicalAreaIds.length ? historicalAreaIds : undefined,
        // Same for the custom area.
        customAreaWkt: this.filterState.customAreaWkt() ?? undefined,
        withImages,
        changedByAnnotation,
        hiddenObservations,
        sensitive,
        periodMonths: periodMonths.length ? periodMonths : undefined,
      };
    },
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  /**
   * Komplett filter inkludert områdevalg.
   */
  private readonly locationFilter = computed<LocationSearchFilter>(
    () => {
      const { countyIds, municipalityIds } = this.areaService.resolvedAreaFilter();
      const attr = this.attributeFilter();
      return {
        ...attr,
        countyIds: countyIds.length ? countyIds : undefined,
        municipalityIds: municipalityIds.length ? municipalityIds : undefined,
        oceanAreaIds: this.filterState.selectedOceanAreaIds().length ? this.filterState.selectedOceanAreaIds() : undefined,
      };
    },
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  private hasActiveAttributeFilters(): boolean {
    return Object.values(this.attributeFilter()).some((v) => v != null && (!Array.isArray(v) || v.length > 0));
  }

  private readonly _onRequestedExtent = effect(() => {
    if (this.mapView.requestedExtent()) {
      untracked(() => this.tryApplyRequestedExtent());
    }
  });

  /**
   * Eneste effekt som reagerer på filterendringer.
   * Leser alle filtersignaler og trigget rebuildAllLayers ved endring.
   */
  private readonly _onFilterChange = effect(() => {
    const filter = this.locationFilter();
    // Untracked for å ungå evig løkke mens tellingen pågår
    untracked(() => {
      if (this.mapReady) {
        this.locationCountPending = true;
        this.locationCountFetch$.next(filter);
        this.rebuildAllLayers();
      }
    });
  });

  public showObservationList = signal(false);
  readonly observationRows = signal<ObservationSummaryRowDto[]>([]);
  readonly observationSelection = signal<ObservationSelection | null>(null);
  readonly observationRequestState = signal<ObservationRequestState>('ready');
  private readonly listedLocationIds = computed(
    () => new Set(this.showObservationList() ? (this.observationSelection()?.locationIds ?? []) : []),
  );
  /** The details marker is only a point, so the outline of the open observation's location stays selected. */
  private readonly selectedPolygonIds = computed(() => {
    const panel = this.observationPanel();
    if (!panel?.detailsOpen()) return this.listedLocationIds();
    const observationId = panel.selectedId();
    // A row with a single observation knows its location before any page or details load.
    const loneRow = observationId === null ? undefined : this.observationRows().find((row) => row.observationId === observationId);
    const locationId = loneRow?.locationId ?? panel.selectedLocationId();
    return new Set(locationId != null ? [locationId] : []);
  });
  /** Bumped when the drawn points or polygons or their visibility change, which no signal tracks. */
  private readonly locationLayersRevision = signal(0);
  /**
   * A sensitive find's point is only the center of its masking square, so the square's own marker can stand in for
   * the details marker, as long as it is drawn and shows the same status.
   */
  private readonly squareMarkerStandsIn = computed(() => {
    this.locationLayersRevision();
    const ids = this.selectedPolygonIds();
    if (ids.size !== 1 || !this.mapReady) return false;
    const [locationId] = ids;
    // Zoomed out, the polygons are kept but hidden.
    if (!this.map.getLayerById(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)?.getVisible()) return false;
    const square = this.vectorSourceOf(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)?.getFeatureById(locationId);
    const point = this.locationPoints().source?.getFeatureById(locationId);
    // Until the details have loaded, the location's status stands in for the find's.
    const detail = this.observationPanel()?.detail();
    const found = !detail || registrationStatusFromTags(detail.tags) === 'found';
    return found && square instanceof Feature && isSensitivePolygon(square) && point instanceof Feature && hasPolygonMarker(point);
  });
  /** While details are open, the details marker shows what is selected, unless the square's own marker stands in for it. */
  private readonly selectedLocationIds = computed(() => {
    if (!this.observationPanel()?.detailsOpen()) return this.listedLocationIds();
    return this.squareMarkerStandsIn() ? this.selectedPolygonIds() : new Set<number>();
  });
  private readonly _redrawSelection = effect(() => {
    this.selectedLocationIds();
    this.selectedPolygonIds();
    untracked(() => this.redrawLocationStyles());
  });
  private readonly _redrawObservationMarker = effect(() => {
    this.squareMarkerStandsIn();
    untracked(() => this.highlightObservation(this.activeObservationPoint));
  });

  private readonly _onObservationFilterChange = effect(() => {
    this.searchFilterService.observationFilter();
    untracked(() => {
      this.closeObservationList(this.observationFilterInitialized);
      this.observationFilterInitialized = true;
    });
  });

  private readonly locationCountResult = signal<LocationCountResult | null>(null);

  private readonly directClusterMode = computed(() => {
    const result = this.locationCountResult();
    return result != null && !result.truncated && result.count <= ZoomConfig.DIRECT_CLUSTER_MAX_LOCATIONS;
  });

  /** Clustering can only be turned off once the filter is known to match at most MAX_LOCATIONS_PER_FETCH locations. */
  protected readonly clusteringLock = computed<ClusteringLock | null>(() => {
    const result = this.locationCountResult();
    if (result == null) return 'unknownCount';
    return result.truncated || result.count > ZoomConfig.MAX_LOCATIONS_PER_FETCH ? 'tooManyLocations' : null;
  });

  protected readonly clusteringEnabled = linkedSignal<ClusteringLock | null, boolean>({
    source: this.clusteringLock,
    computation: (lock, previous) => lock !== null || (previous?.value ?? true),
  });
  private readonly locationsAtAllZooms = computed(() => this.directClusterMode() || !this.clusteringEnabled());

  private webglLocationsLayer?: WebGLVectorLayer<VectorSource<Feature>>;
  private locationsLayerGeneration = 0;

  private readonly _onClusteringChange = effect(() => {
    this.clusteringEnabled();
    untracked(() => void this.replaceLocationsLayer());
  });

  // Clustering can't be toggled on an existing layer, so the layer is replaced and refetched.
  // The WebGL renderer is loaded on demand to keep it out of the initial bundle.
  private async replaceLocationsLayer(): Promise<void> {
    if (!this.mapReady || !this.map) return;
    const generation = ++this.locationsLayerGeneration;
    let webgl: typeof import('ol/layer/WebGLVector') | null = null;
    if (!this.clusteringEnabled()) {
      try {
        webgl = await this.loadWebglLayerModule();
      } catch (error: unknown) {
        this.logger.error('Failed to load the WebGL locations layer:', 'MapComponent', error);
        if (generation === this.locationsLayerGeneration) this.clusteringEnabled.set(true);
        return;
      }
    }
    const styles = this.featureStyles;
    if (generation !== this.locationsLayerGeneration || !this.mapReady || !styles) return;

    this.disposeWebglLocationsLayer();
    this.map.removeLayer(MAP_CONSTANTS.LOCATIONS_LAYER_ID);
    if (webgl) {
      this.webglLocationsLayer = new webgl.default({
        source: new VectorSource<Feature>(),
        style: styles.webglLocationMarker(),
        disableHitDetection: true,
      });
      this.map.adoptLayer(MAP_CONSTANTS.LOCATIONS_LAYER_ID, this.webglLocationsLayer, { zIndex: 100, pickable: false });
    } else {
      this.addClusteredLocationsLayer(styles);
    }
    this.lastLocationsCoverage = null;
    this.redrawLocationStyles();
    this.rebuildAllLayers();
  }

  private locationCountPending = false;

  ngAfterViewInit(): void {
    this.initializationTimer = setTimeout(() => {
      this.initializationTimer = undefined;
      this.initializeMap();
    }, MAP_CONFIG.initDelay);
  }

  private initializeMap(): void {
    try {
      if (this.destroyRef.destroyed || !this.mapEl?.nativeElement) return;

      this.featureStyles = new MapFeatureStyles(getComputedStyle(this.mapEl.nativeElement));
      this.map = createMap(this.mapEl.nativeElement, {
        version: 1,
        id: MAP_CONFIG.mapId,
        projection: MAP_CONFIG.projection,
        center: MAP_CONFIG.center,
        zoom: ZoomConfig.DEFAULT_ZOOM_LEVEL,
        minZoom: MAP_CONFIG.minZoom,
        maxZoom: MAP_CONFIG.maxZoom,
        controls: {
          scaleLine: true,
          fullscreen: false,
          geolocation: true,
          zoom: false,
          attribution: true,
        },
      });

      this.setupBaseMapLayers();
      this.adoptMapControls();
      this.listenForLanguageChanges();
      this.map.on(MapEvents.Ready, () => this.onMapReady());
      this.map.on(MapEvents.PointerClick, (payload) => {
        // Clicks place corners while drawing.
        if (this.customAreaDrawing.isDrawing()) return;
        this.handleLocationClick(payload);
        this.handleAreaMarkerClick(payload.features as PointerClickFeature[] | null);
      });
      this.setupObservationRequests();
    } catch (error: unknown) {
      this.logger.error('Failed to initialize map:', 'MapComponent', error);
    }
  }

  private setupObservationRequests(): void {
    this.locationClick$
      .pipe(
        tap(() => {
          this.observationRows.set([]);
          this.observationRequestState.set('loading');
          this.showObservationList.set(true);
        }),
        switchMap(({ locationIds, filter }) =>
          this.observationService.getObservationSummary(locationIds, filter).pipe(
            takeUntil(this.observationDismiss$),
            catchError((err: unknown) => {
              this.logger.error('Failed to fetch observations for locations', 'MapComponent', err);
              this.observationRequestState.set('error');
              return EMPTY;
            }),
          ),
        ),
        takeUntil(this.destroy$),
      )
      .subscribe((rows) => {
        this.observationRows.set(rows);
        this.observationRequestState.set('ready');
        const [onlyRow] = rows;
        if (rows.length === 1 && onlyRow.count === 1 && onlyRow.observationId) this.observationPanel()?.open(onlyRow.observationId);
      });
  }

  closeObservationList(dismissDetails = true): void {
    if (dismissDetails) this.observationPanel()?.dismiss(true);
    this.observationDismiss$.next();
    this.showObservationList.set(false);
    this.observationSelection.set(null);
    this.observationRows.set([]);
  }

  highlightObservation(point: ActiveObservationPoint | null): void {
    this.activeObservationPoint = point;
    if (!this.mapReady || !this.mapVisible) return;
    const coordinates: [number, number] | null =
      point?.east != null && point.north != null && !this.squareMarkerStandsIn() ? [point.east, point.north] : null;
    this.map.updateGeoJSONLayer(
      MAP_CONSTANTS.OBSERVATION_HIGHLIGHT_ID,
      JSON.stringify({
        type: 'FeatureCollection',
        features: coordinates
          ? [{ type: 'Feature', geometry: { type: 'Point', coordinates }, properties: { registrationStatus: point?.registrationStatus } }]
          : [],
      }),
      { mode: 'replace', dataProjection: 'EPSG:25833' },
    );
  }

  retryObservations(): void {
    const selection = this.observationSelection();
    if (selection) this.locationClick$.next(selection);
  }

  private setupBaseMapLayers(): void {
    if (!this.map) return;
    this.map.adoptLayer('gebco', this.createGebcoLayer(), { base: 'super' });
    this.map.addLayer(this.withKartverketUtm33nTiles(nbicMapPresets.topografiskBaseLayer));
    this.map.addLayer(this.withKartverketUtm33nTiles(nbicMapPresets.topo4graatoneBaseLayer));
    this.map.addLayer(this.withTileLoader(nbicMapPresets.svalbardBaseLayer, this.loadTile));
    this.map.addLayer(this.withTileLoader(nbicMapPresets.janmayenBaseLayer, this.loadTile));
    this.map.adoptLayer(nbicMapPresets.nib.id, this.createNibLayer(), { base: 'regional' });
    this.map.adoptLayer('svalbardbilder', this.createSvalbardImageryLayer(), { base: 'regional' });
    this.map.adoptLayer('janmayenbilder', this.createJanMayenImageryLayer(), { base: 'regional' });
  }

  /**
   * Norge i bilder in UTM 33, so the photos are drawn without reprojection. Built here because the
   * map package applies its Jan Mayen grid to every `default028mm` tile set in EPSG:25833.
   */
  private createNibLayer(): TileLayer {
    const gridExtent = MAP_CONSTANTS.UTM33_TILE_GRID_EXTENT;
    const resolutions = Array.from({ length: MAP_CONSTANTS.NIB_UTM33_LEVELS }, (_, z) => getWidth(gridExtent) / 256 / 2 ** z);
    return new TileLayer({
      visible: false,
      source: new WMTS({
        url: 'https://tilecache.norgeibilder.no/wmts/utm33_euref89',
        layer: 'Nibcache_UTM33_EUREF89_v2',
        matrixSet: 'default028mm',
        format: 'image/jpgpng',
        style: 'default',
        projection: 'EPSG:25833',
        tileGrid: new WMTSTileGrid({
          origin: getTopLeft(gridExtent),
          extent: gridExtent,
          resolutions,
          matrixIds: resolutions.map((_, z) => String(z)),
        }),
        crossOrigin: 'anonymous',
        attributions: 'Kartverket',
        tileLoadFunction: (tile, src) => this.loadTile(tile, this.withNibToken(src)),
      }),
    });
  }

  /** Norsk Polarinstitutt's orthophotos of Svalbard, in UTM 33 on their own tile grid. */
  private createSvalbardImageryLayer(): TileLayer {
    const extent = MAP_CONSTANTS.SVALBARD_IMAGERY_EXTENT;
    const resolutions = npolarUtm33Resolutions(MAP_CONSTANTS.SVALBARD_IMAGERY_LEVELS);
    return new TileLayer({
      visible: false,
      extent,
      source: new WMTS({
        url: 'https://geodata.npolar.no/arcgis/rest/services/Basisdata/NP_Ortofoto_Svalbard_WMTS_25833/MapServer/WMTS',
        layer: 'Basisdata_NP_Ortofoto_Svalbard_WMTS_25833',
        matrixSet: 'default028mm',
        format: 'image/jpgpng',
        style: 'default',
        projection: 'EPSG:25833',
        tileGrid: new WMTSTileGrid({
          origin: MAP_CONSTANTS.SVALBARD_IMAGERY_ORIGIN,
          extent,
          resolutions,
          matrixIds: resolutions.map((_, z) => String(z)),
        }),
        crossOrigin: 'anonymous',
        attributions: 'Norsk Polarinstitutt',
        tileLoadFunction: this.loadTile,
      }),
    });
  }

  /** Norsk Polarinstitutt's satellite images of Jan Mayen, which Artsdatabanken's MapProxy reprojects to UTM 33. */
  private createJanMayenImageryLayer(): TileLayer {
    return new TileLayer({
      visible: false,
      extent: MAP_CONSTANTS.JAN_MAYEN_IMAGERY_EXTENT,
      // TMS, because MapProxy sends cache headers for TMS tiles but not for WMS images
      source: new XYZ({
        url: 'https://mapproxy.test.artsdatabanken.no/tms/1.0.0/janmayen/EPSG25833/{z}/{x}/{-y}.jpeg',
        projection: 'EPSG:25833',
        tileGrid: new TileGrid({
          extent: MAP_CONSTANTS.JAN_MAYEN_IMAGERY_GRID_EXTENT,
          resolutions: npolarUtm33Resolutions(MAP_CONSTANTS.JAN_MAYEN_IMAGERY_LEVELS),
        }),
        crossOrigin: 'anonymous',
        attributions: 'Norsk Polarinstitutt, Copernicus Sentinel data',
        tileLoadFunction: this.loadTile,
      }),
    });
  }

  private withNibToken(src: string): string {
    const token = this.sharedMapService.getNibToken();
    if (!token) return src;
    const separator = src.includes('?') ? '&' : '?';
    return `${src}${separator}token=${encodeURIComponent(token)}`;
  }

  private withTileLoader(layer: LayerDef, tileLoadFunction: LoadFunction): LayerDef {
    if (layer.source.type !== 'wmts') return layer;
    return { ...layer, source: { ...layer.source, options: { ...layer.source.options, tileLoadFunction } } };
  }

  /** GEBCO shaded relief (sea depth and terrain) as the background where the topo map has no data. */
  private createGebcoLayer(): TileLayer {
    return new TileLayer({
      source: new TileWMS({
        url: 'https://wms.geonorge.no/skwms1/wms.gebco_skyggerelieff2',
        params: { LAYERS: 'gebco_skyggerelieff2' },
        projection: 'EPSG:25833',
        tileGrid: createForProjection('EPSG:25833', MAP_CONFIG.backgroundMaxTileZoom),
        attributions: 'Kartverket, GEBCO',
        tileLoadFunction: this.loadTile,
      }),
    });
  }

  /**
   * Kartverket tiles in the map's own projection, so they're drawn without reprojection,
   * with all 19 zoom levels (the finest have 1 m contours).
   */
  private withKartverketUtm33nTiles(layer: LayerDef): LayerDef {
    if (layer.source.type !== 'wmts') return layer;
    return {
      ...layer,
      source: {
        ...layer.source,
        options: {
          ...layer.source.options,
          matrixSet: 'utm33n',
          projection: 'EPSG:25833',
          extent: MAP_CONSTANTS.UTM33_TILE_GRID_EXTENT,
          levels: 19,
          wrapX: false,
          tileLoadFunction: this.loadTile,
        },
      },
    };
  }

  private adoptMapControls(): void {
    this.adoptGeolocationControl();
    this.adoptFullscreenControl();
    this.adoptZoomControl();
  }

  /** nbic-map-component has no rotation option, so alt+shift-drag and pinch rotation are toggled on the underlying OL interaction. */
  private setRotationEnabled(enabled: boolean): void {
    this.zoomControl
      ?.getMap()
      ?.getInteractions()
      .forEach((interaction) => {
        if (interaction instanceof DragRotate || interaction instanceof PinchRotate) interaction.setActive(enabled);
      });
  }

  private adoptZoomControl(): void {
    if (!this.map) return;
    this.zoomControl = new ArtskartZoomControl(this.zoomControlLabels(), this.mapControls().nativeElement);
    this.map.adoptControl(this.zoomControl, 'zoom');
  }

  private adoptFullscreenControl(): void {
    if (!this.map) return;
    // Fullscreen the container wrapping the map so the toolbar (map type selector etc.) stays visible
    const source = this.mapEl.nativeElement.parentElement ?? undefined;
    this.fullscreenControl = new ArtskartFullscreenControl(this.fullscreenControlLabels(), { source, target: this.mapControls().nativeElement });
    this.map.adoptControl(this.fullscreenControl, 'fullscreen');
  }

  private adoptGeolocationControl(): void {
  if (!this.map) return;

  this.geolocationControl = createGeolocationControl(
    this.geolocationControlLabels(),
    {
      onClick: async () => {
        const located = await this.map.zoomToGeolocation(14);
        if (located) this.geolocationActive.set(true);
        return located;
      },
    },
    this.mapControls().nativeElement,
  );

  this.map.adoptControl(this.geolocationControl, 'geolocation');
}

  private zoomControlLabels(): ZoomControlLabels {
    return {
      zoomInTipLabel: this.translate.instant('mapToolbar.zoomInAriaLabel'),
      zoomOutTipLabel: this.translate.instant('mapToolbar.zoomOutAriaLabel'),
      zoomInTooltip: this.translate.instant('mapToolbar.zoomInTooltip'),
      zoomOutTooltip: this.translate.instant('mapToolbar.zoomOutTooltip'),
    };
  }

  private fullscreenControlLabels(): FullscreenControlLabels {
    return {
      tipLabel: this.translate.instant('mapToolbar.fullscreenAriaLabel'),
      tooltip: this.translate.instant('mapToolbar.fullscreenTooltip'),
      exitTooltip: this.translate.instant('mapToolbar.exitFullscreenTooltip'),
    };
  }

  private geolocationControlLabels(): GeolocationControlLabels {
    return {
      tipLabel: this.translate.instant('mapToolbar.geolocationAriaLabel'),
      tooltip: this.translate.instant('mapToolbar.geolocationTooltip'),
      deniedTooltip: this.translate.instant('mapToolbar.geolocationDeniedTooltip'),
    };
  }

  private listenForLanguageChanges(): void {
    this.translate.onLangChange
      .pipe(takeUntil(this.destroy$))
      .subscribe(() => {
        this.zoomControl?.updateLabels(this.zoomControlLabels());
        this.fullscreenControl?.updateLabels(this.fullscreenControlLabels());
        this.geolocationControl?.updateLabels(this.geolocationControlLabels());
        this.featureStyles?.clearMarkerCache();
        this.redrawLocationStyles();
        this.rebuildAllLayers();
      });
  }

  private onMapReady(): void {
    if (this.destroyRef.destroyed) return;
    this.mapReady = true;
    this.mapReadyAction.emit(true);
    if (!this.map) return;
    this.setupAreaMarkerLayers();
    this.highlightObservation(this.activeObservationPoint);
    this.setRotationEnabled(false);
    this.setupMarkerCursor();
    this.setupCountsFetchPipeline();
    this.setupLocationsFetchPipeline();
    this.setupLocationCountPipeline();
    this.setupCameraChangePipeline();
    this.setupVisibilityObserver();
    this.setupCustomAreaDraw();
    this.prefetchAreaGeometries();
    this.locationCountFetch$.next(this.locationFilter());
    this.tryApplyRequestedExtent();
    this.rebuildAllLayers();
    this.restoreActiveLayers(this.mapLayerService.activeLayers());
  }

  private restoreActiveLayers(layers: MapLayerDto[]): void {
    for (const layer of layers) {
      if (!this.mapOverlayLayers.has(layer.id)) this.onMapToolbarMenuItemChange({ layer, visible: true });
    }
  }

  /**
   * Zoomer til et forespurt utsnitt (f.eks. fra et lagret filter). Venter hvis
   * kartet ikke er klart eller er skjult (0×0) — da ville OpenLayers regnet ut
   * zoomen mot en falsk viewport-størrelse.
   */
  private tryApplyRequestedExtent(): void {
    if (!this.mapReady || !this.map) return;
    const rect = this.mapEl?.nativeElement.getBoundingClientRect();
    if (!rect || rect.width === 0 || rect.height === 0) return;

    // Kartet kan nettopp ha blitt synlig før OpenLayers' egen ResizeObserver har oppdatert størrelsen.
    this.zoomControl?.getMap()?.updateSize();
    const extent = this.mapView.consumeRequestedExtent();
    if (!extent) return;
    this.map.fitExtent(extent, 0);
    const fitted = this.readValidExtent();
    if (fitted) this.mapView.currentExtent.set(fitted);
  }

  private handleAreaMarkerClick(features: PointerClickFeature[] | null): void {
    if (!features?.length) return;

    let hitMarkerLayer: string | null = null;
    for (const hit of features) {
      const targetZoom = this.zoomTargetForLayer(hit.layerId);
      if (targetZoom == null) continue;
      hitMarkerLayer = hit.layerId;

      const centroid = this.extractCentroid(hit.properties);
      if (!centroid) continue; // polygon outline feature in the same layer has no centroid

      this.zoomToCentroid(centroid, targetZoom);
      return;
    }

    if (hitMarkerLayer) {
      this.logger.warn(`Marker in layer ${hitMarkerLayer} has no valid centroid; ignoring click`, 'MapComponent');
    }
  }

  private zoomTargetForLayer(layerId: string): number | null {
    if (layerId === MAP_CONSTANTS.COUNTIES_LAYER_ID) return ZoomConfig.ZOOM_AFTER_COUNTY_CLICK;
    if (layerId === MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID) return ZoomConfig.ZOOM_AFTER_MUNICIPALITY_CLICK;
    return null;
  }

  private extractCentroid(properties?: Record<string, unknown>): [number, number] | null {
    const centroid = properties?.['centroid'] as { x?: unknown; y?: unknown } | undefined;
    if (typeof centroid?.x !== 'number' || typeof centroid?.y !== 'number') return null;
    if (!Number.isFinite(centroid.x) || !Number.isFinite(centroid.y)) return null;
    return [centroid.x, centroid.y];
  }

  private zoomToCentroid(centroid: [number, number], zoom: number): void {
    // nbic-map-component exposes no fly-to; use the OL view via the adopted zoom control.
    const view = this.zoomControl?.getMap()?.getView();
    if (view) {
      view.animate({ center: centroid, zoom, duration: MAP_CONSTANTS.CLICK_ANIMATION_DURATION_MS });
      return;
    }
    this.map?.setCenter(centroid);
    this.map?.setZoom(zoom);
  }

  private zoomToClusterMembers(members: Feature<Point>[]): boolean {
    const view = this.zoomControl?.getMap()?.getView();
    if (!view) return false;

    const currentZoom = view.getZoom() ?? ZoomConfig.DEFAULT_ZOOM_LEVEL;
    if (this.isAtMaxZoom(currentZoom)) return false;

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const member of members) {
      const coordinate = member.getGeometry()?.getCoordinates();
      if (!coordinate) continue;
      minX = Math.min(minX, coordinate[0]);
      minY = Math.min(minY, coordinate[1]);
      maxX = Math.max(maxX, coordinate[0]);
      maxY = Math.max(maxY, coordinate[1]);
    }
    if (!Number.isFinite(minX)) return false;

    if (minX === maxX && minY === maxY) {
      view.animate({
        center: [minX, minY],
        zoom: Math.min(currentZoom + ZoomConfig.CLUSTER_CLICK_ZOOM_STEP, MAP_CONFIG.maxZoom),
        duration: MAP_CONSTANTS.CLICK_ANIMATION_DURATION_MS,
      });
    } else {
      view.fit([minX, minY, maxX, maxY], {
        padding: [80, 80, 80, 80],
        duration: MAP_CONSTANTS.CLICK_ANIMATION_DURATION_MS,
        maxZoom: MAP_CONFIG.maxZoom,
      });
    }
    return true;
  }

  private isAtMaxZoom(zoom?: number): boolean {
    const currentZoom = zoom ?? this.zoomControl?.getMap()?.getView().getZoom() ?? ZoomConfig.DEFAULT_ZOOM_LEVEL;
    return currentZoom >= MAP_CONFIG.maxZoom - 0.01;
  }

  private setupMarkerCursor(): void {
    const olMap = this.zoomControl?.getMap();
    if (!olMap) return;

    this.markerCursorKey = olMap.on('pointermove', (evt) => {
      if (evt.dragging) {
        this.clearMarkerHover();
        return;
      }
      const { cursor, locationIds, areaKey } = this.hitTestPixel(olMap, evt.pixel);
      this.setMarkerHover(locationIds, areaKey);
      const target = olMap.getTargetElement();
      if (cursor) {
        target.style.cursor = cursor;
        this.markerCursorActive = true;
      } else if (this.markerCursorActive) {
        target.style.cursor = '';
        this.markerCursorActive = false;
      }
    });
    this.markerMoveStartKey = olMap.on('movestart', () => this.clearMarkerHover());
    this.markerViewport = olMap.getViewport();
    this.markerViewport.addEventListener('pointerleave', this.clearMarkerHover);
  }

  /** One hit-test per pointer move: the topmost marker is hovered, the cursor prefers zoom-in. */
  private hitTestPixel(olMap: OlMap, pixel: Pixel): { cursor: string; locationIds: number[]; areaKey: string | null } {
    // The WebGL points sit above every canvas layer, so a hit there is the topmost hit.
    // Like a cluster: every point a click would select is hovered, and too many of them zoom in.
    if (this.webglLocationsSource()) {
      const points = this.webglLocationHits(olMap.getCoordinateFromPixel(pixel), olMap.getView().getResolution());
      if (points.length) {
        const zoomIn = points.length > ZoomConfig.CLUSTER_CLICK_MAX_LOCATIONS && !this.isAtMaxZoom();
        return { cursor: zoomIn ? 'zoom-in' : 'pointer', locationIds: points.flatMap((point) => this.locationIdsForFeature(point)), areaKey: null };
      }
    }

    let hovered = false;
    let locationIds: number[] = [];
    let areaKey: string | null = null;
    let pointerHit = false;
    const zoomCursor = olMap.forEachFeatureAtPixel(
      pixel,
      (feature, layer): string | undefined => {
        const layerId = layer?.get('id') as string | undefined;
        const isLocation = this.isLocationLayer(layerId);
        const isAreaMarker = !isLocation && feature.get('centroid') != null;
        if (!hovered && (isLocation || isAreaMarker)) {
          hovered = true;
          if (isLocation) locationIds = this.locationIdsForFeature(feature);
          else if (layerId) areaKey = this.areaMarkerKey(layerId, feature);
        }
        // A popped out polygon marker covers whatever lies under it.
        if (layerId === MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID) return 'pointer';
        if (isAreaMarker) return 'zoom-in';
        if (layerId === MAP_CONSTANTS.LOCATIONS_LAYER_ID) {
          const members = feature.get('features') as Feature<Point>[] | undefined;
          if ((members?.length ?? 1) > ZoomConfig.CLUSTER_CLICK_MAX_LOCATIONS && !this.isAtMaxZoom()) return 'zoom-in';
        }
        if (isLocation) pointerHit = true;
        return undefined;
      },
      {
        hitTolerance: MAP_CONSTANTS.HIT_TOLERANCE_PX,
        layerFilter: (layer) => this.isInteractiveLayer(layer.get('id')) && layer !== this.webglLocationsLayer,
      },
    );
    return { cursor: zoomCursor ?? (pointerHit ? 'pointer' : ''), locationIds, areaKey };
  }

  private isInteractiveLayer(id: unknown): boolean {
    return id === MAP_CONSTANTS.COUNTIES_LAYER_ID || id === MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID || this.isLocationLayer(id);
  }

  private isLocationLayer(id: unknown): boolean {
    return this.isLocationPointLayer(id) || id === MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID;
  }

  /** Popped out polygon points are drawn on the highlights layer, so it is clickable like the clusters. */
  private isLocationPointLayer(id: unknown): boolean {
    return id === MAP_CONSTANTS.LOCATIONS_LAYER_ID || id === MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID;
  }

  private setMarkerHover(locationIds: number[], areaKey: string | null): void {
    const ids = new Set(locationIds);
    if (
      areaKey === this.hoveredAreaKey &&
      ids.size === this.hoveredLocationIds.size &&
      [...ids].every((id) => this.hoveredLocationIds.has(id))
    ) return;

    const areaChanged = areaKey !== this.hoveredAreaKey;
    this.hoveredLocationIds = ids;
    this.hoveredAreaKey = areaKey;
    this.redrawLocationStyles();
    if (areaChanged && this.mapReady && this.featureStyles) {
      this.map.getLayerById(MAP_CONSTANTS.COUNTIES_LAYER_ID)?.changed();
      this.map.getLayerById(MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID)?.changed();
    }
  }

  private readonly clearMarkerHover = (): void => {
    this.setMarkerHover([], null);
    if (this.markerCursorActive) {
      const target = this.zoomControl?.getMap()?.getTargetElement();
      if (target) target.style.cursor = '';
      this.markerCursorActive = false;
    }
  };

  private redrawLocationStyles(): void {
    if (!this.mapReady || !this.featureStyles) return;
    // Clusters are few enough to restyle in place. Unclustered points have a fixed WebGL style,
    // so they and the polygons get their hover and selection styles from overlay layers.
    if (this.locationPoints().clustered) this.map.getLayerById(MAP_CONSTANTS.LOCATIONS_LAYER_ID)?.changed();
    this.refreshLocationHighlights();
  }

  private refreshLocationHighlights(): void {
    if (!this.mapReady) return;
    const ids = [...new Set([...this.hoveredLocationIds, ...this.selectedLocationIds()])];
    // Clusters show their own hover and selection, but a selected polygon's point pops out of its cluster.
    const { source, clustered } = this.locationPoints();
    const points = clustered
      ? this.featuresById(source, [...this.selectedLocationIds()]).filter(hasPolygonMarker)
      : this.featuresById(source, ids);
    const polygons = this.featuresById(this.vectorSourceOf(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID), [
      ...new Set([...this.hoveredLocationIds, ...this.selectedPolygonIds()]),
    ]);
    this.fillHighlightLayer(MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID, points);
    this.fillHighlightLayer(MAP_CONSTANTS.LOCATION_POLYGON_HIGHLIGHTS_LAYER_ID, polygons);
  }

  private featuresById(source: VectorSource<Feature> | null, ids: number[]): Feature[] {
    return source ? ids.map((id) => source.getFeatureById(id)).filter((feature) => feature instanceof Feature) : [];
  }

  private fillHighlightLayer(highlightLayerId: string, features: Feature[]): void {
    const target = this.vectorSourceOf(highlightLayerId);
    if (!target) return;
    target.clear(true);
    target.addFeatures(features);
  }

  private loadWebglLayerModule(): Promise<typeof import('ol/layer/WebGLVector')> {
    return import('ol/layer/WebGLVector');
  }

  private webglLocationsSource(): VectorSource<Feature> | null {
    return this.webglLocationsLayer?.getSource() ?? null;
  }

  /**
   * Hit-tests WebGL location points against their source, closest first. WebGL picking ignores
   * hitTolerance and returns only the topmost feature, so it is disabled on that layer.
   */
  private webglLocationHits(coordinate: Coordinate | null, resolution: number | undefined): Feature[] {
    const source = this.webglLocationsSource();
    if (!source || !coordinate || !resolution) return [];
    const markerReach = (feature: Feature) => (hasPolygonMarker(feature) ? UNCLUSTERED_POLYGON_MARKER_REACH : UNCLUSTERED_LOCATION_RADIUS);
    const radius = (Math.max(UNCLUSTERED_POLYGON_MARKER_REACH, UNCLUSTERED_LOCATION_RADIUS) + MAP_CONSTANTS.HIT_TOLERANCE_PX) * resolution;
    const [x, y] = coordinate;
    const squaredDistance = (feature: Feature) => {
      const [featureX, featureY] = (feature.getGeometry() as Point).getCoordinates();
      return (featureX - x) ** 2 + (featureY - y) ** 2;
    };
    return source
      .getFeaturesInExtent([x - radius, y - radius, x + radius, y + radius])
      .filter((feature) => squaredDistance(feature) <= ((markerReach(feature) + MAP_CONSTANTS.HIT_TOLERANCE_PX) * resolution) ** 2)
      .sort((a, b) => squaredDistance(a) - squaredDistance(b));
  }

  // nbic doesn't dispose removed layers, and a WebGL layer keeps its GL context until disposed.
  private disposeWebglLocationsLayer(): void {
    this.webglLocationsLayer?.dispose();
    this.webglLocationsLayer = undefined;
  }

  private vectorSourceOf(layerId: string): VectorSource<Feature> | null {
    const layer = this.map.getLayerById(layerId);
    const source: unknown = layer instanceof Layer ? layer.getSource() : null;
    return source instanceof VectorSource ? (source as VectorSource<Feature>) : null;
  }

  /** Follows the layer itself rather than the clustering setting, which changes before the WebGL layer has loaded. */
  private locationPoints(): { source: VectorSource<Feature> | null; clustered: boolean } {
    const source = this.vectorSourceOf(MAP_CONSTANTS.LOCATIONS_LAYER_ID);
    return source instanceof Cluster ? { source: source.getSource(), clustered: true } : { source, clustered: false };
  }

  private drawnPolygonIds(): Set<string | number | undefined> {
    return new Set(this.vectorSourceOf(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)?.getFeatures().map((polygon) => polygon.getId()));
  }

  private locationLayersChanged(): void {
    this.locationLayersRevision.update((revision) => revision + 1);
  }

  private markPolygonLocationPoints(): void {
    const { source: points, clustered } = this.locationPoints();
    if (!points) return;
    const polygonIds = this.drawnPolygonIds();
    points.forEachFeature((point) => {
      const isPolygon = polygonIds.has(point.getId());
      // A cluster source would recluster on every change, so its points change silently and are redrawn once.
      if (point.get('isPolygon') !== isPolygon) point.set('isPolygon', isPolygon, clustered);
    });
  }

  private locationIdsForFeature(feature: FeatureLike): number[] {
    const members: unknown = feature.get('features');
    const features = Array.isArray(members) ? members.filter((member): member is Feature => member instanceof Feature) : [feature];
    return features.map((member): unknown => member.get('id')).filter((id): id is number => typeof id === 'number' && Number.isFinite(id));
  }

  private locationFeatureState(feature: FeatureLike, selectedIds = this.selectedLocationIds()): MapFeatureState {
    const ids = this.locationIdsForFeature(feature);
    if (!ids.length) return 'default';
    // A cluster that also holds unselected locations would suggest its whole count is selected.
    if (ids.every((id) => selectedIds.has(id))) return 'selected';
    return ids.every((id) => this.hoveredLocationIds.has(id)) ? 'hover' : 'default';
  }

  private polygonFeatureState(feature: FeatureLike): MapFeatureState {
    return this.locationFeatureState(feature, this.selectedPolygonIds());
  }

  private areaMarkerKey(layerId: string, feature: FeatureLike): string {
    return `${layerId}/${feature.get('fid') ?? feature.get('id')}`;
  }

  private markerCursorKey?: EventsKey;
  private markerMoveStartKey?: EventsKey;
  private markerViewport?: HTMLElement;
  private markerCursorActive = false;

  private setupAreaMarkerLayers(): void {
    const styles = this.featureStyles;
    if (!styles) throw new Error('Map feature styles must be initialized before adding layers');
    this.map.addLayer({
      id: MAP_CONSTANTS.OBSERVATION_HIGHLIGHT_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: false,
      zIndex: 110,
      zIndexPinned: true,
      style: {
        type: 'raw',
        options: { instance: (feature: FeatureLike) => styles.marker('observation', 'selected', '', registrationStatusOf(feature)) },
      },
    });
    this.map.addLayer({
      id: MAP_CONSTANTS.COUNTIES_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: true,
      zIndex: 50,
      zIndexPinned: true,
      maxZoom: ZoomConfig.ZOOM_COUNTIES_THRESHOLD,
      style: this.areaMarkerStyle(MAP_CONSTANTS.COUNTIES_LAYER_ID, styles),
    });

    this.map.addLayer({
      id: MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: true,
      zIndex: 50,
      zIndexPinned: true,
      minZoom: ZoomConfig.ZOOM_COUNTIES_THRESHOLD,
      maxZoom: ZoomConfig.ZOOM_MUNICIPALITIES_THRESHOLD,
      style: this.areaMarkerStyle(MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID, styles),
    });

    this.map.addLayer({
      id: MAP_CONSTANTS.SELECTED_AREAS_OVERLAY_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: false,
      zIndex: 60,
    });

    if (this.clusteringEnabled()) this.addClusteredLocationsLayer(styles);
    else void this.replaceLocationsLayer();

    this.map.addLayer({
      id: MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: true,
      zIndex: 90,
      zIndexPinned: true,
      style: { type: 'raw', options: { instance: (feature: FeatureLike) => styles.polygon(isSensitivePolygon(feature)) } },
    });

    this.map.addLayer({
      id: MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: true,
      zIndex: 105,
      zIndexPinned: true,
      style: {
        type: 'raw',
        options: {
          instance: (feature: FeatureLike, resolution: number) => {
            const state = this.locationFeatureState(feature);
            if (!hasPolygonMarker(feature)) return styles.marker('unclusteredLocation', state, '', registrationStatusOf(feature));
            return this.locationPoints().clustered
              ? this.poppedOutPolygonMarker(styles, feature, state, resolution)
              : styles.polygonMarker('unclusteredLocation', state);
          },
        },
      },
    });

    this.map.addLayer({
      id: MAP_CONSTANTS.LOCATION_POLYGON_HIGHLIGHTS_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: false,
      zIndex: 95,
      zIndexPinned: true,
      style: {
        type: 'raw',
        options: {
          instance: (feature: FeatureLike) => styles.polygonHighlight(this.polygonFeatureState(feature), isSensitivePolygon(feature)),
        },
      },
    });
  }

  private addClusteredLocationsLayer(styles: MapFeatureStyles): void {
    // Synlighet styres manuelt i rebuildWithExtent (ikke minZoom) slik at
    // direkte klustermodus kan vise laget på alle zoomnivåer.
    this.map.addLayer({
      id: MAP_CONSTANTS.LOCATIONS_LAYER_ID,
      kind: 'vector',
      source: { type: 'memory' },
      pickable: true,
      zIndex: 100,
      zIndexPinned: true,
      style: {
        type: 'raw',
        options: {
          instance: (feature: FeatureLike) => styles.marker('location', this.locationFeatureState(feature), '', registrationStatusOf(feature)),
        },
      },
      cluster: {
        enabled: true,
        distance: MAP_CONSTANTS.CLUSTER_DISTANCE_PX,
        keepSingleAsCluster: true,
        countField: 'observationCount',
        style: {
          type: 'raw',
          options: { instance: this.createLocationClusterStyleFn(styles) },
        },
      },
    });
  }

  private areaMarkerStyle(layerId: string, styles: MapFeatureStyles) {
    return {
      type: 'raw' as const,
      options: {
        instance: (feature: FeatureLike) =>
          feature.getGeometry()?.getType() === 'Point'
            ? styles.marker(
                'area',
                this.hoveredAreaKey === this.areaMarkerKey(layerId, feature) ? 'hover' : 'default',
                feature.get('observationCountDisplay'),
              )
            : undefined,
      },
    };
  }

  private createLocationClusterStyleFn(styles: MapFeatureStyles): (feature: Feature) => Style[] {
    return (feature: Feature): Style[] => {
      const members = (feature.get('features') as Feature[] | undefined) ?? [];
      if (members.length === 1 && hasPolygonMarker(members[0])) {
        return this.polygonLocationMarker(styles, members[0], this.locationFeatureState(feature));
      }
      const total = members.reduce((sum, member) => sum + this.observationCountOf(member), 0) || members.length || 1;
      if (members.length === 1 && total === 1) {
        return styles.marker('location', this.locationFeatureState(feature), '', registrationStatusOf(members[0]));
      }

      const label = AbbreviateNumberHelper.format(total, this.languageService.getLanguage());

      return styles.marker('cluster', this.locationFeatureState(feature), label);
    };
  }

  private polygonLocationMarker(styles: MapFeatureStyles, point: FeatureLike, state: MapFeatureState): Style[] {
    return styles.polygonMarker('location', state, this.polygonCountLabel(point));
  }

  /** A selected polygon's point pops out of a cluster it shares with unselected locations. */
  private poppedOutPolygonMarker(styles: MapFeatureStyles, point: FeatureLike, state: MapFeatureState, resolution: number): Style[] {
    const location = point.getGeometry();
    if (!(location instanceof Point)) return [];
    const cluster = this.clusterContaining(point, location.getCoordinates(), resolution);
    const clusterCenter = cluster?.getGeometry();
    if (!cluster || !(clusterCenter instanceof Point)) return this.polygonLocationMarker(styles, point, state);
    // The cluster already shows the selection, also when the point is alone in it.
    if (this.locationFeatureState(cluster) === 'selected') return [];
    // Laid out together with the cluster's other popped out points, so that they don't cover each other.
    const highlights = this.vectorSourceOf(MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID);
    const poppedOut = (cluster.get('features') as Feature[]).filter((member) => member === point || highlights?.hasFeature(member));
    const locations = poppedOut.map((member) => (member.getGeometry() as Point).getCoordinates());
    const rotation = this.zoomControl?.getMap()?.getView().getRotation();
    const layout = popOuts(locations, clusterCenter.getCoordinates(), resolution, rotation);
    return styles.poppedOutPolygonMarker(state, this.polygonCountLabel(point), layout[poppedOut.findIndex((member) => member === point)]);
  }

  private clusterContaining(point: FeatureLike, [x, y]: Coordinate, resolution: number): Feature | undefined {
    // Members lie within the cluster distance of the cluster's first member, so its center is at most twice that away.
    const reach = 2 * MAP_CONSTANTS.CLUSTER_DISTANCE_PX * resolution;
    return this.vectorSourceOf(MAP_CONSTANTS.LOCATIONS_LAYER_ID)
      ?.getFeaturesInExtent([x - reach, y - reach, x + reach, y + reach])
      .find((cluster) => (cluster.get('features') as FeatureLike[] | undefined)?.includes(point));
  }

  private polygonCountLabel(point: FeatureLike): string {
    const count = this.observationCountOf(point);
    return count > 1 ? AbbreviateNumberHelper.format(count, this.languageService.getLanguage()) : '';
  }

  private observationCountOf(point: FeatureLike): number {
    const count = Number(point.get('observationCount'));
    return Number.isFinite(count) ? count : 1;
  }

  private setupCameraChangePipeline(): void {
    this.map.on(MapEvents.CameraChanged, () => this.cameraChanged$.next());
    this.cameraChanged$.pipe(debounceTime(150), takeUntil(this.destroy$)).subscribe(() => this.rebuildAllLayers());
  }

  // ─── Unified rebuild ───────────────────────────────────────────────

  /**
   * Eneste inngangspunkt for å oppdatere kartlag.
   * Kalles ved filterendring, zoomendring og kamerabevegelse.
   *
   * When the map is in the DOM but not visible (0×0), getExtent() is not
   * reliable (OpenLayers falls back to a default viewport size). In that case
   * data is fetched against the last known extent so the cache is warm when
   * the map becomes visible again, while rendering is deferred (see applyGeoJsonToLayer).
   */
  private rebuildAllLayers(): void {
    if (!this.map) return;

    const filter = this.locationFilter();

    if (!this.mapVisible) {
      // Location points are not cached locally — defer fetching them until the map is visible.
      // Zoom is independent of container size and safe to read.
      const olZoom = this.map.getCamera().zoom ?? ZoomConfig.DEFAULT_ZOOM_LEVEL;
      const needsLocations = this.locationsAtAllZooms() || ZoomConfig.getApiZoomLevel(olZoom) === ApiZoomLevel.LocationPoints;
      if (!needsLocations && this.lastValidExtent) {
        this.rebuildWithExtent(filter, this.lastValidExtent);
      }
      return;
    }

    const extent = this.readValidExtent();
    if (!extent) return;
    this.lastValidExtent = extent;
    this.mapView.currentExtent.set(extent);
    this.rebuildWithExtent(filter, extent);
  }

  private readValidExtent(): [number, number, number, number] | null {
    // A 0×0 container means getExtent() falls back to a default viewport size
    // and returns a bogus extent. Checked here (not only via mapVisible) so the
    // initial rebuild is also guarded before the first ResizeObserver callback.
    const rect = this.mapEl?.nativeElement.getBoundingClientRect();
    if (!rect || rect.width === 0 || rect.height === 0) return null;

    const extent = this.map.getExtent() as number[] | undefined;
    if (!extent || extent.length < 4 || !extent.every(Number.isFinite)) return null;
    if (extent[0] === extent[2] || extent[1] === extent[3]) return null;
    return extent as unknown as [number, number, number, number];
  }

  /**
   * Observes the map container's size. When the map transitions from hidden
   * (0×0) to visible, a rebuild is triggered — deferred to the next frame so
   * OpenLayers' own ResizeObserver has run updateSize() before the extent is read.
   *
   * mapVisible is only updated from observer callbacks: a real ResizeObserver
   * reports the initial size immediately upon observe(), so no synchronous
   * initialization is needed (and it keeps tests deterministic, where
   * ResizeObserver is stubbed).
   */
  private setupVisibilityObserver(): void {
    const el = this.mapEl?.nativeElement;
    if (!el || typeof ResizeObserver === 'undefined') return;

    this.visibilityObserver = new ResizeObserver((entries) => {
      const { width, height } = entries[0].contentRect;
      const visible = width > 0 && height > 0;
      if (visible === this.mapVisible) return;
      this.mapVisible = visible;
      if (!visible) this.clearMarkerHover();
      if (visible) {
        requestAnimationFrame(() => {
          if (this.destroyRef.destroyed) return;
          this.highlightObservation(this.activeObservationPoint);
          this.tryApplyRequestedExtent();
          this.cameraChanged$.next();
        });
      }
    });
    this.visibilityObserver.observe(el);
  }

  private rebuildWithExtent(filter: LocationSearchFilter, extent: [number, number, number, number]): void {
    this.clearMarkerHover();
    this.fetchGeneration++;
    const olZoom = this.map.getCamera().zoom ?? ZoomConfig.DEFAULT_ZOOM_LEVEL;
    const apiZoomLevel = ZoomConfig.getApiZoomLevel(olZoom);
    const locationsAtAllZooms = this.locationsAtAllZooms();
    const showLocations = locationsAtAllZooms || apiZoomLevel === ApiZoomLevel.LocationPoints;

    // Lagene har ingen minZoom — synlighet styres her. Fylke-/kommunelagene
    // har egne zoomterskler som begrenser dem når de er satt synlige.
    this.map.setLayerVisibility(MAP_CONSTANTS.LOCATIONS_LAYER_ID, showLocations);
    this.map.setLayerVisibility(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID, showLocations);
    this.map.setLayerVisibility(MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID, showLocations);
    this.map.setLayerVisibility(MAP_CONSTANTS.LOCATION_POLYGON_HIGHLIGHTS_LAYER_ID, showLocations);
    this.locationLayersChanged();
    this.map.setLayerVisibility(MAP_CONSTANTS.COUNTIES_LAYER_ID, !locationsAtAllZooms);
    this.map.setLayerVisibility(MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID, !locationsAtAllZooms);

    // Oppdater overlay
    this.updateSelectedAreaOverlays();

    if (showLocations) {
      // A pending recount can switch direct cluster mode off or lock clustering on.
      const awaitingRecount = this.locationCountPending && (this.directClusterMode() || !this.clusteringEnabled());
      if (!awaitingRecount) {
        this.fetchLocationsIfNeeded(extent, filter);
      }
      return;
    }

    // Oppdater begge områdelag — synkront fra cache der mulig
    const pendingFetches: { dataZoomLevel: number; apiZoomLevel: number }[] = [];
    this.rebuildAreaLayer(ApiZoomLevel.Counties, filter, extent, pendingFetches);
    this.rebuildAreaLayer(ApiZoomLevel.Municipalities, filter, extent, pendingFetches);

    if (pendingFetches.length > 0) {
      // Prioriter synlig lag først, hent det andre i bakgrunnen etterpå
      const currentLayer = apiZoomLevel === ApiZoomLevel.Municipalities ? ApiZoomLevel.Municipalities : ApiZoomLevel.Counties;
      const sorted = [
        ...pendingFetches.filter((f) => f.apiZoomLevel === currentLayer),
        ...pendingFetches.filter((f) => f.apiZoomLevel !== currentLayer),
      ].map((f) => ({ ...f, visible: f.apiZoomLevel === currentLayer }));
      this.fetchCounts$.next({ requests: sorted, extent });
    }
  }

  private loadFetchStart(): void {
    this.pendingAreaDataRequests.update((count) => count + 1);
  }

  private loadFetchEnd(): void {
    this.pendingAreaDataRequests.update((count) => Math.max(0, count - 1));
  }

  /**
   * Bygger et enkelt områdelag fra cache, eller legger til i pendingFetches.
   */
  private rebuildAreaLayer(
    apiZoomLevel: number,
    filter: LocationSearchFilter,
    extent: [number, number, number, number],
    pendingFetches: { dataZoomLevel: number; apiZoomLevel: number }[],
  ): void {
    const dataZoomLevel =
      apiZoomLevel === ApiZoomLevel.Counties && filter.municipalityIds?.length ? ApiZoomLevel.Municipalities : apiZoomLevel;
    const cachedGeometries = this.geometryCacheByApiZoom.get(dataZoomLevel);
    if (!cachedGeometries) {
      this.applyGeoJsonToLayer(apiZoomLevel, '{"type":"FeatureCollection","features":[]}');
      return;
    }

    if (!this.hasActiveAttributeFilters()) {
      const merged = this.mergeCountsIntoAreas(cachedGeometries, this.countsFromAreas(cachedGeometries), filter);
      const geojson = this.areasService.buildAreaGeoJson(merged, extent);
      this.applyGeoJsonToLayer(apiZoomLevel, geojson);
      return;
    }

    const cacheKey = this.countsCacheKey(dataZoomLevel, this.areaSelectionKey(filter));
    const cached = this.countsCache.get(cacheKey);
    if (cached) {
      const merged = this.mergeCountsIntoAreas(cachedGeometries, cached.counts, filter);
      const geojson = this.areasService.buildAreaGeoJson(merged, extent);
      this.applyGeoJsonToLayer(apiZoomLevel, geojson);
      return;
    }

    this.applyGeoJsonToLayer(apiZoomLevel, '{"type":"FeatureCollection","features":[]}');
    pendingFetches.push({ dataZoomLevel, apiZoomLevel });
  }

  private handleLocationClick(payload: MapEventPayload<typeof MapEvents.PointerClick>): void {
    const pointHits = this.webglLocationsSource()
      ? this.webglLocationHits(payload.clickCoordinate, this.zoomControl?.getMap()?.getView().getResolution())
      : [];
    const hits: Pick<PointerClickFeature, 'feature' | 'layerId'>[] = [
      ...pointHits.map((feature) => ({ feature, layerId: MAP_CONSTANTS.LOCATIONS_LAYER_ID })),
      ...((payload.features as PointerClickFeature[] | null) ?? []),
    ];
    // A popped out polygon marker covers whatever lies under it.
    const poppedOut = hits.find(({ layerId }) => layerId === MAP_CONSTANTS.LOCATION_HIGHLIGHTS_LAYER_ID);
    const features = poppedOut && this.locationPoints().clustered ? [poppedOut] : hits;
    if (!features.length) {
      this.closeObservationList();
      return;
    }

    if (!features.some(({ layerId }) => this.isLocationLayer(layerId))) {
      this.closeObservationList();
      return;
    }

    // WebGL hits are grouped like one cluster, so a click over many points zooms in instead of
    // requesting more locations than the observation list accepts.
    const memberGroups = [
      ...(pointHits.length ? [pointHits as Feature<Point>[]] : []),
      ...features
        .slice(pointHits.length)
        .filter(({ layerId }) => this.isLocationPointLayer(layerId))
        .map(({ feature }) => (feature.get('features') as Feature<Point>[] | undefined) ?? [feature as Feature<Point>]),
    ];

    const largeCluster = memberGroups.find((members) => members.length > ZoomConfig.CLUSTER_CLICK_MAX_LOCATIONS);
    if (largeCluster && this.zoomToClusterMembers(largeCluster)) {
      this.closeObservationList();
      return;
    }

    const locationIds = memberGroups
      .flatMap((members) => members)
      .map((member) => (member.getProperties() as LocationFeatureProperties).id);

    const polygonLocationIds = features
      .filter(({ layerId }) => layerId === MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)
      .map(({ feature }) => (feature.getProperties() as LocationFeatureProperties).id);

    const ids = [...new Set([...locationIds, ...polygonLocationIds].filter((item): item is number => item !== undefined))];
    if (!ids.length) {
      this.closeObservationList();
      return;
    }
    const projection = this.zoomControl?.getMap()?.getView().getProjection() ?? MAP_CONFIG.projection;
    // A location drawn as a polygon is described by its polygon, also when only its point was clicked.
    const polygon =
      features.find(({ layerId }) => layerId === MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)?.feature ??
      (ids.length === 1 ? this.vectorSourceOf(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID)?.getFeatureById(ids[0]) : null);
    const singleFeature = ids.length === 1 ? (polygon ?? memberGroups.flat()[0]) : undefined;
    const geometry = singleFeature?.getGeometry();
    const isPolygon = geometry?.getType() === 'Polygon' || geometry?.getType() === 'MultiPolygon';
    const point = geometry instanceof Point ? geometry.getCoordinates() : payload.clickCoordinate;
    this.observationPanel()?.dismiss(true);
    const selection: ObservationSelection = {
      key: ++this.selectionGeneration,
      locationIds: ids,
      kind: ids.length > 1 ? 'selection' : isPolygon ? 'polygon' : 'point',
      geometryLabel:
        isPolygon && geometry
          ? new WKT().writeGeometry(geometry, { featureProjection: projection, dataProjection: 'EPSG:25833', decimals: 0 })
          : `UTM33 ${transform(point, projection, 'EPSG:25833')
              .map((coordinate) => Math.round(coordinate))
              .join(', ')}`,
      filter: this.searchFilterService.observationFilter(),
    };
    this.observationSelection.set(selection);
    this.locationClick$.next(selection);
  }

  // ─── Async pipelines ───────────────────────────────────────────────

  /**
   * Debounced pipeline for henting av antall fra backend.
   * Brukes kun når cache ikke dekker behovet.
   */
  private setupCountsFetchPipeline(): void {
    this.fetchCounts$
      .pipe(
        switchMap(({ requests, extent }) => {
          const filter = this.locationFilter();

          // Hent antall for alle forespurte zoomnivåer sekvensielt
          const fetches = requests.map(({ dataZoomLevel, apiZoomLevel, visible }) =>
            this.fetchCountsForZoomLevel(dataZoomLevel, apiZoomLevel, extent, filter, visible),
          );

          return rxConcat(...fetches);
        }),
        takeUntil(this.destroy$),
      )
      .subscribe();
  }

  private fetchCountsForZoomLevel(
    dataZoomLevel: number,
    apiZoomLevel: number,
    extent: [number, number, number, number],
    filter: LocationSearchFilter,
    visible: boolean,
  ): Observable<void> {
    const cachedGeometries = this.geometryCacheByApiZoom.get(dataZoomLevel);
    const selectionKey = this.areaSelectionKey(filter);
    const generation = this.fetchGeneration;
    const requestHadAttributeFilters = this.hasActiveAttributeFilters();

    if (cachedGeometries) {
      const cacheKey = this.countsCacheKey(dataZoomLevel, selectionKey);
      const existingCache = this.countsCache.get(cacheKey);

      // defer: loadFetchStart skal kun kjøre når requesten faktisk starter, ikke når den bygges/køes i concat
      return defer(() => {
        if (visible) this.loadFetchStart();
        return this.areasService.getAreaCounts(dataZoomLevel, filter, existingCache?.etag ?? undefined).pipe(
          tap((response) => {
            if (!response.notModified && response.counts) {
              const countsMap = new Map(response.counts.map((c) => [c.fid, c.observationCount]));
              this.countsCache.set(cacheKey, {
                counts: countsMap,
                etag: response.etag,
              });
            } else if (existingCache && response.etag) {
              existingCache.etag = response.etag;
            }
            if (generation !== this.fetchGeneration) return;
            const counts = this.countsCache.get(cacheKey)?.counts ?? new Map();
            const merged = this.mergeCountsIntoAreas(cachedGeometries, counts, filter);
            const geojson = this.areasService.buildAreaGeoJson(merged, extent);
            this.applyGeoJsonToLayer(apiZoomLevel, geojson);
          }),
          rxMap(() => undefined as void),
          catchError((err: unknown) => {
            this.logger.error(`Failed to load area counts for zoom level ${dataZoomLevel}:`, 'MapComponent', err);
            return EMPTY;
          }),
          finalize(() => {
            if (visible) this.loadFetchEnd();
          }),
        );
      });
    }

    // Fallback: geometrier ikke i cache — hent alt
    const olZoom = dataZoomLevel === ApiZoomLevel.Municipalities ? ZoomConfig.ZOOM_COUNTIES_THRESHOLD : ZoomConfig.DEFAULT_ZOOM_LEVEL;

    return defer(() => {
      if (visible) this.loadFetchStart();
      return this.areasService.getAreaMarkers(olZoom, filter).pipe(
        tap((areas) => {
          if (selectionKey === this.EMPTY_SELECTION_KEY && !requestHadAttributeFilters) {
            this.geometryCacheByApiZoom.set(dataZoomLevel, areas);
          }
          const countsMap = this.countsFromAreas(areas);
          this.countsCache.set(this.countsCacheKey(dataZoomLevel, selectionKey), {
            counts: countsMap,
            etag: null,
          });
          if (generation !== this.fetchGeneration) return;
          const merged = this.mergeCountsIntoAreas(areas, countsMap, filter);
          const geojson = this.areasService.buildAreaGeoJson(merged, extent);
          this.applyGeoJsonToLayer(apiZoomLevel, geojson);
        }),
        rxMap(() => undefined as void),
        catchError((err: unknown) => {
          this.logger.error(`Failed to load area markers for zoom level ${dataZoomLevel}:`, 'MapComponent', err);
          return EMPTY;
        }),
        finalize(() => {
          if (visible) this.loadFetchEnd();
        }),
      );
    });
  }

  private setupLocationsFetchPipeline(): void {
    this.locationsFetch$
      .pipe(
        debounceTime(300),
        switchMap(({ extent, filter }) => {
          const generation = this.fetchGeneration;
          // The fetch counts as loaded once both points and polygons are drawn, and as complete only
          // if neither hit its limit.
          const underLimit: { points?: boolean; polygons?: boolean } = {};
          const recordCoverage = () => {
            if (underLimit.points === undefined || underLimit.polygons === undefined) return;
            this.lastLocationsCoverage = { filterKey: JSON.stringify(filter), extent, complete: underLimit.points && underLimit.polygons };
          };

          this.loadFetchStart();
          const locations$ = this.areasService.getLocations(extent, filter, ZoomConfig.MAX_LOCATIONS_PER_FETCH).pipe(
            tap((points) => {
              if (generation === this.fetchGeneration && this.applyLocationPoints(points)) {
                underLimit.points = points.length < ZoomConfig.MAX_LOCATIONS_PER_FETCH;
                recordCoverage();
              }
            }),
            catchError((err: unknown) => {
              this.logger.error('Failed to load location points:', 'MapComponent', err);
              return EMPTY;
            }),
            finalize(() => this.loadFetchEnd()),
          );

          this.loadFetchStart();
          const polygons$ = this.areasService.getLocationPolygons(extent, filter, ZoomConfig.MAX_POLYGONS_PER_FETCH).pipe(
            tap(({ geojson, count }) => {
              if (this.mapVisible && generation === this.fetchGeneration) {
                this.clearMarkerHover();
                this.map.updateGeoJSONLayer(MAP_CONSTANTS.LOCATION_POLYGONS_LAYER_ID, geojson, { mode: 'replace' });
                this.markPolygonLocationPoints();
                this.locationLayersChanged();
                this.redrawLocationStyles();
                underLimit.polygons = count < ZoomConfig.MAX_POLYGONS_PER_FETCH;
                recordCoverage();
              }
            }),
            catchError((err: unknown) => {
              this.logger.error('Failed to load location polygons:', 'MapComponent', err);
              return EMPTY;
            }),
            finalize(() => this.loadFetchEnd()),
          );

          return merge(locations$, polygons$);
        }),
        takeUntil(this.destroy$),
      )
      .subscribe();
  }

  private locationsFetch$ = new Subject<{ extent: [number, number, number, number]; filter: LocationSearchFilter }>();

  private lastLocationsCoverage: { filterKey: string; extent: [number, number, number, number]; complete: boolean } | null = null;

  private emitLocationsFetch(extent: [number, number, number, number], filter: LocationSearchFilter): void {
    this.locationsFetch$.next({ extent, filter });
  }

  private fetchLocationsIfNeeded(extent: [number, number, number, number], filter: LocationSearchFilter): void {
    const coverage = this.lastLocationsCoverage;
    const sameFilter = coverage?.filterKey === JSON.stringify(filter);
    // A capped result for a larger extent can be missing locations inside a smaller one.
    if (
      coverage?.complete &&
      sameFilter &&
      extent[0] >= coverage.extent[0] &&
      extent[1] >= coverage.extent[1] &&
      extent[2] <= coverage.extent[2] &&
      extent[3] <= coverage.extent[3]
    ) {
      return;
    }
    // A capped result would only spread the same number of points over a larger area.
    const margin = sameFilter && !coverage.complete ? 0 : ZoomConfig.LOCATIONS_FETCH_MARGIN;
    const [minX, minY, maxX, maxY] = extent;
    const dx = (maxX - minX) * margin;
    const dy = (maxY - minY) * margin;
    this.emitLocationsFetch([minX - dx, minY - dy, maxX + dx, maxY + dy], filter);
  }

  private setupLocationCountPipeline(): void {
    this.locationCountFetch$
      .pipe(
        debounceTime(200),
        switchMap((filter) =>
          this.areasService.getLocationCount(filter).pipe(
            rxMap((result) => ({ filter, result })),
            catchError((err: unknown) => {
              this.logger.error('Failed to fetch location count:', 'MapComponent', err);
              if (JSON.stringify(filter) === JSON.stringify(this.locationFilter())) {
                this.locationCountPending = false;
                this.locationCountResult.set(null);
                this.rebuildAllLayers();
              }
              return EMPTY;
            }),
          ),
        ),
        takeUntil(this.destroy$),
      )
      .subscribe(({ filter, result }) => {
        if (JSON.stringify(filter) !== JSON.stringify(this.locationFilter())) return;
        this.locationCountPending = false;
        this.locationCountResult.set(result);
        this.rebuildAllLayers();
      });
  }

  // ─── Prefetch ──────────────────────────────────────────────────────

  private prefetchAreaGeometries(): void {
    this.areasService
      .getAreaMarkers(ZoomConfig.DEFAULT_ZOOM_LEVEL)
      .pipe(
        tap((areas) => {
          this.seedCountsFromGeometries(ApiZoomLevel.Counties, areas);
          this.rebuildAllLayers();
        }),
        switchMap(() =>
          this.areasService.getAreaMarkers(ZoomConfig.ZOOM_COUNTIES_THRESHOLD).pipe(
            tap((areas) => {
              this.seedCountsFromGeometries(ApiZoomLevel.Municipalities, areas);
              this.rebuildAllLayers();
            }),
          ),
        ),
        catchError((err: unknown) => {
          this.logger.error('Failed to prefetch area geometries:', 'MapComponent', err);
          return EMPTY;
        }),
        takeUntil(this.destroy$),
      )
      .subscribe();
  }

  /**
   * Lagrer prefetchede geometrier, og antallene som følger med dem.
   * Antallene fra prefetch er ufiltrerte, så de brukes kun når ingen attributtfiltre
   * er aktive i det svaret kommer inn — ellers hentes riktige antall via fetchCounts$.
   */
  private seedCountsFromGeometries(apiZoomLevel: number, areas: AreaMarkerDto[]): void {
    this.geometryCacheByApiZoom.set(apiZoomLevel, areas);

    if (this.hasActiveAttributeFilters()) return;

    this.countsCache.set(this.countsCacheKey(apiZoomLevel, this.EMPTY_SELECTION_KEY), {
      counts: this.countsFromAreas(areas),
      etag: null,
    });
  }

  // ─── Helpers ───────────────────────────────────────────────────────

  private readonly EMPTY_SELECTION_KEY = JSON.stringify([[], [], []]);

  /**
   * Nøkkel som identifiserer hvilket områdevalg et sett med antall gjelder for.
   * Brukes til å avgjøre om cachede antall fortsatt er gyldige.
   */
  private areaSelectionKey(filter: LocationSearchFilter): string {
    return JSON.stringify([
      [...(filter.countyIds ?? [])].sort(),
      [...(filter.municipalityIds ?? [])].sort(),
      [...(filter.oceanAreaIds ?? [])].sort(),
    ]);
  }

  private countsCacheKey(zoomLevel: number, selectionKey: string): string {
    return `${zoomLevel}_${selectionKey}_${JSON.stringify(this.attributeFilter())}`;
  }

  private filterCachedAreasBySelection(areas: AreaMarkerDto[], filter: LocationSearchFilter): AreaMarkerDto[] {
    const countyFids = new Set(filter.countyIds ?? []);
    const municipalityFids = new Set(filter.municipalityIds ?? []);
    const oceanAreaFids = new Set(filter.oceanAreaIds ?? []);

    // Matrikkelenheter OR-es med områdene, så treff kan ligge utenfor de valgte områdene.
    // The same goes for protected and historical areas.
    if (filter.cadastralUnitIds?.length || filter.restrictedAreaIds?.length || filter.historicalAreaIds?.length) return areas;

    if (countyFids.size === 0 && municipalityFids.size === 0 && oceanAreaFids.size === 0) {
      return areas;
    }

    return areas.filter(
      (a) =>
        a.fid != null &&
        (countyFids.has(a.fid) ||
          municipalityFids.has(a.fid) ||
          oceanAreaFids.has(a.fid) ||
          (a.parentFid != null && countyFids.has(a.parentFid))),
    );
  }

  /**
   * Slår sammen geometrier og antall, og avgjør hvilke områder som skal tegnes.
   *
   * Regel: et område vises når det har treff, eller når det er eksplisitt valgt av brukeren.
   * Valgte områder uten treff vises med "0" slik at brukeren ser at valget ga null resultater.
   */
  private mergeCountsIntoAreas(areas: AreaMarkerDto[], counts: Map<string, number>, filter: LocationSearchFilter): AreaMarkerDto[] {
    const selectedFids = new Set([...(filter.countyIds ?? []), ...(filter.municipalityIds ?? []), ...(filter.oceanAreaIds ?? [])]);

    return this.filterCachedAreasBySelection(areas, filter)
      .map((a) => ({ ...a, observationCount: (a.fid != null ? counts.get(a.fid) : undefined) ?? 0 }))
      .filter((a) => (a.observationCount ?? 0) > 0 || (a.fid != null && selectedFids.has(a.fid)));
  }

  /**
   * Bruker de forhåndsberegnede antallene som følger med geometriene.
   */
  private countsFromAreas(areas: AreaMarkerDto[]): Map<string, number> {
    const counts = new Map<string, number>();
    for (const a of areas) {
      if (a.fid != null) counts.set(a.fid, a.observationCount ?? 0);
    }
    return counts;
  }

  private updateSelectedAreaOverlays(): void {
    if (!this.map || !this.mapVisible) return;

    const { countyIds, municipalityIds } = this.areaService.resolvedAreaFilter();
    const selectedOceanAreaFids = this.filterState.selectedOceanAreaIds();

    const countyAreas = this.geometryCacheByApiZoom.get(ApiZoomLevel.Counties) ?? [];
    const municipalityAreas = this.geometryCacheByApiZoom.get(ApiZoomLevel.Municipalities) ?? [];
    const zoom = this.map.getCamera().zoom ?? ZoomConfig.DEFAULT_ZOOM_LEVEL;
    const showLocations = this.locationsAtAllZooms() || ZoomConfig.getApiZoomLevel(zoom) === ApiZoomLevel.LocationPoints;
    const boundaryAreas = showLocations
      ? [...new Map(
          [...countyAreas, ...municipalityAreas]
            .filter(
              (area) =>
                (area.areaTypeId === AreaTypeId.OceanArea || area.areaTypeId === AreaTypeId.SvalbardBjørnøyaAndJanMayen) &&
                area.fid != null,
            )
            .map((area) => [area.fid!, area]),
        ).values()]
      : [];

    const parentCountyFids =
      municipalityIds.length > 0
        ? [
            ...new Set(
              municipalityAreas
                .filter((a) => a.fid != null && municipalityIds.includes(a.fid))
                .map((a) => a.parentFid)
                .filter((fid): fid is string => fid != null),
            ),
          ]
        : [];

    const countyLevelFids = [...new Set([...countyIds, ...selectedOceanAreaFids, ...parentCountyFids])];
    const countyAreaFids = new Set(countyAreas.map((area) => area.fid).filter((fid): fid is string => fid != null));
    const countyLevelAreas = [
      ...countyAreas,
      ...municipalityAreas.filter(
        (area) => area.fid != null && selectedOceanAreaFids.includes(area.fid) && !countyAreaFids.has(area.fid),
      ),
    ];
    const countyFeatures = this.areasService.buildOverlayFeatures(countyLevelAreas, countyLevelFids);
    const municipalityFeatures = this.areasService.buildOverlayFeatures(municipalityAreas, municipalityIds);
    const selectedAreaFids = new Set([...countyLevelFids, ...municipalityIds]);
    const boundaryFeatures = boundaryAreas
      .filter((area) => area.fid != null && !selectedAreaFids.has(area.fid))
      .flatMap((area) => {
        const cached = this.boundaryOverlayFeatureCache.get(area);
        if (cached) return cached;
        const features = this.areasService.buildOverlayFeatures([area], [area.fid!], 1.5);
        this.boundaryOverlayFeatureCache.set(area, features);
        return features;
      });
    const combined = JSON.stringify({
      type: 'FeatureCollection',
      features: [...countyFeatures, ...municipalityFeatures, ...boundaryFeatures, ...this.cadastralUnitFeatures(), ...this.restrictedAreaFeatures()],
    });

    // Runs on every camera move, and redrawing a large protected area is slow.
    if (combined === this.selectedAreaOverlay) return;
    this.selectedAreaOverlay = combined;
    this.map.updateGeoJSONLayer(MAP_CONSTANTS.SELECTED_AREAS_OVERLAY_ID, combined, { mode: 'replace' });
  }

  private applyGeoJsonToLayer(apiZoomLevel: number, geojson: string): void {
    // Don't render while the map is hidden — layers are rebuilt from cache
    // when the map becomes visible again (see setupVisibilityObserver).
    if (!this.map || !this.mapVisible) return;

    this.clearMarkerHover();
    const layerId = apiZoomLevel >= ApiZoomLevel.Municipalities ? MAP_CONSTANTS.MUNICIPALITIES_LAYER_ID : MAP_CONSTANTS.COUNTIES_LAYER_ID;
    this.map.updateGeoJSONLayer(layerId, geojson, { mode: 'replace' });
  }

  // Bypasses updateGeoJSONLayer: serializing and reparsing tens of thousands of points as GeoJSON is slow.
  /** Returns false when the points weren't drawn, so the fetch must not count as loaded. */
  private applyLocationPoints(points: LocationPoint[]): boolean {
    if (!this.map || !this.mapVisible) return false;

    this.clearMarkerHover();
    const pointSource = this.locationPoints().source;
    if (!pointSource) return false;

    const toView = getTransform('EPSG:4326', this.zoomControl?.getMap()?.getView().getProjection() ?? MAP_CONFIG.projection);
    const polygonIds = this.drawnPolygonIds();
    const features = points.map(({ id, longitude, latitude, observationCount, registrationStatus }) => {
      const geometry = new Point(toView([longitude, latitude]));
      const feature = new Feature({ geometry, id, observationCount, registrationStatus, isPolygon: polygonIds.has(id) });
      feature.setId(id);
      return feature;
    });
    pointSource.clear(true);
    pointSource.addFeatures(features);
    this.locationLayersChanged();
    this.refreshLocationHighlights();
    return true;
  }

  onIconClick(iconName: string): void {
    if (!iconName.startsWith(MAP_CONSTANTS.MAP_TYPE_PREFIX)) {
      return;
    }
    const layerId = iconName.slice(MAP_CONSTANTS.MAP_TYPE_PREFIX.length);
    if (!this.map || !layerId) return;
    this.map.setLayerVisibility(layerId, true);
  }

  private scaleDenominatorToResolution(scaleDenominator: number): number {
    return scaleDenominator * MAP_CONSTANTS.OGC_PIXEL_SIZE_METERS;
  }

  onMapToolbarMenuItemChange({ layer, visible }: MapToolbarMenuItemChange): void {
    const existing = this.mapOverlayLayers.get(layer.id);
    if (existing) {
      existing.setVisible(visible);
      if (visible) {
        existing.getSource()?.refresh();
      } else {
        // Clear failure flag and cancel pending refresh when hiding
        this.mapLayerService.setLayerFailed(layer.id, false);
        this.cancelRefreshAfterCooldown(layer.id);
      }
      return;
    }

    if (!visible || !this.map || layer.type.toLowerCase() !== 'wms') return;

    const params = {
      LAYERS: layer.layers ?? undefined,
      FORMAT: layer.format ?? 'image/png',
      VERSION: layer.version ?? '1.3.0',
    };
    const useSingleImage = layer.useSingleImage;

    const commonOptions = {
      opacity: Math.max(0, Math.min(1, layer.opacity)),
      minResolution:
        layer.minScaleDenominator != null ? this.scaleDenominatorToResolution(layer.minScaleDenominator) : undefined,
      maxResolution:
        layer.maxScaleDenominator != null ? this.scaleDenominatorToResolution(layer.maxScaleDenominator) : undefined,
    };

    const overlay = useSingleImage
      ? new ImageLayer({
        ...commonOptions,
        source: new ImageWMS({
          url: layer.url,
          params,
          attributions: layer.attribution ?? undefined,
        }),
      })
      : new TileLayer({
        ...commonOptions,
        source: new TileWMS({
          url: layer.url,
          params,
          attributions: layer.attribution ?? undefined,
          tileLoadFunction: this.loadTile,
        }),
      });

    const markFailedIfVisible = () => {
      if (overlay.getVisible()) {
        this.mapLayerService.setLayerFailed(layer.id, true);
        this.scheduleRefreshAfterCooldown(layer);
      }
    };

    const markLoadedIfVisible = () => {
      if (!overlay.getVisible()) return;
      this.mapLayerService.setLayerFailed(layer.id, false);
      this.cancelRefreshAfterCooldown(layer.id);
    };

    const source = overlay.getSource();
    if (useSingleImage) {
      const imageSource = source as ImageWMS;
      // OpenLayers also reports results for images that a newer request has replaced.
      let latestImage: ImageWrapper | undefined;
      this.mapOverlayLoadKeys.push(
        imageSource.on('imageloadstart', (event) => {
          latestImage = event.image;
        }),
        imageSource.on('imageloaderror', (event) => {
          if (event.image === latestImage) markFailedIfVisible();
        }),
        imageSource.on('imageloadend', (event) => {
          if (event.image === latestImage) markLoadedIfVisible();
        }),
      );
    } else {
      this.mapOverlayLoadKeys.push((source as TileWMS).on('tileloaderror', markFailedIfVisible));
    }

    this.mapOverlayLayers.set(layer.id, overlay);
    const order = this.mapLayerService.ensureLayerActivationOrder(layer.id);
    // Holder kartlagene mellom z-indeks 10 og 11, under observasjonene.
    const zIndex = 10 + order / (order + 1);
    this.map.adoptLayer(`backend-map-layer-${layer.id}`, overlay, { role: 'overlay', zIndex });
  }

  private cancelRefreshAfterCooldown(layerId: number): void {
    const timer = this.mapOverlayRefreshTimers.get(layerId);
    if (timer === undefined) return;
    clearTimeout(timer);
    this.mapOverlayRefreshTimers.delete(layerId);
  }

  private scheduleRefreshAfterCooldown(layer: MapLayerDto): void {
    this.cancelRefreshAfterCooldown(layer.id);

    const retryDelayMs = Math.max(0, layer.retryAfterSeconds) * 1000;
    if (retryDelayMs === 0) return;

    const timer = setTimeout(() => {
      const overlay = this.mapOverlayLayers.get(layer.id);
      if (overlay && overlay.getVisible()) {
        overlay.getSource()?.refresh();
      }
      this.mapOverlayRefreshTimers.delete(layer.id);
    }, retryDelayMs);

    this.mapOverlayRefreshTimers.set(layer.id, timer);
  }

  private setupCustomAreaDraw(): void {
    if (!this.featureStyles) return;
    this.customAreaDraw = new CustomAreaDraw(
      this.map,
      () => this.zoomControl?.getMap()?.getView().getProjection().getCode() ?? MAP_CONFIG.projection,
      { normal: this.featureStyles.customArea(), rejected: this.featureStyles.customArea(true) },
      {
        areaChanged: (wkt) => this.customAreaDrawing.submit(wkt),
        pointCountChanged: (count) => this.customAreaDrawing.setPointCount(count),
        drawingStopped: () => this.customAreaDrawing.stopped(),
      },
    );
    const rejected = this.customAreaDrawing.rejected();
    this.customAreaDraw.show(rejected?.wkt ?? this.filterState.customAreaWkt(), rejected !== null);
  }

  private cleanup(): void {
    clearTimeout(this.initializationTimer);
    this.initializationTimer = undefined;
    this.mapReady = false;
    this.activeObservationPoint = null;
    this.destroy$.next();
    this.destroy$.complete();
    this.visibilityObserver?.disconnect();
    if (this.markerCursorKey) unByKey(this.markerCursorKey);
    if (this.markerMoveStartKey) unByKey(this.markerMoveStartKey);
    this.markerViewport?.removeEventListener('pointerleave', this.clearMarkerHover);
    this.clearMarkerHover();
    this.featureStyles = undefined;
    this.geolocationControl?.dispose();
    this.geometryCacheByApiZoom.clear();
    this.countsCache.clear();
    unByKey(this.mapOverlayLoadKeys);
    this.mapOverlayLoadKeys.length = 0;
    for (const [, timer] of this.mapOverlayRefreshTimers) {
      clearTimeout(timer);
    }
    for (const layerId of this.mapOverlayLayers.keys()) this.mapLayerService.setLayerFailed(layerId, false);
    this.mapOverlayLayers.clear();
    this.disposeWebglLocationsLayer();
    this.customAreaDraw?.dispose();
    this.customAreaDraw = undefined;
    this.customAreaDrawing.stopped();
    this.map?.destroy?.();
  }

  ngOnDestroy(): void {
    this.cleanup();
  }
}
