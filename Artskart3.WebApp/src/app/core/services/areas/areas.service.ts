/**
 * Areas API Service
 * Fetches area data from backend API and converts to map-ready format
 *
 * Zoom Level Strategy:
 * - Zoom 0-8: API zoom level 1 (counties + broad sea areas)
 * - Zoom 9-12: API zoom level 2 (municipalities + detailed sea areas)
 * - Zoom > 12: Calls locations route instead of area observations
 */

import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { map } from 'rxjs/operators';
import { AreaMarkerFeature, LocationPolygonDto } from '@shared/models/area/area-marker.model';
import { AreaMarkerDto, CadastralUnitDto, HiddenObservationFilter, LocationCountResult, RestrictedAreaOutlineDto } from '@shared/types/api.types';
import { AbbreviateNumberHelper } from '@shared/helpers/number/abbreviate-number.helper';
import { ZoomConfig } from '@shared/helpers/zoom/zoom-config';
import { RegistrationStatus, registrationStatusFromId } from '@shared/helpers/registration-status/registration-status';
import { ApiClientService } from '../api-client.service';
import { LoggingService } from '@shared/logging.service';
import { ValidationService } from '../validation.service';
import { ApiMessages } from '@core/constants/api-messages';
import { LanguageService } from '@shared/services/languages/language.service';

interface ParsedGeometry {
  type: 'Polygon' | 'MultiPolygon';
  coordinates: number[][][] | number[][][][];
}

/**
 * Parser én koordinatring fra WKT-format til tallpar.
 * @example "1 2, 3 4, 5 6, 1 2" => [[1, 2], [3, 4], [5, 6], [1, 2]]
 */
function parseRing(ringStr: string): number[][] | null {
  const points = ringStr.split(',').map((p) => p.trim());
  const coordinates = points
    .map((point) => {
      const nums = point.split(/\s+/).map((n) => parseFloat(n));
      if (nums.length !== 2 || isNaN(nums[0]) || isNaN(nums[1])) {
        return null;
      }
      return [nums[0], nums[1]] as [number, number];
    })
    .filter((p): p is [number, number] => p !== null);

  if (coordinates.length < 3) return null;
  return coordinates;
}

/**
 * Parser WKT POLYGON og MULTIPOLYGON til GeoJSON-geometri.
 * @example "POLYGON ((1 2, 3 4, 5 6, 1 2))" => { type: 'Polygon', coordinates: [[[1,2],[3,4],[5,6],[1,2]]] }
 * @example "MULTIPOLYGON (((1 2, 3 4, 5 6, 1 2)),((7 8, 9 10, 11 12, 7 8)))" =>
 *   { type: 'MultiPolygon', coordinates: [[[[1,2],[3,4],[5,6],[1,2]]],[[[7,8],[9,10],[11,12],[7,8]]]] }
 */
function parseWkt(wkt: string | null | undefined): ParsedGeometry | null {
  if (!wkt) return null;

  try {
    // Sjekk MULTIPOLYGON først (inneholder "POLYGON" som delstreng)
    if (/MULTIPOLYGON/i.test(wkt)) {
      const multiMatch = wkt.match(/MULTIPOLYGON\s*\(\(\(([\s\S]*)\)\)\)/i);
      if (!multiMatch) return null;

      const polygonStrings = multiMatch[1].split(/\)\)\s*,\s*\(\(/);
      const polygons: number[][][][] = [];

      for (const polyStr of polygonStrings) {
        const ringStrings = polyStr.split(/\)\s*,\s*\(/);
        const rings: number[][][] = [];
        for (const ringStr of ringStrings) {
          const ring = parseRing(ringStr);
          if (ring) rings.push(ring);
        }
        if (rings.length > 0) polygons.push(rings);
      }

      if (polygons.length === 0) return null;
      return { type: 'MultiPolygon', coordinates: polygons };
    }

    // Standard POLYGON
    const polyMatch = wkt.match(/POLYGON\s*\(\(([\s\S]*)\)\)/i);
    if (!polyMatch) return null;

    const ringStrings = polyMatch[1].split(/\)\s*,\s*\(/);
    const rings: number[][][] = [];
    for (const ringStr of ringStrings) {
      const ring = parseRing(ringStr);
      if (ring) rings.push(ring);
    }

    if (rings.length === 0) return null;
    return { type: 'Polygon', coordinates: rings };
  } catch {
    return null;
  }
}

/**
 * Klipper en polygonring mot et rektangulært extent (Sutherland-Hodgman).
 * Returnerer den klipte ringen, eller tom array hvis ingenting er synlig.
 */
function clipRingToExtent(ring: number[][], extent: [number, number, number, number]): number[][] {
  let output = ring;

  const edges: { inside: (p: number[]) => boolean; intersect: (a: number[], b: number[]) => number[] }[] = [
    {
      // Venstre (x >= minX)
      inside: (p) => p[0] >= extent[0],
      intersect: (a, b) => {
        const t = (extent[0] - a[0]) / (b[0] - a[0]);
        return [extent[0], a[1] + t * (b[1] - a[1])];
      },
    },
    {
      // Høyre (x <= maxX)
      inside: (p) => p[0] <= extent[2],
      intersect: (a, b) => {
        const t = (extent[2] - a[0]) / (b[0] - a[0]);
        return [extent[2], a[1] + t * (b[1] - a[1])];
      },
    },
    {
      // Bunn (y >= minY)
      inside: (p) => p[1] >= extent[1],
      intersect: (a, b) => {
        const t = (extent[1] - a[1]) / (b[1] - a[1]);
        return [a[0] + t * (b[0] - a[0]), extent[1]];
      },
    },
    {
      // Topp (y <= maxY)
      inside: (p) => p[1] <= extent[3],
      intersect: (a, b) => {
        const t = (extent[3] - a[1]) / (b[1] - a[1]);
        return [a[0] + t * (b[0] - a[0]), extent[3]];
      },
    },
  ];

  for (const edge of edges) {
    if (output.length === 0) break;
    const input = output;
    output = [];
    for (let i = 0; i < input.length; i++) {
      const current = input[i];
      const previous = input[(i + input.length - 1) % input.length];
      if (edge.inside(current)) {
        if (!edge.inside(previous)) {
          output.push(edge.intersect(previous, current));
        }
        output.push(current);
      } else if (edge.inside(previous)) {
        output.push(edge.intersect(previous, current));
      }
    }
  }

  return output;
}

/**
 * Beregner arealet og centroid for en enkel polygonring (shoelace-formelen).
 * Returnerer [signertAreal, cx, cy]. Areal er negativt for klokkeretning.
 */
function ringAreaAndCentroid(ring: number[][]): { area: number; cx: number; cy: number } | null {
  if (ring.length < 3) return null;
  let area = 0,
    cx = 0,
    cy = 0;
  for (let i = 0; i < ring.length; i++) {
    const j = (i + 1) % ring.length;
    const cross = ring[i][0] * ring[j][1] - ring[j][0] * ring[i][1];
    area += cross;
    cx += (ring[i][0] + ring[j][0]) * cross;
    cy += (ring[i][1] + ring[j][1]) * cross;
  }
  area /= 2;
  if (Math.abs(area) < 1e-10) return null;
  return { area: Math.abs(area), cx: cx / (6 * area), cy: cy / (6 * area) };
}

/**
 * Ray-casting punkt-i-polygon-test.
 */
function pointInRing(point: [number, number], ring: number[][]): boolean {
  let inside = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const [xi, yi] = ring[i];
    const [xj, yj] = ring[j];
    if (yi > point[1] !== yj > point[1] && point[0] < ((xj - xi) * (point[1] - yi)) / (yj - yi) + xi) {
      inside = !inside;
    }
  }
  return inside;
}

/**
 * Sikrer at et punkt ligger innenfor en polygonring.
 * Prøver først midtpunkter mellom punktet og hjørnene,
 * deretter midtpunktet av den lengste kanten som fallback.
 */
function ensureInsideRing(point: [number, number], ring: number[][]): [number, number] {
  if (pointInRing(point, ring)) return point;

  let bestPoint: [number, number] | null = null;
  let bestDistSq = Infinity;

  for (const vertex of ring) {
    const mid: [number, number] = [(point[0] + vertex[0]) / 2, (point[1] + vertex[1]) / 2];
    if (pointInRing(mid, ring)) {
      const distSq = (mid[0] - point[0]) ** 2 + (mid[1] - point[1]) ** 2;
      if (distSq < bestDistSq) {
        bestDistSq = distSq;
        bestPoint = mid;
      }
    }
  }

  if (bestPoint) return bestPoint;

  // Siste utvei: midtpunkt av lengste kant
  let longestLenSq = 0;
  let fallback: [number, number] = [ring[0][0], ring[0][1]];
  for (let i = 0; i < ring.length; i++) {
    const j = (i + 1) % ring.length;
    const lenSq = (ring[j][0] - ring[i][0]) ** 2 + (ring[j][1] - ring[i][1]) ** 2;
    if (lenSq > longestLenSq) {
      longestLenSq = lenSq;
      fallback = [(ring[i][0] + ring[j][0]) / 2, (ring[i][1] + ring[j][1]) / 2];
    }
  }
  return fallback;
}

/**
 * Beregner arealvektet centroid av den synlige delen av et polygon/multipolygon
 * klippet mot kartutsnittet. Garanterer at resultatet ligger innenfor
 * en av de klipte polygondelene.
 */
function calculateClippedCentroid(parsed: ParsedGeometry, extent: [number, number, number, number]): [number, number] | null {
  const polygons = parsed.type === 'MultiPolygon' ? (parsed.coordinates as number[][][][]) : [parsed.coordinates as number[][][]];

  const clippedParts: { ring: number[][]; area: number; cx: number; cy: number }[] = [];

  for (const polygon of polygons) {
    const clipped = clipRingToExtent(polygon[0], extent);
    const result = ringAreaAndCentroid(clipped);
    if (!result) continue;
    clippedParts.push({ ring: clipped, ...result });
  }

  if (clippedParts.length === 0) return null;

  // Arealvektet centroid
  let totalArea = 0,
    weightedX = 0,
    weightedY = 0;
  for (const part of clippedParts) {
    totalArea += part.area;
    weightedX += part.cx * part.area;
    weightedY += part.cy * part.area;
  }
  const centroid: [number, number] = [weightedX / totalArea, weightedY / totalArea];

  // Bruk centroid direkte hvis den er innenfor en av de klipte polygonene
  for (const part of clippedParts) {
    if (pointInRing(centroid, part.ring)) return centroid;
  }

  // Ellers: bruk centroid av den største synlige delen, sikret innenfor
  const largest = clippedParts.reduce((a, b) => (a.area > b.area ? a : b));
  return ensureInsideRing([largest.cx, largest.cy], largest.ring);
}

export interface AreaCountDto {
  fid: string;
  observationCount: number;
}

export interface LocationSearchFilter {
  categoryIds?: number[];
  organizationIds?: number[];
  behaviorIds?: number[];
  basisOfRecordIds?: number[];
  registrationStatusId?: number | null;
  taxonGroupIds?: number[];
  taxonIds?: number[];
  includeDescendantTaxa?: boolean;
  countyIds?: string[];
  municipalityIds?: string[];
  restrictedAreaIds?: string[];
  oceanAreaIds?: string[];
  cadastralUnitIds?: string[];
  historicalAreaIds?: number[];
  customAreaWkt?: string;
  coordinatePrecisionFrom?: number | null;
  coordinatePrecisionTo?: number | null;
  periodFrom?: number | null;
  periodTo?: number | null;
  // Sendes som ID-er. Fritekstsoeket skjer i typeahead-endepunktene, ikke her.
  datasetOrgIds?: number[];
  excludeDatasets?: boolean;
  projectOrgIds?: number[];
  observationIds?: number[] | null;
  withImages?: boolean | null;
  changedByAnnotation?: boolean | null;
  hiddenObservations?: HiddenObservationFilter;
  sensitive?: boolean | null;
  // true = usikker artsbestemmelse, true = innfoert forekomst. Backend stoetter
  // begge; sidebaren har ennaa ingen kontroll som setter dem.
  uncertainIdentification?: boolean | null;
  introduced?: boolean | null;
  periodMonths?: number[] | null;
}

/** Coordinates in EPSG:4326. */
export interface LocationPoint {
  id: number;
  longitude: number;
  latitude: number;
  observationCount: number;
  registrationStatus: RegistrationStatus;
}

@Injectable({
  providedIn: 'root',
})
export class AreasService {
  private static readonly SERVICE_NAME = 'AreasService';

  private readonly apiClientService: ApiClientService = inject(ApiClientService);
  private readonly loggerService: LoggingService = inject(LoggingService);
  private readonly validationService: ValidationService = inject(ValidationService);
  private readonly languageService: LanguageService = inject(LanguageService);

  private readonly areasBaseEndpoint = '/api/Search/AreaMarkers';
  private readonly areaCountsEndpoint = '/api/Search/AreaCounts';
  private readonly locationsEndpoint = '/api/Search/Locations';
  private readonly locationPolygonsEndpoint = '/api/Search/LocationPolygons';
  private readonly locationCountEndpoint = '/api/Search/LocationCount';

  getLocationCount(filter?: LocationSearchFilter): Observable<LocationCountResult> {
    return this.apiClientService.postJson<LocationCountResult>(this.locationCountEndpoint, this.buildFilterBody(filter));
  }

  /**
   * Henter områdemarkører fra API for gitt zoomnivå.
   * @param filter Valgfritt søkefilter — brukes til dynamisk telling av observasjoner per område
   */
  getAreaMarkers(openLayerZoom: number, filter?: LocationSearchFilter): Observable<AreaMarkerDto[]> {
    const validation = this.validationService.validateZoomLevel(openLayerZoom);
    if (!validation.valid) {
      throw new Error(validation.error || ApiMessages.Errors.InvalidParameters);
    }

    const apiZoomLevel = ZoomConfig.getApiZoomLevel(validation.normalized!);
    const body = this.buildFilterBody(filter);

    return this.apiClientService.postJson<AreaMarkerDto[]>(`${this.areasBaseEndpoint}?zoomLevel=${apiZoomLevel}`, body).pipe(
      map((areas) => {
        this.loggerService.debug(
          `Retrieved ${Array.isArray(areas) ? areas.length : 0} areas for zoom level ${apiZoomLevel}`,
          AreasService.SERVICE_NAME,
        );
        return Array.isArray(areas) ? areas : [];
      }),
    );
  }

  /**
   * Henter lokasjonspunkter fra API (kompakt format).
   * @param extent Kartutsnitt [minX, minY, maxX, maxY] i EPSG:25833
   * @param filter Valgfritt søkefilter for lokasjoner
   * @param maxResults Maks antall lokasjoner, de med flest observasjoner først. API-ets standard brukes når den ikke er satt.
   */
  getLocations(
    extent?: [number, number, number, number],
    filter?: LocationSearchFilter,
    maxResults?: number,
  ): Observable<LocationPoint[]> {
    const body = this.buildFilterBody(filter, extent);
    if (maxResults != null) body['maxResults'] = maxResults;

    return this.apiClientService.postJson<string>(this.locationsEndpoint, body, { responseType: 'text' }).pipe(
      map((responseText: string) => {
        const parsed = this.apiClientService.parseJsonResponse<{ locations: unknown[] }>(responseText, AreasService.SERVICE_NAME);
        const points = this.parseCompactLocations(parsed);
        this.loggerService.debug(`Retrieved ${points.length} locations`, AreasService.SERVICE_NAME);
        return points;
      }),
    );
  }

  /**
   * Fetches location polygon geometries as a GeoJSON FeatureCollection string, with the number of
   * polygons the API returned so callers can tell whether the result hit `maxResults`.
   */
  getLocationPolygons(
    extent?: [number, number, number, number],
    filter?: LocationSearchFilter,
    maxResults?: number,
  ): Observable<{ geojson: string; count: number }> {
    const body = this.buildFilterBody(filter, extent);
    if (maxResults != null) body['maxResults'] = maxResults;

    return this.apiClientService.postJson<LocationPolygonDto[]>(this.locationPolygonsEndpoint, body).pipe(
      map((polygons) => {
        if (!Array.isArray(polygons)) {
          return { geojson: JSON.stringify({ type: 'FeatureCollection', features: [] }), count: 0 };
        }

        const features = polygons.map((p) => this.createPolygonFeature(p)).filter((f): f is AreaMarkerFeature => f !== null);

        this.loggerService.debug(`Retrieved ${features.length} location polygon features`, AreasService.SERVICE_NAME);
        return { geojson: JSON.stringify({ type: 'FeatureCollection', features }), count: polygons.length };
      }),
    );
  }

  private createPolygonFeature(dto: LocationPolygonDto): AreaMarkerFeature | null {
    const parsed = parseWkt(dto.wktPolygon);
    if (!parsed) return null;

    const count = dto.observationCount ?? 0;
    return {
      type: 'Feature',
      id: dto.locationId,
      geometry: { type: parsed.type, coordinates: parsed.coordinates },
      properties: {
        id: dto.locationId,
        name: dto.locality ?? `Location ${dto.locationId}`,
        observationCount: count,
        observationCountDisplay: count > 0 ? AbbreviateNumberHelper.format(count, this.languageService.getLanguage()) : '',
        isPolygon: true,
        isSensitive: dto.isSensitive === true,
      },
    };
  }

  /**
   * Henter observasjonsantall per område uten geometri, med ETag-støtte.
   */
  getAreaCounts(
    apiZoomLevel: number,
    filter?: LocationSearchFilter,
    etag?: string,
  ): Observable<{ counts: AreaCountDto[] | null; etag: string | null; notModified: boolean }> {
    const body = this.buildFilterBody(filter);

    return this.apiClientService.postJsonWithETag<AreaCountDto[]>(`${this.areaCountsEndpoint}?zoomLevel=${apiZoomLevel}`, body, etag).pipe(
      map((response) => ({
        counts: response.body ?? null,
        etag: response.etag,
        notModified: response.notModified,
      })),
    );
  }

  /**
   * Bygger GeoJSON-features med kun polygon-omriss for valgte områder (ingen centroid-markører).
   */
  buildOverlayFeatures(areas: AreaMarkerDto[], selectedFids: string[], strokeWidth = 4): unknown[] {
    if (!selectedFids.length || !areas.length) return [];

    const fidSet = new Set(selectedFids);
    return areas
      .filter((area) => area.fid && fidSet.has(area.fid))
      .flatMap((area) => this.buildOutlineFeature(area.wktsPolygon, { id: area.id, name: area.name, fid: area.fid }, strokeWidth) ?? []);
  }

  buildCadastralUnitOverlayFeatures(cadastralUnits: CadastralUnitDto[]): unknown[] {
    return cadastralUnits.flatMap((unit) => this.buildOutlineFeature(unit.wktPolygon, { name: unit.id, fid: unit.id }, 4) ?? []);
  }

  buildRestrictedAreaOverlayFeatures(outlines: RestrictedAreaOutlineDto[]): unknown[] {
    return outlines.flatMap((outline) => this.buildOutlineFeature(outline.wktPolygon, { name: outline.fid, fid: outline.fid }, 4) ?? []);
  }

  private buildOutlineFeature(wkt: string | null | undefined, properties: Record<string, unknown>, strokeWidth: number): unknown {
    const parsed = parseWkt(wkt);
    if (!parsed) return null;

    return {
      type: 'Feature',
      geometry: { type: parsed.type, coordinates: parsed.coordinates },
      properties: {
        ...properties,
        'nbic:style': {
          strokeColor: 'rgba(10, 109, 188, 0.6)',
          strokeWidth,
          fillColor: 'rgba(0, 0, 0, 0)',
        },
      },
    };
  }

  private buildFilterBody(filter?: LocationSearchFilter, extent?: [number, number, number, number]): Record<string, unknown> {
    const body: Record<string, unknown> = {};

    if (filter) {
      if (filter.categoryIds?.length) body['categoryIds'] = filter.categoryIds;
      if (filter.organizationIds?.length) body['organizationIds'] = filter.organizationIds;
      if (filter.behaviorIds?.length) body['behaviorIds'] = filter.behaviorIds;
      if (filter.basisOfRecordIds?.length) body['basisOfRecordIds'] = filter.basisOfRecordIds;
      if (filter.registrationStatusId != null) body['registrationStatusId'] = filter.registrationStatusId;
      if (filter.taxonGroupIds?.length) body['taxonGroupIds'] = filter.taxonGroupIds;
      if (filter.taxonIds?.length) body['taxonIds'] = filter.taxonIds;
      if (filter.includeDescendantTaxa === false) body['includeDescendantTaxa'] = false;
      if (filter.countyIds?.length) body['countyIds'] = filter.countyIds;
      if (filter.municipalityIds?.length) body['municipalityIds'] = filter.municipalityIds;
      if (filter.restrictedAreaIds?.length) body['restrictedAreaIds'] = filter.restrictedAreaIds;
      if (filter.oceanAreaIds?.length) body['oceanAreaIds'] = filter.oceanAreaIds;
      if (filter.cadastralUnitIds?.length) body['cadastralUnitIds'] = filter.cadastralUnitIds;
      if (filter.historicalAreaIds?.length) body['historicalAreaIds'] = filter.historicalAreaIds;
      if (filter.customAreaWkt) body['customAreaWkt'] = filter.customAreaWkt;
      if (filter.coordinatePrecisionFrom != null || filter.coordinatePrecisionTo != null) {
        body['coordinatePrecision'] = { from: filter.coordinatePrecisionFrom, to: filter.coordinatePrecisionTo };
      }
      if (filter.periodFrom != null || filter.periodTo != null || filter.periodMonths?.length) {
        body['period'] = {
          from: filter.periodFrom,
          to: filter.periodTo,
          months: filter.periodMonths?.length ? filter.periodMonths : undefined,
        };
      }
      if (filter.datasetOrgIds?.length) body['datasetOrgIds'] = filter.datasetOrgIds;
      if (filter.excludeDatasets) body['excludeDatasets'] = true;
      if (filter.projectOrgIds?.length) body['projectOrgIds'] = filter.projectOrgIds;
      if (filter.observationIds?.length) body['observationIds'] = filter.observationIds;
      if (filter.withImages != null) body['withImages'] = filter.withImages;
      if (filter.changedByAnnotation != null) body['changedByAnnotation'] = filter.changedByAnnotation;
      if (filter.hiddenObservations != null) body['hiddenObservations'] = filter.hiddenObservations;
      if (filter.sensitive != null) body['sensitive'] = filter.sensitive;
      if (filter.uncertainIdentification != null) body['uncertainIdentification'] = filter.uncertainIdentification;
      if (filter.introduced != null) body['introduced'] = filter.introduced;
    }

    if (extent) {
      const [minX, minY, maxX, maxY] = extent;
      body['envelope'] = { minX, minY, maxX, maxY };
    }

    return body;
  }

  /**
   * Leser kompakt lokasjon-respons [id, lon, lat, count, registrationStatusId].
   */
  private parseCompactLocations(response: unknown): LocationPoint[] {
    if (typeof response !== 'object' || response === null) return [];
    const locations = (response as { locations?: unknown[] }).locations;
    if (!Array.isArray(locations)) return [];

    const points: LocationPoint[] = [];
    for (const loc of locations) {
      if (!Array.isArray(loc) || loc.length < 4) continue;
      const [id, longitude, latitude, observationCount, statusId] = loc as [number, number, number, number, unknown];
      if (isNaN(longitude) || isNaN(latitude)) continue;
      points.push({ id, longitude, latitude, observationCount, registrationStatus: registrationStatusFromId(statusId) });
    }
    return points;
  }

  /**
   * Bygger GeoJSON FeatureCollection fra områdedata.
   * Områder utenfor kartutsnitt ekskluderes.
   */
  buildAreaGeoJson(areas: AreaMarkerDto[], extent: [number, number, number, number]): string {
    const features: unknown[] = [];

    for (const area of areas) {
      const parsed = parseWkt(area.wktsPolygon);
      if (!parsed) continue;

      // Sjekk om området overlapper med kartutsnitt
      const bbox = this.computeBbox(parsed);
      if (!this.bboxOverlaps(bbox, extent)) continue;

      const count = area.observationCount ?? 0;
      const formattedCount = AbbreviateNumberHelper.format(count, this.languageService.getLanguage());

      const dbCentroid: [number, number] | null =
        area.centroid?.x != null && area.centroid?.y != null ? [area.centroid.x, area.centroid.y] : null;

      // Hele områdets centroid — brukes ved klikk (zoom/pan), aldri den klipte visnings-centroiden.
      // DB-centroid kan være null; da beregnes den fra hele polygonet.
      const fullRing =
        parsed.type === 'MultiPolygon' ? (parsed.coordinates as number[][][][])[0][0] : (parsed.coordinates as number[][][])[0];
      const areaCentroid = dbCentroid ?? this.calculateCentroid(fullRing);

      // Bruk DB-centroid når hele området er synlig, ellers beregn centroid av synlig del
      const fullyVisible = bbox[0] >= extent[0] && bbox[1] >= extent[1] && bbox[2] <= extent[2] && bbox[3] <= extent[3];

      const centroid: [number, number] = fullyVisible ? areaCentroid : (calculateClippedCentroid(parsed, extent) ?? areaCentroid);

      // Polygon/MultiPolygon boundary feature
      features.push({
        type: 'Feature',
        geometry: { type: parsed.type, coordinates: parsed.coordinates },
        properties: {
          id: area.id,
          name: area.name,
          areaTypeId: area.areaTypeId,
          fid: area.fid,
          'nbic:style': {
            strokeColor: 'rgba(10, 109, 188, 0.6)',
            strokeWidth: 1.5,
            fillColor: 'rgba(0, 0, 0, 0)',
          },
        },
      });

      // Centroid marker feature with circle + count label
      features.push({
        type: 'Feature',
        geometry: { type: 'Point', coordinates: centroid },
        properties: {
          id: area.id,
          name: area.name,
          areaTypeId: area.areaTypeId,
          observationCount: count,
          fid: area.fid,
          centroid: { x: areaCentroid[0], y: areaCentroid[1] },
          observationCountDisplay: formattedCount,
        },
      });
    }

    this.loggerService.debug(`Built ${features.length} GeoJSON features from ${areas.length} areas`, AreasService.SERVICE_NAME);
    return JSON.stringify({ type: 'FeatureCollection', features });
  }

  private calculateCentroid(ring: number[][]): [number, number] {
    if (!ring || ring.length === 0) return [0, 0];
    let x = 0,
      y = 0;
    for (const coord of ring) {
      x += coord[0];
      y += coord[1];
    }
    return [x / ring.length, y / ring.length];
  }

  private computeBbox(parsed: ParsedGeometry): [number, number, number, number] {
    let minX = Infinity,
      minY = Infinity,
      maxX = -Infinity,
      maxY = -Infinity;
    const rings =
      parsed.type === 'MultiPolygon' ? (parsed.coordinates as number[][][][]).flatMap((p) => p) : (parsed.coordinates as number[][][]);
    for (const ring of rings) {
      for (const [x, y] of ring) {
        if (x < minX) minX = x;
        if (y < minY) minY = y;
        if (x > maxX) maxX = x;
        if (y > maxY) maxY = y;
      }
    }
    return [minX, minY, maxX, maxY];
  }

  private bboxOverlaps(a: [number, number, number, number], b: [number, number, number, number]): boolean {
    return a[0] <= b[2] && a[2] >= b[0] && a[1] <= b[3] && a[3] >= b[1];
  }
}
