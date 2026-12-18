import { readFileSync } from 'node:fs';
import { performance } from 'node:perf_hooks';
import { TestBed } from '@angular/core/testing';
import { AreasService } from './areas.service';
import { ApiClientService } from '../api-client.service';
import { LanguageService } from '@shared/services/languages/language.service';
import { AreaMarkerDto } from '@shared/types/api.types';

describe('Local real geometry benchmark', () => {
  const dataPath = process.env['ARTSKART_REAL_GEOMETRY_BENCH_DATA'];

  it.skipIf(!dataPath)('measures repeated outline construction and serialization', () => {
    if (!dataPath) return;

    const areas = JSON.parse(readFileSync(dataPath, 'utf8')) as AreaMarkerDto[];
    TestBed.configureTestingModule({
      providers: [
        { provide: ApiClientService, useValue: { postJson: vi.fn(), parseJsonResponse: JSON.parse } },
        { provide: LanguageService, useValue: { getLanguage: () => 'en' } },
      ],
    });
    const service = TestBed.inject(AreasService);
    const iterations = 100;

    const median = (samples: number[]) => samples.sort((a, b) => a - b)[Math.floor(samples.length / 2)];
    const results = areas.map((area) => {
      const buildSamples: number[] = [];
      const serializeSamples: number[] = [];

      for (let iteration = 0; iteration < iterations + 5; iteration++) {
        const buildStart = performance.now();
        const features = service.buildOverlayFeatures([area], [area.fid!], 1.5);
        const buildElapsed = performance.now() - buildStart;
        const serializeStart = performance.now();
        const geojson = JSON.stringify({ type: 'FeatureCollection', features });
        const serializeElapsed = performance.now() - serializeStart;
        if (iteration >= 5) {
          buildSamples.push(buildElapsed);
          serializeSamples.push(serializeElapsed);
        }
        if (!geojson.length) throw new Error(`Empty GeoJSON for ${area.fid}`);
      }

      return {
        fid: area.fid,
        areaTypeId: area.areaTypeId,
        wktCharacters: area.wktsPolygon?.length ?? 0,
        featureBuildMedianMs: median(buildSamples),
        serializeMedianMs: median(serializeSamples),
      };
    });

    expect(results).toHaveLength(2);
    console.info(`REAL_GEOMETRY_BENCH ${JSON.stringify(results)}`);
  });
});
