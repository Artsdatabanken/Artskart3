export enum ApiZoomLevel {
  Counties = 1,
  Municipalities = 2,
  LocationPoints = 3
}

export interface LocationFeatureProperties {
  id: number;
  name: string;
  observationCount: number;
  observationCountDisplay: string;
  isPolygon: boolean;
  isSensitive?: boolean;
}
