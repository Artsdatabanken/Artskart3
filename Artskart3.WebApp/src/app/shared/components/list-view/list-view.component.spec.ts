import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import '@artsdatabanken/components';
import { By } from '@angular/platform-browser';
import { provideRouter, Router } from '@angular/router';
import { ListViewComponent, MAX_SORTABLE_OBSERVATIONS } from './list-view.component';
import { FilterStateService } from '../../services/filter-state/filter-state.service';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { RegistrationMarkerComponent } from '../registration-marker/registration-marker.component';
import { MapViewService } from '../../services/map-view/map-view.service';
import { CategoryTypeDto, ObservationDto, PagedObservationResponse } from '../../types/api.types';
import { ListObservationDetailsComponent } from '../list-observation-details/list-observation-details.component';
import { LoadingIndicatorComponent } from '../loading-indicator/loading-indicator.component';

describe('ListViewComponent', () => {
  let component: ListViewComponent;
  let fixture: ComponentFixture<ListViewComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ListViewComponent, TranslateModule.forRoot()],
      schemas: [CUSTOM_ELEMENTS_SCHEMA],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(ListViewComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  async function respond(items: ObservationDto[], categories: CategoryTypeDto[] = []): Promise<HTMLAnchorElement> {
    const httpTesting = TestBed.inject(HttpTestingController);
    httpTesting.expectOne('/api/Lookup/Categories').flush(categories);
    httpTesting.expectOne('/api/Lookup/TaxonGroups').flush([]);
    httpTesting.expectOne('/api/Lookup/BasisOfRecords').flush([]);
    httpTesting.expectOne('/api/Lookup/Behaviors').flush([]);
    httpTesting.expectOne('/api/Lookup/Areas').flush({});
    httpTesting
      .expectOne('/api/Search/Observation')
      .flush({ items, pageNumber: 1, resultsPerPage: 10, lookaheadCount: 0, hasMorePages: false });
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('.show-on-map');
  }

  it('keeps the loading indicator mounted and activates it while observations load', () => {
    expect(component).toBeTruthy();
    const indicator = fixture.debugElement.query(By.directive(LoadingIndicatorComponent));
    expect(indicator).toBeTruthy();
    expect(indicator.componentInstance.active()).toBe(true);
    expect(fixture.nativeElement.querySelector('.loading-state')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('.loading-state').parentElement.classList).toContain('results');
    expect(fixture.nativeElement.querySelector('.observations-table')).toBeNull();
  });

  it('should initialize with page 1', () => {
    expect(component.pageNumber()).toBe(1);
  });

  it('should initialize with lowest page size option', () => {
    expect(component.resultsPerPage()).toBe(10);
  });

  it('should have page size options', () => {
    expect(component.pageSizeOptions).toEqual([10, 25, 50]);
  });

  it('only reports no results after a successful empty response', async () => {
    expect(component.hasNoResults()).toBe(false);

    await respond([]);
    expect(component.hasNoResults()).toBe(true);
  });

  it('renders the risk category badge with the category lookup code', async () => {
    const httpTesting = TestBed.inject(HttpTestingController);
    httpTesting
      .expectOne('/api/Lookup/Categories')
      .flush([{ id: 1, name: 'Rødliste', categories: [{ id: 10, code: 'CR', name: 'Kritisk truet' }] }]);
    httpTesting.expectOne('/api/Lookup/TaxonGroups').flush([]);
    httpTesting.expectOne('/api/Lookup/BasisOfRecords').flush([]);
    httpTesting.expectOne('/api/Lookup/Behaviors').flush([]);
    httpTesting.expectOne('/api/Lookup/Areas').flush({});
    httpTesting.expectOne('/api/Search/Observation').flush({
      items: [{ id: 1, categoryId: 10 }],
      pageNumber: 1,
      resultsPerPage: 10,
      lookaheadCount: 0,
      hasMorePages: false,
    });

    await fixture.whenStable();
    fixture.detectChanges();

    const badge = fixture.debugElement.query(By.directive(RiskCategoryBadgeComponent));
    expect(badge).toBeTruthy();
    expect(badge.injector.get(RiskCategoryBadgeComponent).code()).toBe('CR');
  });

  it('shows the columns in the order of the issue, with lookup names and collectors separated by commas', async () => {
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', { sidebar: { basisOfRecordName: { humanobservation: 'Menneskelig observasjon' }, behaviorName: { dead: 'Død' } } });
    translate.use('no');
    const httpTesting = TestBed.inject(HttpTestingController);
    httpTesting.expectOne('/api/Lookup/Categories').flush([]);
    httpTesting.expectOne('/api/Lookup/TaxonGroups').flush([]);
    httpTesting.expectOne('/api/Lookup/BasisOfRecords').flush([{ id: 1, name: 'humanobservation' }]);
    httpTesting.expectOne('/api/Lookup/Behaviors').flush([{ id: 3, name: 'dead' }]);
    httpTesting.expectOne('/api/Lookup/Areas').flush({
      counties: { areas: [{ fid: '42', name: 'Agder', isCurrent: true }] },
      municipalities: { areas: [{ fid: '4206', name: 'Farsund', isCurrent: true }] },
    });
    httpTesting.expectOne('/api/Search/Observation').flush({
      items: [
        {
          id: 1,
          basisOfRecordId: 1,
          individualCount: '3',
          behaviorId: 3,
          collector: 'Ola Nordmann|Kari Nordmann',
          municipalityId: '4206',
          countyId: '42',
          institution: 'Birdlife Norge',
          dataset: 'so2-birds hos Birdlife Norge',
        },
      ],
      pageNumber: 1,
      resultsPerPage: 10,
      lookaheadCount: 0,
      hasMorePages: false,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const texts = (selector: string) =>
      Array.from(fixture.nativeElement.querySelectorAll(selector) as NodeListOf<HTMLElement>, (cell) => cell.textContent?.trim());
    expect(texts('thead th')).toEqual([
      'listView.showObservation',
      'listView.registrationStatus',
      'listView.name',
      'listView.scientificName',
      'listView.author',
      'listView.taxonGroup',
      'listView.riskCategory',
      'listView.basisOfRecord',
      'listView.individualCount',
      'listView.behavior',
      'listView.date',
      'listView.collector',
      'listView.locality',
      'listView.precision',
      'listView.municipality',
      'listView.county',
      'listView.institution',
      'listView.dataset',
    ]);
    expect(texts('tbody td').slice(7)).toEqual([
      'Menneskelig observasjon',
      '3',
      'Død',
      '',
      'Ola Nordmann, Kari Nordmann',
      '',
      '',
      'Farsund',
      'Agder',
      'Birdlife Norge',
      'so2-birds hos Birdlife Norge',
    ]);
  });

  it('still shows the observations when the lookups fail, with the looked-up cells empty', async () => {
    const httpTesting = TestBed.inject(HttpTestingController);
    const serverError = { status: 500, statusText: 'Server Error' };
    for (const lookup of ['Categories', 'TaxonGroups', 'BasisOfRecords', 'Behaviors']) {
      httpTesting.expectOne(`/api/Lookup/${lookup}`).flush('error', serverError);
    }
    httpTesting.expectOne('/api/Lookup/Areas').flush({});
    httpTesting.expectOne('/api/Search/Observation').flush({
      items: [{ id: 1, preferredPopularName: 'munk', taxonGroupId: 1, categoryId: 10, basisOfRecordId: 1, behaviorId: 3 }],
      pageNumber: 1,
      resultsPerPage: 10,
      lookaheadCount: 0,
      hasMorePages: false,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const cells = Array.from(fixture.nativeElement.querySelectorAll('tbody td') as NodeListOf<HTMLElement>, (cell) =>
      cell.textContent?.trim(),
    );
    expect(cells[2]).toBe('munk');
    expect([cells[5], cells[6], cells[7], cells[9]]).toEqual(['', '', '', '']);
  });

  it('shows the registration status as a marker named in the interface language, with a tooltip', async () => {
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('en', {
      observationList: { found: 'Found', absent: 'Not found', notRecovered: 'Not recovered' },
      listView: { registrationStatusTooltip: 'Registration type: {{status}}' },
    });
    translate.use('en');
    await respond([
      { id: 1, registrationStatusId: 2 },
      { id: 2, registrationStatusId: 3 },
      { id: 3, registrationStatusId: 1 },
    ]);

    const markers = fixture.debugElement.queryAll(By.directive(RegistrationMarkerComponent));
    expect(markers.map((marker) => marker.injector.get(RegistrationMarkerComponent).status())).toEqual([
      'absent',
      'notRecovered',
      'found',
    ]);
    expect(markers.map((marker) => marker.nativeElement.getAttribute('aria-label'))).toEqual(['Not found', 'Not recovered', 'Found']);
    const cell = markers[0].nativeElement.closest('td') as HTMLElement;
    expect(cell.lang).toBe('en');
    expect(cell.querySelector('app-tooltip')?.textContent?.trim()).toBe('Registration type: Not found');
  });

  it('renders red-list and alien-species badges on the same observation', async () => {
    const httpTesting = TestBed.inject(HttpTestingController);
    httpTesting.expectOne('/api/Lookup/Categories').flush([
      { id: 1, name: 'Rødliste', categories: [{ id: 10, code: 'CR', name: 'Kritisk truet' }] },
      { id: 2, name: 'Fremmedart', categories: [{ id: 20, code: 'HI', name: 'Høy risiko' }] },
    ]);
    httpTesting.expectOne('/api/Lookup/TaxonGroups').flush([]);
    httpTesting.expectOne('/api/Lookup/BasisOfRecords').flush([]);
    httpTesting.expectOne('/api/Lookup/Behaviors').flush([]);
    httpTesting.expectOne('/api/Lookup/Areas').flush({});
    httpTesting.expectOne('/api/Search/Observation').flush({
      items: [{ id: 1, categoryId: 10, alienSpeciesCategoryId: 20 }],
      pageNumber: 1,
      resultsPerPage: 10,
      lookaheadCount: 0,
      hasMorePages: false,
    });

    await fixture.whenStable();
    fixture.detectChanges();

    const badges = fixture.debugElement.queryAll(By.directive(RiskCategoryBadgeComponent));
    expect(badges.map((badge) => badge.injector.get(RiskCategoryBadgeComponent).code())).toEqual(['CR', 'HI']);
  });

  describe('sorting', () => {
    const http = () => TestBed.inject(HttpTestingController);
    const observationRequest = () => http().expectOne('/api/Search/Observation');

    const header = (label: string): HTMLTableCellElement =>
      Array.from(fixture.nativeElement.querySelectorAll('thead th') as NodeListOf<HTMLTableCellElement>).find(
        (th) => th.textContent?.trim() === label,
      )!;
    const sortButton = (label: string): HTMLButtonElement => header(label).querySelector('button')!;

    function clickHeader(label: string): void {
      sortButton(label).click();
      fixture.detectChanges();
    }

    async function respondWith(items: ObservationDto[], response: Partial<PagedObservationResponse> = {}): Promise<void> {
      observationRequest().flush({ items, pageNumber: 1, resultsPerPage: 10, lookaheadCount: 0, hasMorePages: false, ...response });
      await fixture.whenStable();
      fixture.detectChanges();
    }

    it('marks the column the list is sorted by and toggles its direction', async () => {
      await respond([{ id: 1 }]);
      expect(header('listView.date').getAttribute('aria-sort')).toBe('descending');

      clickHeader('listView.date');

      const request = observationRequest();
      expect(request.request.body.sort).toEqual({ column: 'Date', descending: false, valueOrder: undefined });
      expect(header('listView.date').getAttribute('aria-sort')).toBe('ascending');
    });

    it('goes back to the first page when the order changes', async () => {
      await respond([{ id: 1 }]);
      component.onPageChange(3);
      fixture.detectChanges();
      await respondWith([{ id: 2 }]);

      clickHeader('listView.locality');

      const { body } = observationRequest().request;
      expect(body.pageNumber).toBe(1);
      expect(body.sort.column).toBe('Locality');
    });

    it('keeps the table and the focused header while the new order loads, and says what is being sorted', async () => {
      const translate = TestBed.inject(TranslateService);
      translate.setTranslation('no', { common: { sorting: 'Sorterer {{column}}' }, listView: { locality: 'Lokalitet' } });
      translate.use('no');
      await respond([{ id: 1, locality: 'Bø' }]);
      const button = sortButton('Lokalitet');
      button.focus();

      clickHeader('Lokalitet');

      expect(sortButton('Lokalitet')).toBe(button);
      expect(document.activeElement).toBe(button);
      expect(fixture.nativeElement.querySelector('tbody').textContent).toContain('Bø');
      const indicator = fixture.debugElement.query(By.directive(LoadingIndicatorComponent));
      expect(indicator.componentInstance.label()).toBe('Sorterer Lokalitet');

      await respondWith([{ id: 2, locality: 'Asker' }]);
      expect(fixture.nativeElement.querySelector('tbody').textContent).toContain('Asker');
      expect(fixture.nativeElement.querySelector('.loading-state')).toBeNull();
    });

    it('replaces the table with the loading indicator when another page loads', async () => {
      await respond([{ id: 1 }]);

      component.onPageChange(2);
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('.observations-table')).toBeNull();
    });

    it('sends the order of the names shown when only the client knows them', async () => {
      const translate = TestBed.inject(TranslateService);
      translate.setTranslation('no', { observationList: { found: 'Funn', absent: 'Ikke funnet', notRecovered: 'Ettersøkt' } });
      translate.use('no');
      await respond([{ id: 1 }]);

      clickHeader('listView.registrationStatus');

      expect(observationRequest().request.body.sort).toEqual({ column: 'RegistrationStatus', descending: false, valueOrder: [3, 1, 2] });
    });

    it('sorts the categories in the same order as the filter panel', async () => {
      await respond(
        [{ id: 1 }],
        [
          { id: 1, categories: [{ id: 9, code: 'LC' }, { id: 1, code: 'NE' }, { id: 14, code: 'CR' }] },
          { id: 2, categories: [{ id: 3, code: 'NR' }, { id: 8, code: 'SE' }] },
        ],
      );

      clickHeader('listView.riskCategory');

      expect(observationRequest().request.body.sort).toEqual({ column: 'Category', descending: false, valueOrder: [14, 9, 1, 8, 3] });
    });

    it('can only be sorted by date when the filter has too many observations', async () => {
      await respond([{ id: 1 }]);
      (await vi.waitFor(() => http().expectOne((r) => r.url === '/api/Search/FacetCounts'))).flush({
        total: MAX_SORTABLE_OBSERVATIONS + 1,
      });
      fixture.detectChanges();

      expect(sortButton('listView.locality').disabled).toBe(true);
      expect(sortButton('listView.date').disabled).toBe(false);
    });

    it('does not use the total of the previous filter while the new one loads', async () => {
      await respond([{ id: 1 }]);
      (await vi.waitFor(() => http().expectOne((r) => r.url === '/api/Search/FacetCounts'))).flush({
        total: MAX_SORTABLE_OBSERVATIONS + 1,
      });
      fixture.detectChanges();
      expect(sortButton('listView.locality').disabled).toBe(true);

      TestBed.inject(FilterStateService).toggleCategory(5);
      fixture.detectChanges();
      await respondWith([{ id: 2 }]);

      expect(sortButton('listView.locality').disabled).toBe(false);
    });

    it('keeps the table when the date is clicked twice before the list has loaded', async () => {
      await respond([{ id: 1 }]);
      const button = sortButton('listView.date');
      button.focus();

      clickHeader('listView.date');
      clickHeader('listView.date');

      expect(sortButton('listView.date')).toBe(button);
      expect(document.activeElement).toBe(button);
    });

    it('shows the list as newest first when the API could not sort that many', async () => {
      await respond([{ id: 1 }]);
      clickHeader('listView.locality');
      await respondWith([{ id: 2 }], { sortLimitExceeded: true });

      expect(header('listView.locality').getAttribute('aria-sort')).toBeNull();
      expect(header('listView.date').getAttribute('aria-sort')).toBe('descending');
      expect(sortButton('listView.locality').disabled).toBe(true);
    });
  });

  describe('show on map link', () => {
    const observation: ObservationDto = { id: 42, point: { east: 262000, north: 6650000 }, coordinatePrecisionInMeters: 100 };

    it('links to the observation through the observationId query parameter', async () => {
      const link = await respond([observation]);

      expect(link.getAttribute('href')).toBe('/?observationId=42');
      link.click();
      await fixture.whenStable();

      expect(TestBed.inject(Router).url).toBe('/?observationId=42');
    });

    it('asks the map to show the observation with its coordinate precision and switches to it', async () => {
      const shown = vi.fn();
      component.observationShown.subscribe(shown);
      const link = await respond([observation]);

      link.click();

      expect(TestBed.inject(MapViewService).requestedExtent()).toEqual([257000, 6645000, 267000, 6655000]);
      expect(shown).toHaveBeenCalled();
    });

    it('leaves the map as it is when the observation has no usable coordinate', async () => {
      const shown = vi.fn();
      component.observationShown.subscribe(shown);
      const link = await respond([{ ...observation, point: undefined }]);

      link.click();

      expect(TestBed.inject(MapViewService).requestedExtent()).toBeNull();
      expect(shown).toHaveBeenCalled();
    });

    it('names the species and date for screen readers, falling back to the scientific name', async () => {
      TestBed.inject(TranslateService).use('no');
      await respond([
        {
          ...observation,
          preferredPopularName: 'munk',
          scientificName: '<i>Sylvia atricapilla</i>',
          dateTimeCollected: '2026-05-21T10:00:00',
        },
        { id: 43, scientificName: '<i>Emberiza schoeniclus</i>' },
      ]);

      const links: HTMLAnchorElement[] = Array.from(fixture.nativeElement.querySelectorAll('.show-on-map'));

      expect(links.map((link) => link.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
        'listView.showOnMap munk 21. mai 2026',
        'listView.showOnMap Emberiza schoeniclus',
      ]);
      expect(links[0].querySelector<HTMLElement>('.adb-sr-only [lang]')?.textContent?.trim()).toBe('munk');
      expect(links[0].querySelector<HTMLElement>('.adb-sr-only [lang]')?.lang).toBe('no');
    });

    it('marks the link text with the interface language inside the Norwegian table body', async () => {
      TestBed.inject(TranslateService).use('en');
      const link = await respond([observation]);

      expect(link.lang).toBe('en');
    });

    it('leaves this tab as it is when the link is opened in a new one', () => {
      const shown = vi.fn();
      component.observationShown.subscribe(shown);

      component.showOnMap(observation, new MouseEvent('click', { metaKey: true }));

      expect(TestBed.inject(MapViewService).requestedExtent()).toBeNull();
      expect(shown).not.toHaveBeenCalled();
    });
  });

  describe('observation details', () => {
    function detailsPanel(): ListObservationDetailsComponent | undefined {
      return fixture.debugElement.query(By.directive(ListObservationDetailsComponent))?.componentInstance;
    }

    function detailsButton(id: number): HTMLElement {
      return fixture.nativeElement.querySelector(`.show-details[data-observation-id="${id}"]`);
    }

    async function openDetails(id: number): Promise<void> {
      detailsButton(id).click();
      fixture.detectChanges();
      await respondWithDetails(id);
    }

    async function respondWithDetails(id: number): Promise<void> {
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(`/api/observations/${id}`).flush({ id });
      // The details panel asks for annotations once the details have rendered.
      (await vi.waitFor(() => http.expectOne(`/api/observations/${id}/annotations`))).flush([]);
      await fixture.whenStable();
    }

    it('opens the observation beside the list, stepping through the rows on the page', async () => {
      await respond([{ id: 41 }, { id: 42 }, { id: 43 }]);
      expect(detailsPanel()).toBeUndefined();

      await openDetails(42);

      expect(detailsPanel()?.observationId()).toBe(42);
      expect(detailsPanel()?.observationIds()).toEqual([41, 42, 43]);
    });

    it('marks the row of the observation shown as current', async () => {
      await respond([{ id: 41 }, { id: 42 }]);
      const rows = (): (string | null)[] =>
        [...fixture.nativeElement.querySelectorAll('tbody tr')].map((row: HTMLElement) => row.getAttribute('aria-current'));
      expect(rows()).toEqual([null, null]);

      await openDetails(42);
      fixture.detectChanges();

      expect(rows()).toEqual([null, 'true']);
    });

    it('names the species and date for screen readers', async () => {
      TestBed.inject(TranslateService).use('no');
      await respond([{ id: 42, preferredPopularName: 'munk', dateTimeCollected: '2026-05-21T10:00:00' }]);

      expect(detailsButton(42).textContent?.replace(/\s+/g, ' ').trim()).toBe('listView.showDetails munk 21. mai 2026');
      expect(detailsButton(42).querySelector<HTMLElement>('.adb-sr-only [lang]')?.lang).toBe('no');
    });

    it('returns focus to the row of the last observation shown when closed', async () => {
      await respond([{ id: 41 }, { id: 42 }]);
      await openDetails(41);
      detailsPanel()?.observationId.set(42);
      fixture.detectChanges();
      await respondWithDetails(42);
      await customElements.whenDefined('adb-button');
      const rowButton = detailsButton(42).shadowRoot!.querySelector('button')!;
      const focus = vi.spyOn(rowButton, 'focus');

      detailsPanel()?.closed.emit();
      await fixture.whenStable();

      expect(detailsPanel()).toBeUndefined();
      expect(focus).toHaveBeenCalled();
    });
  });

  describe('onPageChange', () => {
    it('should update page number', () => {
      component.onPageChange(3);
      expect(component.pageNumber()).toBe(3);
    });
  });

  describe('onPageSizeChange', () => {
    it('should update results per page', () => {
      component.onPageSizeChange(25);
      expect(component.resultsPerPage()).toBe(25);
    });

    it('should reset page to 1', () => {
      component.onPageChange(5);
      component.onPageSizeChange(50);
      expect(component.pageNumber()).toBe(1);
    });
  });

  describe('totalVisiblePages', () => {
    it('should default to current page when no response', () => {
      expect(component.totalVisiblePages()).toBe(1);
    });
  });

  describe('hasMorePages', () => {
    it('should default to false when no response', () => {
      expect(component.hasMorePages()).toBe(false);
    });
  });

  describe('filter change resets page', () => {
    it('should reset pageNumber to 1 when category filter changes', () => {
      const filterState = TestBed.inject(FilterStateService);

      component.onPageChange(5);
      expect(component.pageNumber()).toBe(5);

      filterState.toggleCategory(1);
      fixture.detectChanges();

      expect(component.pageNumber()).toBe(1);
    });

    it.each([
      ['a species', (state: FilterStateService) => state.addTaxon(42)],
      ['the identification filter', (state: FilterStateService) => state.setIdentificationFilter('uncertain')],
      ['the origin filter', (state: FilterStateService) => state.setOriginFilter('introduced')],
      ['a protected area', (state: FilterStateService) => state.addRestrictedArea('Naturbase VV00001234')],
    ])('should reset pageNumber to 1 when %s is picked', (_, change) => {
      const filterState = TestBed.inject(FilterStateService);
      component.onPageChange(4);

      change(filterState);
      fixture.detectChanges();

      expect(component.pageNumber()).toBe(1);
    });

    it('should reset pageNumber to 1 when descendant taxa are left out of a species filter', () => {
      const filterState = TestBed.inject(FilterStateService);
      filterState.addTaxon(42);
      fixture.detectChanges();
      component.onPageChange(4);

      filterState.setIncludeDescendantTaxa(false);
      fixture.detectChanges();

      expect(component.pageNumber()).toBe(1);
    });

    it('should stay on the page when only a display name arrives', () => {
      const filterState = TestBed.inject(FilterStateService);
      filterState.addProject({ id: 9, name: '' });
      fixture.detectChanges();
      component.onPageChange(4);

      filterState.setProjectName(9, 'Prosjekt 9');
      fixture.detectChanges();

      expect(component.pageNumber()).toBe(4);
    });

    it('should stay on page 1 if already on page 1 when filter changes', () => {
      const filterState = TestBed.inject(FilterStateService);

      expect(component.pageNumber()).toBe(1);

      filterState.toggleCategory(2);
      fixture.detectChanges();

      expect(component.pageNumber()).toBe(1);
    });
  });
});
