import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { of } from 'rxjs';
import { ObservationListComponent } from './observation-list.component';
import { ObservationSummaryItemDto, ObservationSummaryRowDto } from '@shared/types/api.types';
import { ObservationService } from '@shared/services/observation/observation.service';
import {
  buildObservationTree,
  ObservationGrouping,
  ObservationSelection,
  registrationStatus,
  SpeciesObservationLookup,
} from './observation-list.model';
import { ObservationPages } from './observation-pages';
import { LocaleDatePipe } from '@shared/pipes/locale-date.pipe';
import { ViewPreferencesService } from '@shared/services/view-preferences/view-preferences.service';
import { By } from '@angular/platform-browser';
import { ObservationTreeComponent } from '../observation-tree/observation-tree.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';

const row = (overrides: Partial<ObservationSummaryRowDto> = {}): ObservationSummaryRowDto => ({
  locationId: 5,
  locality: 'Åsen',
  taxonId: 1,
  preferredPopularName: 'Lav',
  scientificName: 'Lichen',
  taxonGroupId: 1,
  taxonGroupName: 'Lav',
  categoryId: 10,
  categoryCode: 'VU',
  categoryTypeId: 1,
  registrationStatusId: 1,
  count: 1,
  ...overrides,
});
const observation = (id: number, overrides: Partial<ObservationSummaryItemDto> = {}): ObservationSummaryItemDto => ({
  id,
  dateTimeCollected: '2024-10-05',
  collector: 'Per',
  locationId: 5,
  ...overrides,
});
const date = new LocaleDatePipe().transform('2024-10-05', 'no');
const tree = (rows: ObservationSummaryRowDto[], mode: ObservationGrouping = 'taxonGroup', observationsOf?: SpeciesObservationLookup) =>
  buildObservationTree(
    rows,
    mode,
    'no',
    (key) => key.split('.').at(-1)!,
    (date) => new LocaleDatePipe().transform(date, 'no'),
    observationsOf,
  );
const selection = (overrides: Partial<ObservationSelection> = {}): ObservationSelection => ({
  key: 1,
  kind: 'point',
  locationIds: [5],
  geometryLabel: 'UTM33 1, 2',
  filter: {},
  ...overrides,
});

describe('Observation grouping', () => {
  it('adds up counts by group, status and species, and orders the statuses', () => {
    const result = tree([
      row({ registrationStatusId: 3 }),
      row({ registrationStatusId: 2 }),
      row({ count: 2 }),
      row({ locationId: 6, count: 3 }),
      row({ taxonId: 2, preferredPopularName: 'Mose' }),
      row({ taxonGroupId: 2, taxonGroupName: 'Sopp' }),
    ]);
    expect(result.map((group) => group.count)).toEqual([8, 1]);
    expect(result[0].children.map((node) => [node.status, node.count])).toEqual([
      ['found', 6],
      ['notRecovered', 1],
      ['absent', 1],
    ]);
    expect(result[0].children[0].children.map((species) => [species.label, species.count])).toEqual([
      ['Lav', 5],
      ['Mose', 1],
    ]);
    expect(registrationStatus(row({ registrationStatusId: 9 }))).toBe('found');
  });

  it('summarises not recovered and absent registrations on groups that have them', () => {
    const labels: Record<string, string> = { 'observationList.notRecovered': 'Ikke gjenfunnet', 'observationList.absent': 'Ikke funnet' };
    const summaries = (rows: ObservationSummaryRowDto[]) =>
      buildObservationTree(rows, 'taxonGroup', 'no', (key) => labels[key] ?? key, String).map((group) => group.statusSummary);
    expect(
      summaries([
        row(),
        row({ registrationStatusId: 2 }),
        row({ registrationStatusId: 3, count: 2 }),
        row({ taxonGroupId: 2, taxonGroupName: 'Mose' }),
      ]),
    ).toEqual(['Ikke gjenfunnet (2), ikke funnet (1)', undefined]);
    expect(summaries([row({ registrationStatusId: 2 })])).toEqual(['Ikke funnet (1)']);
    expect(summaries([row({ registrationStatusId: 3, count: 1234 })])).toEqual(['Ikke gjenfunnet (1\u00a0234)']);
  });

  it('keeps equal-name localities separate', () => {
    expect(tree([row(), row({ locationId: 6 })], 'location')).toHaveLength(2);
  });

  it('adds the coordinate precision to locality groups only', () => {
    const rows = [row({ coordinatePrecision: 100 }), row({ locationId: 6, locality: 'Bø', coordinatePrecision: null })];
    expect(tree(rows, 'location').map((group) => [group.label, group.coordinatePrecision])).toEqual([
      ['Bø', undefined],
      ['Åsen', 100],
    ]);
    expect(tree(rows)[0].coordinatePrecision).toBeUndefined();
  });

  it.each(['redList', 'alienSpecies'] as const)('merges nonmatching rows into the default category in %s', (mode) => {
    const fallback = mode === 'redList' ? 'NE' : 'NR';
    const type = mode === 'redList' ? 1 : 2;
    const rows = [
      row(),
      row({ categoryId: 20, categoryCode: 'SE', categoryTypeId: 2 }),
      row({ categoryId: null, categoryCode: null, categoryTypeId: null, taxonId: 3 }),
      row({ categoryId: 30, categoryCode: fallback, categoryTypeId: type }),
      row({ categoryId: 40, categoryCode: 'unexpected', taxonId: 5 }),
      row({ categoryId: 50, categoryCode: 'EN', categoryTypeId: null }),
    ];
    const groups = tree(rows, mode);
    expect(groups.map((group) => group.id)).toEqual([`${mode}/${mode === 'redList' ? 'VU' : 'SE'}`, `${mode}/${fallback}`]);
    expect(groups.reduce((sum, group) => sum + group.count, 0)).toBe(rows.length);
    const defaultGroup = groups[1];
    expect(defaultGroup.count).toBe(5);
    expect(defaultGroup.label).toBe(fallback);
    expect(defaultGroup.badges.map((badge) => badge.code)).toEqual([fallback]);
    expect(defaultGroup.children[0].badges.map((badge) => badge.code)).toContain(mode === 'redList' ? 'SE' : 'VU');
    expect(defaultGroup.children[0].children.find((species) => species.id.endsWith('/3'))?.badges).toEqual([]);
  });

  it('deduplicates badges and dots without discarding mixed-category rows', () => {
    const groups = tree([row(), row({ locationId: 6 }), row({ categoryId: 11, categoryCode: 'EN' })]);
    expect(groups[0].children[0].badges.map((badge) => badge.code)).toEqual(['VU', 'EN']);
    expect(groups[0].children[0].children[0].badges.map((badge) => badge.code)).toEqual(['VU', 'EN']);
    expect(groups[0].count).toBe(3);
  });

  it('orders dots from least to most severe and summarises them per category type', () => {
    const groups = buildObservationTree(
      [
        row({ categoryCode: 'EN' }),
        row({ categoryCode: 'SE', categoryTypeId: 2 }),
        row({ categoryCode: 'unexpected' }),
        row({ categoryCode: 'LC' }),
        row({ categoryCode: 'LO', categoryTypeId: 2 }),
        row({ categoryCode: 'NT' }),
      ],
      'taxonGroup',
      'no',
      (key, params) => (params ? `${key}: ${params['codes']}` : key),
      String,
    );
    const status = groups[0].children[0];
    expect(status.badges.map((badge) => badge.code)).toEqual(['LC', 'NT', 'EN', 'LO', 'SE', 'unexpected']);
    expect(status.categorySummary).toEqual([
      'observationList.categorySummary.redList: LC, NT, EN',
      'observationList.categorySummary.alienSpecies: LO, SE',
      'observationList.unknownCategory (unexpected)',
    ]);
    expect(status.children[0].categorySummary).toBeUndefined();
  });
  it('groups by the alien category without discarding a simultaneous red-list category', () => {
    const groups = tree(
      [
        record(1, {
          categoryCode: 'EN',
          categoryTypeId: 1,
          alienSpeciesCategoryId: 7,
          alienSpeciesCategoryCode: 'HI',
        }),
      ],
      'alienSpecies',
    );

    expect(groups.map((group) => group.id)).toEqual(['alienSpecies/HI']);
    expect(groups[0].children[0].badges.map((badge) => badge.code)).toEqual(
      expect.arrayContaining(['EN', 'HI']),
    );
  });

  it('handles scientific and unknown values without losing observations', () => {
    const species = tree([record(1, { displayName: '', preferredPopularName: null, collector: null, dateTimeCollected: 'invalid' })])[0]
      .children[0].children[0];
    expect(species.scientific).toBe(true);
    expect(species.label).toBe('Lichen');
    expect(species.children[0].label).toBe('unknownDate: unknownCollector');
    expect(tree([record(1, { categoryCode: 'unexpected' })], 'redList')[0].label).toBe('NE');
  });

  it.each(['taxonGroup', 'location', 'redList', 'alienSpecies'] as const)(
    'uses the backend display name for species under every registration status in %s',
    (mode) => {
      const groups = tree(
        [
          record(1, { displayName: ' Selected name ', preferredPopularName: null }),
          record(2, { displayName: 'Selected name', preferredPopularName: 'Other name', registrationType: ['NotRecovered'] }),
          record(3, { displayName: 'Selected name', registrationType: ['Absent'] }),
        ],
        mode,
      );
      expect(groups[0].children.map((status) => status.children[0].label)).toEqual(['Selected name', 'Selected name', 'Selected name']);
    },
  );

  it.each([
    { preferredPopularName: ' Popular name ', scientificName: 'Scientific name', expected: 'Popular name', scientific: false },
    { preferredPopularName: ' ', scientificName: 'Scientific name', expected: 'Scientific name', scientific: true },
    { preferredPopularName: null, scientificName: null, expected: 'unknownSpecies', scientific: false },
  ])('names a species by popular name, then scientific name: $expected', ({ expected, scientific, ...names }) => {
    const species = tree([row(names)])[0].children[0].children[0];
    expect(species.label).toBe(expected);
    expect(species.scientific).toBe(scientific);
    expect(tree([row({ categoryCode: 'unexpected' })], 'redList')[0].label).toBe('NE');
  });

  it('describes each species by the rows it was built from', () => {
    const rows = [
      row({ locationId: 6 }),
      row(),
      row({ locationId: 7, categoryId: null, categoryCode: null, categoryTypeId: null }),
      row({ registrationStatusId: 2 }),
    ];
    const queries = (mode: ObservationGrouping) => tree(rows, mode).flatMap((group) => group.children[0].children.map((species) => species.query));
    expect(queries('taxonGroup')).toEqual([{ locationIds: [5, 6, 7], taxonId: 1, registrationStatusId: 1, taxonGroupId: 1 }]);
    expect(queries('location')).toEqual([
      { locationIds: [5], taxonId: 1, registrationStatusId: 1 },
      { locationIds: [6], taxonId: 1, registrationStatusId: 1 },
      { locationIds: [7], taxonId: 1, registrationStatusId: 1 },
    ]);
    expect(queries('redList')).toEqual([
      { locationIds: [5, 6], taxonId: 1, registrationStatusId: 1, categoryIds: [10] },
      { locationIds: [7], taxonId: 1, registrationStatusId: 1, categoryIds: [null] },
    ]);
    expect(tree(rows)[0].children[1].children[0].query?.registrationStatusId).toBe(2);
  });

  it('lists the loaded observations of a species and a row for the next page', () => {
    const lookup = vi.fn<SpeciesObservationLookup>(() => ({ items: [observation(1), observation(2)], next: { page: 1, state: 'idle' } }));
    const species = () => tree([row({ count: 30 })], 'taxonGroup', lookup)[0].children[0].children[0];
    expect(species().children.map((node) => [node.kind, node.label])).toEqual([
      ['observation', `${date}: Per`],
      ['observation', `${date}: Per`],
      ['more', 'showMore'],
    ]);
    expect(species().children[2]).toMatchObject({ page: 1, pageState: 'idle', query: species().query });
    expect(lookup).toHaveBeenCalledWith(species().query, 30);
    lookup.mockReturnValue({ items: [], next: { page: 0, state: 'loading' } });
    expect(species().children.map((node) => node.label)).toEqual(['loading']);
    lookup.mockReturnValue({ items: [], next: { page: 0, state: 'error' } });
    expect(species().children.map((node) => node.label)).toEqual(['pageError']);
    lookup.mockReturnValue({ items: [observation(1)], next: null });
    expect(species().children.map((node) => node.kind)).toEqual(['observation']);
    expect(tree([row()])[0].children[0].children[0].children.map((node) => [node.kind, node.page])).toEqual([['more', 0]]);
  });

  it('labels observations with date and collectors, also when they are unknown', () => {
    const labels = (items: ObservationSummaryItemDto[]) =>
      tree([row()], 'taxonGroup', () => ({ items, next: null }))[0].children[0].children[0].children.map((node) => node.label);
    expect(labels([observation(1, { collector: 'John Apeland | Sven Haugen' })])).toEqual([`${date}: John Apeland, Sven Haugen`]);
    expect(labels([observation(1, { collector: null, dateTimeCollected: 'invalid' })])).toEqual(['unknownDate: unknownCollector']);
  });
});

describe('ObservationList', () => {
  let fixture: ComponentFixture<ObservationListComponent>;
  let component: ObservationListComponent;
  const getObservationSummaryPage = vi.fn(() => of([observation(1)]));

  beforeEach(async () => {
    getObservationSummaryPage.mockClear();
    await TestBed.configureTestingModule({
      imports: [ObservationListComponent, TranslateModule.forRoot()],
      providers: [ObservationPages, { provide: ObservationService, useValue: { getObservationSummaryPage } }],
    }).compileComponents();
    fixture = TestBed.createComponent(ObservationListComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('selection', selection());
    fixture.componentRef.setInput('rows', [row()]);
    await fixture.whenStable();
  });

  afterEach(() => localStorage.clear());

  const firstSpecies = () => component.groups()[0].children[0].children[0];

  it('renders the tree and changes grouping without fetching data', async () => {
    const root = fixture.nativeElement.querySelector('[role="tree"]');
    expect(fixture.nativeElement.querySelector('adb-accordion')).toBeNull();
    TestBed.inject(ViewPreferencesService).setObservationGrouping('location');
    await fixture.whenStable();
    expect(component.groups()[0].label).toBe('Åsen');
    expect(fixture.nativeElement.querySelector('[role="tree"]')).toBe(root);
    expect(getObservationSummaryPage).not.toHaveBeenCalled();
  });

  it('counts every registration in the header, also those not loaded', async () => {
    fixture.componentRef.setInput('rows', [row({ count: 254 }), row({ locationId: 6, count: 2 })]);
    await fixture.whenStable();
    expect(component.total()).toBe(256);
  });

  it('separates thousands in the header counts the way the language does', async () => {
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', { observationList: { registrations: '{{number}} registreringer', locations: '{{number}} lokaliteter' } });
    translate.setTranslation('en', { observationList: { registrations: '{{number}} registrations', locations: '{{number}} localities' } });
    translate.use('no');
    fixture.componentRef.setInput('rows', [row({ count: 1234 })]);
    fixture.componentRef.setInput('selection', selection({ locationIds: Array.from({ length: 1000 }, (_, index) => index) }));
    await fixture.whenStable();
    const text = () => fixture.nativeElement.textContent;
    expect(text()).toContain('1\u00a0234 registreringer');
    expect(text()).toContain('1\u00a0000 lokaliteter');
    translate.use('en');
    await fixture.whenStable();
    expect(text()).toContain('1,234 registrations');
    expect(text()).toContain('1,000 localities');
  });

  it('loads the first page of a species when it opens', async () => {
    const tree = fixture.debugElement.query(By.directive(ObservationTreeComponent)).componentInstance as ObservationTreeComponent;
    const species = [...fixture.nativeElement.querySelectorAll('[role="treeitem"]')][2] as HTMLElement;
    species.click();
    await fixture.whenStable();
    expect(getObservationSummaryPage).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ locationIds: [5], taxonId: 1, registrationStatusId: 1, taxonGroupId: 1, skip: 0, take: 25 }),
    );
    expect(firstSpecies().children.map((node) => node.observationId)).toEqual([1]);
    expect(tree.expandedNodeIds().has(firstSpecies().id)).toBe(true);
    expect(component.speciesNodes().map((node) => node.id)).toEqual([firstSpecies().id]);
  });

  it('selects grouping through the dropdown', async () => {
    const dropdown: HTMLElement = fixture.nativeElement.querySelector('adb-dropdown');
    dropdown.dispatchEvent(new CustomEvent('adb-dropdown-select', { detail: { value: 'redList' } }));
    await fixture.whenStable();
    expect(component.currentFilter()).toBe('redList');
    const selected = [...fixture.nativeElement.querySelectorAll('adb-dropdown-item[selected]')];
    expect(selected.map((item) => item.getAttribute('value'))).toEqual(['redList']);
  });

  it('groups the next summary box the way the user last chose', async () => {
    const dropdown: HTMLElement = fixture.nativeElement.querySelector('adb-dropdown');
    dropdown.dispatchEvent(new CustomEvent('adb-dropdown-select', { detail: { value: 'location' } }));
    fixture.destroy();

    const next = TestBed.createComponent(ObservationListComponent);
    next.componentRef.setInput('selection', selection({ key: 2 }));
    next.componentRef.setInput('rows', [row()]);
    await next.whenStable();
    expect(next.componentInstance.currentFilter()).toBe('location');
    expect(next.componentInstance.groups()[0].label).toBe('Åsen');
  });

  it('opens the first section of each group when a fetched list appears', async () => {
    fixture.componentRef.setInput('requestState', 'loading');
    await fixture.whenStable();
    fixture.componentRef.setInput('selection', selection({ key: 2 }));
    fixture.componentRef.setInput('rows', [
      row({ registrationStatusId: 2 }),
      row({ registrationStatusId: 3 }),
      row({ taxonGroupId: 2, taxonGroupName: 'Mose' }),
      row({ taxonGroupId: 2, taxonGroupName: 'Mose', registrationStatusId: 2 }),
    ]);
    fixture.componentRef.setInput('requestState', 'ready');
    await fixture.whenStable();
    const tree = fixture.debugElement.query(By.directive(ObservationTreeComponent)).componentInstance as ObservationTreeComponent;
    expect([...tree.expandedNodeIds()]).toEqual(['taxonGroup/1/notRecovered', 'taxonGroup/2/found']);
    expect(fixture.nativeElement.querySelectorAll('.group-summary')).toHaveLength(2);
  });

  it('only exposes unambiguous header metadata', () => {
    fixture.componentRef.setInput('rows', [row({ countyName: 'Trøndelag' }), row({ taxonId: 2 })]);
    expect(component.location()?.areas).toBe('');
    fixture.componentRef.setInput('selection', selection({ key: 2, kind: 'selection', locationIds: [5, 6] }));
    expect(component.location()).toBeNull();
  });

  it('shows the coordinate precision in the header only for a single location', async () => {
    const headerPrecision = () => fixture.nativeElement.querySelector('.header .precision');
    expect(headerPrecision()).toBeNull();

    fixture.componentRef.setInput('rows', [row({ coordinatePrecision: 100 }), row({ taxonId: 2, coordinatePrecision: 100 })]);
    await fixture.whenStable();
    expect(component.location()?.coordinatePrecision).toBe(100);
    expect(headerPrecision()).not.toBeNull();

    fixture.componentRef.setInput('selection', selection({ key: 2, kind: 'selection', locationIds: [5, 6] }));
    await fixture.whenStable();
    expect(headerPrecision()).toBeNull();
  });

  it('shows explicit loading and error states and emits retry', async () => {
    const loadingIndicator = fixture.debugElement.query(By.directive(LoadingIndicatorComponent))
      .componentInstance as LoadingIndicatorComponent;
    expect(loadingIndicator.active()).toBe(false);

    fixture.componentRef.setInput('requestState', 'loading');
    await fixture.whenStable();
    expect(loadingIndicator.active()).toBe(true);
    expect(fixture.nativeElement.querySelector('[role="tree"]')).toBeNull();

    fixture.componentRef.setInput('requestState', 'error');
    await fixture.whenStable();
    expect(loadingIndicator.active()).toBe(false);
    const retry = vi.fn();
    component.retry.subscribe(retry);
    fixture.nativeElement.querySelector('button.retry').click();
    expect(retry).toHaveBeenCalledOnce();
  });

  it('emits dismiss from the close button', () => {
    const dismiss = vi.fn();
    component.dismiss.subscribe(dismiss);
    fixture.nativeElement.querySelector('.title-row adb-minimal-button').click();
    expect(dismiss).toHaveBeenCalledOnce();
  });

  it('updates dates when language changes', async () => {
    component.loadPage({ query: firstSpecies().query!, page: 0 });
    const translate = TestBed.inject(TranslateService);
    translate.use('en');
    await fixture.whenStable();
    expect(firstSpecies().children[0].label).toContain('October');
    translate.use('no');
    await fixture.whenStable();
    expect(firstSpecies().children[0].label).toContain('oktober');
  });
});
