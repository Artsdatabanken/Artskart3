import { HttpClient } from '@angular/common/http';
import { Injectable, inject, computed } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable, catchError, map, of, shareReplay } from 'rxjs';
import { AreaTypeId } from '@shared/models/area/area-marker.model';
import { AreaResponseDto, AreaDto, AreaSearchResultDto, RestrictedAreaOutlineDto } from '../../types/api.types';
import { FilterStateService } from '../filter-state/filter-state.service';

const MAX_RESTRICTED_AREA_SUGGESTIONS = 50;

/** Same limit as SearchConstants.MaxHistoricalAreaFilterSize in the API. */
export const MAX_HISTORICAL_AREAS = 20;

export type RestrictedArea = AreaDto & { fid: string };

interface SearchableRestrictedArea {
  area: RestrictedArea;
  lowerCaseName: string;
}

export interface CountyGroup {
  county: AreaDto;
  municipalities: AreaDto[];
}

@Injectable({
  providedIn: 'root',
})
export class AreaService {
  private readonly http = inject(HttpClient);
  private readonly filterState = inject(FilterStateService);
  private readonly endpoint = '/api/Lookup/Areas';

  private readonly areas$ = this.http.get<AreaResponseDto>(this.endpoint).pipe(
    catchError(() => of(undefined)),
    shareReplay(1),
  );

  private readonly areaResponse = toSignal(this.areas$, { initialValue: undefined });

  /** Fullføres når områdene er lastet (eller feilet). */
  readonly areasLoaded$ = this.areas$;

  readonly counties = computed(() => {
    const response = this.areaResponse();
    if (!response?.counties) return [];
    return (response.counties.areas ?? []).filter((a): a is AreaDto & { fid: string } => !!a.fid && !!a.isCurrent);
  });

  readonly municipalities = computed(() => {
    const response = this.areaResponse();
    if (!response?.municipalities) return [];
    return (response.municipalities.areas ?? []).filter((a): a is AreaDto & { fid: string } => !!a.fid && !!a.isCurrent);
  });

  readonly countyGroups = computed<CountyGroup[]>(() => {
    const counties = this.counties();
    const municipalities = this.municipalities();
    if (counties.length === 0) return [];

    return counties.map((county) => ({
      county,
      municipalities: municipalities.filter((m) => m.fid.padStart(4, '0').substring(0, 2) === county.fid.padStart(2, '0')),
    }));
  });

  readonly svalbardBjornoyaAndJanMayenAreas = computed<(AreaDto & { fid: string })[]>(() => {
    const response = this.areaResponse();
    if (!response?.svalbardBjørnøyaAndJanMayen) return [];
    return (response.svalbardBjørnøyaAndJanMayen.areas ?? []).filter((a): a is AreaDto & { fid: string } => !!a.fid && !!a.isCurrent);
  });

  readonly restrictedAreas = computed(() => currentRestrictedAreas(this.areaResponse()));

  // Undefined when the area list couldn't be loaded.
  private readonly searchableRestrictedAreas$: Observable<SearchableRestrictedArea[] | undefined> = this.areas$.pipe(
    map((response) =>
      response
        ? currentRestrictedAreas(response).map((area) => ({ area, lowerCaseName: (area.name ?? '').toLocaleLowerCase('nb') }))
        : undefined,
    ),
    shareReplay(1),
  );

  private readonly restrictedAreaNamesByFid = computed(() => new Map(this.restrictedAreas().map((a) => [a.fid, a.name ?? ''])));

  restrictedAreaName(fid: string): string | undefined {
    return this.restrictedAreaNamesByFid().get(fid) || undefined;
  }

  /**
   * Protected areas with every word of the term in their name, those starting with the first
   * word first. Searched in the area list, which already has all of them. Fails when the list
   * couldn't be loaded, so the field doesn't claim there are no matches.
   */
  searchRestrictedAreas(term: string): Observable<RestrictedArea[]> {
    return this.searchableRestrictedAreas$.pipe(
      map((areas) => {
        if (!areas) throw new Error('The area list could not be loaded');
        return matchByWords(areas, term).slice(0, MAX_RESTRICTED_AREA_SUGGESTIONS);
      }),
    );
  }

  readonly oceanAreaGroup = computed<CountyGroup | null>(() => {
    const response = this.areaResponse();
    const oceanAreas = response?.oceanAreas;
    if (!oceanAreas) return null;
    const areas = (oceanAreas.areas ?? []).filter((a): a is AreaDto & { fid: string } => !!a.fid && !!a.isCurrent);
    if (areas.length === 0) return null;
    return {
      county: { id: oceanAreas.id, name: oceanAreas.name, fid: 'ocean', isCurrent: true },
      municipalities: areas,
    };
  });

  /**
   * Resolves selected municipality IDs into optimized county/municipality ID sets for the API:
   * - If all municipalities under a county are selected → send county fid only
   * - If only some municipalities are selected → send those municipality fids only
   * - Directly selected county IDs (e.g. Svalbard) are always included
   * - Municipality IDs that are not in the current area list (e.g. merged away since a
   *   filter was saved) are sent as they are, so the filter is never silently widened
   */
  readonly resolvedAreaFilter = computed(() => {
    const selectedMunicipalities = this.filterState.selectedMunicipalityIds();
    const directlySelectedCounties = this.filterState.selectedCountyIds();
    const counties = this.counties();
    const allMunicipalities = this.municipalities();

    const countyIds: string[] = [...directlySelectedCounties];
    const municipalityIds: string[] = [];

    const allGroups: CountyGroup[] = [
      ...counties.map((county) => ({
        county,
        municipalities: allMunicipalities.filter((m) => m.fid.padStart(4, '0').substring(0, 2) === county.fid.padStart(2, '0')),
      })),
    ];

    for (const group of allGroups) {
      const groupMunicipalities = group.municipalities;
      const selectedInGroup = groupMunicipalities.filter((m) => selectedMunicipalities.includes(m.fid!));

      if (selectedInGroup.length === 0) continue;

      if (selectedInGroup.length === groupMunicipalities.length && group.county.fid) {
        countyIds.push(group.county.fid);
      } else {
        selectedInGroup.forEach((m) => municipalityIds.push(m.fid!));
      }
    }

    municipalityIds.push(...this.unknownMunicipalityIds(selectedMunicipalities));

    return { countyIds, municipalityIds };
  });

  /**
   * Den omvendte veien av `resolvedAreaFilter`: gjør fylkes- og kommune-ID-ene fra
   * et lagret filter om til valgene i filterpanelet. Et fastlandsfylke blir til alle
   * kommunene sine, slik avkrysningen i panelet forventer. Svalbard/Jan Mayen og
   * ukjente fylker beholdes som fylkes-ID-er.
   */
  toSelection(countyIds: string[] = [], municipalityIds: string[] = []): { countyIds: string[]; municipalityIds: string[] } {
    const groupsByCounty = new Map(this.countyGroups().map((group) => [group.county.fid, group]));
    const selectedCounties: string[] = [];
    const selectedMunicipalities = new Set(municipalityIds);

    for (const countyId of countyIds) {
      const group = groupsByCounty.get(countyId);
      if (group && group.municipalities.length > 0) {
        group.municipalities.forEach((m) => selectedMunicipalities.add(m.fid!));
      } else {
        selectedCounties.push(countyId);
      }
    }

    return { countyIds: selectedCounties, municipalityIds: [...selectedMunicipalities] };
  }

  /**
   * The selected mainland areas without implicit selections: a county when all its
   * municipalities are selected, otherwise the selected municipalities.
   */
  readonly mainlandSelectionNames = computed((): string[] => {
    const selectedMunicipalities = this.filterState.selectedMunicipalityIds();
    const selectedCounties = this.filterState.selectedCountyIds();
    const groups = this.countyGroups();
    if (groups.length === 0) {
      return [...selectedMunicipalities, ...selectedCounties];
    }
    const names: string[] = [];
    for (const group of groups) {
      const selected = group.municipalities.filter((m) => selectedMunicipalities.includes(m.fid!));
      if (selected.length > 0) {
        names.push(...(selected.length === group.municipalities.length ? [group.county] : selected).map(areaName));
      } else if (group.county.fid && selectedCounties.includes(group.county.fid)) {
        names.push(areaName(group.county));
      }
    }

    // Områder som ikke finnes i dagens inndeling vises ikke i panelet, men filtrerer
    // fortsatt. De telles med, så filterbrikken viser at de er satt og kan fjernes.
    const knownCounties = new Set([
      ...groups.map((g) => g.county.fid),
      ...this.svalbardBjornoyaAndJanMayenAreas().map((a) => a.fid),
    ]);
    names.push(...selectedCounties.filter((fid) => !knownCounties.has(fid)));
    names.push(...this.unknownMunicipalityIds(selectedMunicipalities));
    return names;
  });

  /** Valgte kommuner som ikke hører til noe fylke i dagens inndeling, og derfor ikke vises i panelet. */
  private unknownMunicipalityIds(selectedMunicipalities: string[]): string[] {
    const known = new Set(this.countyGroups().flatMap((group) => group.municipalities.map((m) => m.fid)));
    return selectedMunicipalities.filter((fid) => !known.has(fid));
  }

  /** Counties, municipalities and ocean areas by name or number, including historical ones. */
  searchAreas(search: string): Observable<AreaSearchResultDto[]> {
    return this.http.get<AreaSearchResultDto[]>(`${this.endpoint}/Search`, { params: { search } });
  }

  getArea(id: number): Observable<AreaSearchResultDto> {
    return this.http.get<AreaSearchResultDto>(`${this.endpoint}/${id}`);
  }

  private readonly restrictedAreaOutlines = new Map<string, Observable<RestrictedAreaOutlineDto>>();

  getRestrictedAreaOutline(fid: string): Observable<RestrictedAreaOutlineDto> {
    let request = this.restrictedAreaOutlines.get(fid);
    if (!request) {
      request = this.http.get<RestrictedAreaOutlineDto>('/api/Lookup/RestrictedAreaOutline', { params: { fid } }).pipe(shareReplay(1));
      this.restrictedAreaOutlines.set(fid, request);
    }
    return request;
  }

  /**
   * Adds an area picked in the area search. A current area is ticked in the list below the
   * field, where a county means all its municipalities. A historical area isn't in the list,
   * so it gets a filter chip of its own.
   */
  addSearchedArea(area: AreaSearchResultDto): void {
    if (!area.isCurrent) {
      this.filterState.addHistoricalArea(area);
      return;
    }
    if (!area.fid) return;

    switch (area.areaTypeId) {
      case AreaTypeId.Municipality:
        this.filterState.addMunicipality(area.fid);
        break;
      case AreaTypeId.OceanArea:
        this.filterState.addOceanArea(area.fid);
        break;
      default: {
        const selection = this.toSelection([area.fid]);
        selection.municipalityIds.forEach((fid) => this.filterState.addMunicipality(fid));
        selection.countyIds.forEach((fid) => this.filterState.addCounty(fid));
      }
    }
  }

  readonly svalbardBjornoyaAndJanMayenSelectionNames = computed(() => {
    const selected = this.filterState.selectedCountyIds();
    return this.svalbardBjornoyaAndJanMayenAreas()
      .filter((a) => selected.includes(a.fid))
      .map(areaName);
  });

  /** Selected ocean areas by name, or by fid until the area list has loaded. */
  readonly oceanAreaSelectionNames = computed(() => {
    const names = new Map((this.oceanAreaGroup()?.municipalities ?? []).map((a) => [a.fid, areaName(a)]));
    return this.filterState.selectedOceanAreaIds().map((fid) => names.get(fid) ?? fid);
  });
}

function areaName(area: AreaDto): string {
  return area.name || area.fid || '';
}

function currentRestrictedAreas(response: AreaResponseDto | undefined): RestrictedArea[] {
  return (response?.restrictedAreas?.areas ?? []).filter((a): a is RestrictedArea => !!a.fid && !!a.isCurrent);
}

function matchByWords(areas: SearchableRestrictedArea[], term: string): RestrictedArea[] {
  const words = term.toLocaleLowerCase('nb').split(/\s+/).filter(Boolean);
  if (words.length === 0) return [];
  const startsWith: RestrictedArea[] = [];
  const contains: RestrictedArea[] = [];
  for (const { area, lowerCaseName } of areas) {
    if (!words.every((word) => lowerCaseName.includes(word))) continue;
    (lowerCaseName.startsWith(words[0]) ? startsWith : contains).push(area);
  }
  return [...startsWith, ...contains];
}
