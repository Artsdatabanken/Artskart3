export interface MapTypeOption {
  label: string;
  description?: string;
  layerId: string;
}

export const MAP_TYPE_OPTIONS: MapTypeOption[] = [
  { label: 'mapToolbar.mapTypes.topografisk', layerId: 'topografisk' },
  { label: 'mapToolbar.mapTypes.topo4graatone', layerId: 'topo4graatone' },
  { label: 'mapToolbar.mapTypes.nib', layerId: 'nib' },
  { label: 'mapToolbar.mapTypes.landscape', description: 'mapToolbar.mapTypes.svalbard', layerId: 'svalbard' },
  { label: 'mapToolbar.mapTypes.nib', description: 'mapToolbar.mapTypes.svalbard', layerId: 'svalbardbilder' },
  { label: 'mapToolbar.mapTypes.landscape', description: 'mapToolbar.mapTypes.janmayen', layerId: 'janmayen' },
  { label: 'mapToolbar.mapTypes.nib', description: 'mapToolbar.mapTypes.janmayen', layerId: 'janmayenbilder' },
];
