import { TestBed } from '@angular/core/testing';
import { firstValueFrom, of } from 'rxjs';
import { AreasService } from './areas.service';
import { ApiClientService } from '../api-client.service';
import { LanguageService } from '@shared/services/languages/language.service';
import { AreaMarkerFeature } from '@shared/models/area/area-marker.model';

describe('AreasService map styling metadata', () => {
  const postJson = vi.fn();
  let service: AreasService;

  beforeEach(() => {
    postJson.mockReset();
    TestBed.configureTestingModule({
      providers: [
        { provide: ApiClientService, useValue: { postJson, parseJsonResponse: JSON.parse } },
        { provide: LanguageService, useValue: { getLanguage: () => 'en' } },
      ],
    });
    service = TestBed.inject(AreasService);
  });

  it('reads compact locations into IDs, coordinates, counts and registration status and skips malformed rows', async () => {
    postJson.mockReturnValue(
      of(JSON.stringify({ locations: [[42, 10, 60, 1234, 1], [45, 11, 61, 2, 2], [46, 12, 62, 3, 3], [47, 13, 63, 4], [43, 'x', 60, 1], [44, 10]] })),
    );
    expect(await firstValueFrom(service.getLocations())).toEqual([
      { id: 42, longitude: 10, latitude: 60, observationCount: 1234, registrationStatus: 'found' },
      { id: 45, longitude: 11, latitude: 61, observationCount: 2, registrationStatus: 'absent' },
      { id: 46, longitude: 12, latitude: 62, observationCount: 3, registrationStatus: 'notRecovered' },
      { id: 47, longitude: 13, latitude: 63, observationCount: 4, registrationStatus: 'found' },
    ]);
  });

  it('sends maxResults for locations only when given', async () => {
    postJson.mockReturnValue(of(JSON.stringify({ locations: [] })));
    await firstValueFrom(service.getLocations(undefined, undefined, 20000));
    await firstValueFrom(service.getLocations());
    expect(postJson.mock.calls[0][1]).toEqual({ maxResults: 20000 });
    expect(postJson.mock.calls[1][1]).toEqual({});
  });

  it('sends excluded datasets', async () => {
    postJson.mockReturnValue(of({ count: 1, truncated: false }));
    await firstValueFrom(service.getLocationCount({ datasetOrgIds: [7], excludeDatasets: true }));
    expect(postJson.mock.calls[0][1]).toEqual({ datasetOrgIds: [7], excludeDatasets: true });
  });

  it('preserves polygon identity and geometry without overriding layer styles', async () => {
    postJson.mockReturnValue(of([{ locationId: 42, locality: 'Test', observationCount: 1234, wktPolygon: 'POLYGON ((0 0,10 0,10 10,0 0))' }]));
    const { geojson, count } = await firstValueFrom(service.getLocationPolygons());
    const collection = JSON.parse(geojson) as { features: AreaMarkerFeature[] };
    expect(count).toBe(1);
    const [feature] = collection.features;
    expect(feature.id).toBe(42);
    expect(feature.properties.id).toBe(42);
    expect(feature.properties.isPolygon).toBe(true);
    expect(feature.properties['isSensitive']).toBe(false);
    expect(feature.properties.observationCount).toBe(1234);
    expect(feature.geometry.type).toBe('Polygon');
    expect(feature.properties['nbic:style']).toBeUndefined();
  });

  it('marks the masking squares of sensitive observations', async () => {
    postJson.mockReturnValue(
      of([{ locationId: 7, observationCount: 1, wktPolygon: 'POLYGON ((0 0,10 0,10 10,0 10,0 0))', isSensitive: true }]),
    );
    const { geojson } = await firstValueFrom(service.getLocationPolygons());
    const [feature] = (JSON.parse(geojson) as { features: AreaMarkerFeature[] }).features;
    expect(feature.properties['isSensitive']).toBe(true);
  });

  it('keeps administrative boundary styles and moves count labels to marker metadata', () => {
    const collection = JSON.parse(service.buildAreaGeoJson(
      [{
        id: 1, documentId: 'county-1', fid: 'county-1', name: 'County', areaTypeId: 2, parentFid: '',
        observationCount: 1234, centroid: { x: 4, y: 4 }, wktsPolygon: 'POLYGON ((0 0,10 0,10 10,0 0))',
      }],
      [-1, -1, 11, 11],
    )) as { features: AreaMarkerFeature[] };
    const [boundary, marker] = collection.features;
    expect(boundary.properties['nbic:style']).toEqual({
      strokeColor: 'rgba(10, 109, 188, 0.6)',
      strokeWidth: 1.5,
      fillColor: 'rgba(0, 0, 0, 0)',
    });
    expect(marker.geometry).toEqual({ type: 'Point', coordinates: [4, 4] });
    expect(marker.properties['centroid']).toEqual({ x: 4, y: 4 });
    expect(marker.properties.observationCount).toBe(1234);
    expect(marker.properties.observationCountDisplay).toBeTruthy();
    expect(marker.properties['nbic:style']).toBeUndefined();
  });

  it('uses the requested width for area overlay boundaries', () => {
    const [outline] = service.buildOverlayFeatures(
      [{
        id: 1, documentId: 'havet-1', fid: 'havet-1', name: 'Havet', areaTypeId: 4, parentFid: '',
        observationCount: 1234, centroid: { x: 4, y: 4 }, wktsPolygon: 'POLYGON ((0 0,10 0,10 10,0 0))',
      }],
      ['havet-1'],
      1.5,
    ) as { properties: { 'nbic:style': { strokeWidth: number } } }[];

    expect(outline.properties['nbic:style'].strokeWidth).toBe(1.5);
  });
});
