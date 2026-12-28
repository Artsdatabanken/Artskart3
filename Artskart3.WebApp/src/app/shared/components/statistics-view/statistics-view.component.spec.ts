import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { STATISTICS_FILTER_DEBOUNCE_MS, STATISTICS_PAGE_SIZE, StatisticsViewComponent } from './statistics-view.component';
import { FilterStateService } from '../../services/filter-state/filter-state.service';
import { SearchFilterService } from '../../services/search-filter/search-filter.service';
import { ViewPreferencesService } from '../../services/view-preferences/view-preferences.service';
import { StatisticsOverviewDto, StatisticsSpeciesDto, StatisticsSpeciesPageDto } from '../../types/api.types';

const OVERVIEW_URL = '/api/Statistics/Overview';
const SPECIES_URL = '/api/Statistics/Species';
const STATISTICS_SECTIONS_KEY = 'artskart.statistics.openSections';
/** One full page and part of the next. */
const TOTAL = STATISTICS_PAGE_SIZE + 10;

const filterSettled = () => new Promise((resolve) => setTimeout(resolve, STATISTICS_FILTER_DEBOUNCE_MS + 50));

function speciesRows(from: number, count: number): StatisticsSpeciesDto[] {
  return Array.from({ length: count }, (_, i) => ({
    taxonId: from + i,
    scientificName: `Art ${from + i}`,
    author: 'Linnaeus, 1758',
    popularName: `art ${from + i}`,
    categoryId: null,
    count: 1000 - i,
  }));
}

function overview(partial: Partial<StatisticsOverviewDto> = {}): StatisticsOverviewDto {
  return { years: [], institutions: [], taxonGroups: [], ...partial };
}

describe('StatisticsViewComponent', () => {
  let component: StatisticsViewComponent;
  let fixture: ComponentFixture<StatisticsViewComponent>;
  let httpTesting: HttpTestingController;

  const text = (): string => fixture.nativeElement.textContent.replace(/\s+/g, ' ');
  const tables = (): HTMLTableElement[] => [...fixture.nativeElement.querySelectorAll('table')];
  const accordionItems = (): (HTMLElement & { open: boolean })[] => {
    const root = fixture.nativeElement as HTMLElement;
    return [...root.querySelectorAll<HTMLElement & { open: boolean }>('adb-accordion-item')];
  };
  const bodyRows = (table: HTMLTableElement): string[][] =>
    [...table.querySelectorAll('tbody tr')].map((row) => [...row.querySelectorAll('td')].map((cell) => cell.textContent!.trim()));

  function speciesRequest(): TestRequest {
    return httpTesting.expectOne((r) => r.url === SPECIES_URL);
  }

  /** Waits out the filter debounce until the request is sent. */
  function nextRequest(url: string): Promise<TestRequest> {
    return vi.waitFor(() => {
      fixture.detectChanges();
      return httpTesting.expectOne((r) => r.url === url);
    });
  }

  async function respond(overviewResponse: StatisticsOverviewDto, species: StatisticsSpeciesPageDto): Promise<void> {
    fixture.detectChanges();
    httpTesting.expectOne((r) => r.url === OVERVIEW_URL).flush(overviewResponse);
    speciesRequest().flush(species);
    await fixture.whenStable();
  }

  beforeEach(async () => {
    localStorage.removeItem(STATISTICS_SECTIONS_KEY);
    await TestBed.configureTestingModule({
      imports: [StatisticsViewComponent, TranslateModule.forRoot()],
      schemas: [CUSTOM_ELEMENTS_SCHEMA],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    TestBed.inject(TranslateService).use('no');
    httpTesting = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(StatisticsViewComponent);
    component = fixture.componentInstance;

    fixture.detectChanges();
    httpTesting.match('/api/Lookup/Categories').forEach((r) =>
      r.flush([
        { id: 1, name: 'Rødliste', categories: [{ id: 6, code: 'LC' }, { id: 5, code: 'NT', name: 'Nær truet' }] },
        { id: 2, name: 'Fremmedart', categories: [{ id: 7, code: 'HI', name: 'Høy risiko' }] },
      ]),
    );
    httpTesting.match('/api/Lookup/Institutions').forEach((r) => r.flush([{ id: 7, name: 'Birdlife Norge' }]));
    httpTesting.match('/api/Lookup/TaxonGroups').forEach((r) =>
      r.flush([
        { id: 1, name: 'Sopper' },
        { id: 2, name: 'Alger' },
      ]),
    );
  });

  it('asks for the overview and the first page of species with the current filter', () => {
    fixture.detectChanges();

    const overviewRequest = httpTesting.expectOne((r) => r.url === OVERVIEW_URL);
    const species = speciesRequest();
    expect(overviewRequest.request.body).toEqual(TestBed.inject(SearchFilterService).observationFilter());
    expect(species.request.params.get('skip')).toBe('0');
    expect(species.request.params.get('take')).toBe(String(STATISTICS_PAGE_SIZE));
  });

  it('opens only species by default and remembers sections the user opens', () => {
    const [species, years, institutions, taxonGroups] = accordionItems();

    expect([species.open, years.open, institutions.open, taxonGroups.open]).toEqual([true, false, false, false]);

    years.open = true;
    years.dispatchEvent(new Event('toggle', { bubbles: true }));
    fixture.detectChanges();

    expect(TestBed.inject(ViewPreferencesService).openStatisticsSections()).toEqual(new Set(['species', 'years']));
    expect(localStorage.getItem(STATISTICS_SECTIONS_KEY)).toBe(JSON.stringify(['species', 'years']));
  });

  it('shows each species with its names, category and count', async () => {
    await respond(overview(), {
      total: 1,
      species: [{
        taxonId: 1, scientificName: '<i>Salmo salar</i>', author: 'Linnaeus, 1758', popularName: 'laks',
        categoryId: 5, alienSpeciesCategoryId: 7, count: 3518,
      }],
    });

    const [species] = tables();
    const [[popularName, scientificName, author, categories, count]] = bodyRows(species);
    expect([popularName, scientificName, author, count]).toEqual(['laks', 'Salmo salar', 'Linnaeus, 1758', '3 518']);
    expect(categories).toContain('observationList.categories.NT');
    expect(categories).toContain('observationList.categories.HI');
    expect(species.querySelector('i')?.textContent).toBe('Salmo salar');
    expect(species.querySelectorAll('app-risk-category-badge')).toHaveLength(2);
  });

  it('appends the next page of species and announces how many are shown', async () => {
    await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });

    component.loadMoreSpecies();
    const next = speciesRequest();
    expect(next.request.params.get('skip')).toBe(String(STATISTICS_PAGE_SIZE));
    next.flush({ total: TOTAL, species: speciesRows(STATISTICS_PAGE_SIZE + 1, 10) });
    await fixture.whenStable();

    expect(bodyRows(tables()[0]).length).toBe(TOTAL);
    expect(component.announcement()).toBe('statistics.species.showing');
    expect(fixture.nativeElement.querySelector('.table-footer adb-button')).toBeNull();
  });

  it('keeps the loaded species when the next page fails', async () => {
    await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });

    component.loadMoreSpecies();
    speciesRequest().flush('Feil', { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();

    expect(bodyRows(tables()[0]).length).toBe(STATISTICS_PAGE_SIZE);
    expect(text()).toContain('statistics.loadMoreFailed');
  });

  it('starts over from the first page of species when the filter changes', async () => {
    await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });
    component.loadMoreSpecies();
    speciesRequest().flush({ total: TOTAL, species: speciesRows(STATISTICS_PAGE_SIZE + 1, 10) });
    await fixture.whenStable();

    TestBed.inject(FilterStateService).toggleCategory(5);
    await nextRequest(OVERVIEW_URL);
    expect(speciesRequest().request.params.get('skip')).toBe('0');
  });

  it('waits for the filter to settle before counting', async () => {
    await respond(overview(), { total: 0, species: [] });

    TestBed.inject(FilterStateService).toggleCategory(5);
    TestBed.inject(FilterStateService).toggleCategory(6);
    fixture.detectChanges();
    httpTesting.expectNone((r) => r.url === OVERVIEW_URL);

    const request = await nextRequest(OVERVIEW_URL);
    expect(request.request.body.categoryIds).toEqual(expect.arrayContaining([5, 6]));
  });

  it('keeps "load more" enabled while the next page loads, so it keeps keyboard focus', async () => {
    await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });

    component.loadMoreSpecies();
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector('.table-footer adb-button');
    expect(button.disabled).toBeFalsy();
    expect(button.textContent).toContain('common.loading');
    speciesRequest().flush({ total: TOTAL, species: [] });
  });

  it('skips species the previous page already showed', async () => {
    await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });

    component.loadMoreSpecies();
    speciesRequest().flush({ total: TOTAL, species: speciesRows(STATISTICS_PAGE_SIZE, 11) });
    await fixture.whenStable();

    expect(bodyRows(tables()[0]).length).toBe(TOTAL);
  });

  it('shows years newest first, one page at a time', async () => {
    const years = Array.from({ length: TOTAL }, (_, i) => ({ year: 2026 - i, count: i + 1 }));
    await respond(overview({ years }), { total: 0, species: [] });

    const yearTable = () => tables()[1];
    expect(bodyRows(yearTable()).length).toBe(STATISTICS_PAGE_SIZE);
    expect(bodyRows(yearTable())[0]).toEqual(['2026', '1']);

    component.showMore('years');
    await fixture.whenStable();

    expect(bodyRows(yearTable()).length).toBe(TOTAL);
    expect(component.announcement()).toBe('statistics.years.showing');
  });

  it('names the data suppliers from the lookup', async () => {
    await respond(overview({ institutions: [{ id: 7, count: 30053353, speciesCount: 886 }] }), { total: 0, species: [] });

    expect(bodyRows(tables()[2])).toEqual([['Birdlife Norge', '30 053 353', '886']]);
  });

  it('shows the id of a data supplier or taxon group the lookup does not know', async () => {
    await respond(
      overview({ institutions: [{ id: 99, count: 1, speciesCount: 1 }], taxonGroups: [{ id: 98, count: 1 }] }),
      { total: 0, species: [] },
    );

    expect(bodyRows(tables()[2])[0][0]).toBe('99');
    expect(bodyRows(tables()[3])[0][0]).toBe('98');
  });

  it('lists the taxon groups alphabetically with their share of the selection', async () => {
    await respond(
      overview({
        taxonGroups: [
          { id: 1, count: 3 },
          { id: 2, count: 1 },
        ],
      }),
      { total: 0, species: [] },
    );

    expect(bodyRows(tables()[3])).toEqual([
      ['Alger', '1', '25,00 %'],
      ['Sopper', '3', '75,00 %'],
    ]);
  });

  describe('sorting', () => {
    function clickHeader(table: number, column: number): HTMLButtonElement {
      const button = tables()[table].querySelectorAll('thead th')[column].querySelector('button')!;
      button.focus();
      button.click();
      fixture.detectChanges();
      return button;
    }

    it('asks the API for the species in the new order and keeps the table while it loads', async () => {
      await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });

      const button = clickHeader(0, 0);

      const request = speciesRequest();
      expect(request.request.params.get('sortBy')).toBe('PopularName');
      expect(request.request.params.get('descending')).toBe('false');
      expect(request.request.params.get('skip')).toBe('0');
      expect(bodyRows(tables()[0]).length).toBe(STATISTICS_PAGE_SIZE);
      expect(document.activeElement).toBe(button);

      request.flush({ total: 1, species: speciesRows(50, 1) });
      await fixture.whenStable();
      expect(bodyRows(tables()[0])[0][0]).toBe('art 50');
      httpTesting.expectNone((r) => r.url === OVERVIEW_URL);
    });

    it('loads more species in the same order', async () => {
      await respond(overview(), { total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });
      clickHeader(0, 2);
      speciesRequest().flush({ total: TOTAL, species: speciesRows(1, STATISTICS_PAGE_SIZE) });
      await fixture.whenStable();

      component.loadMoreSpecies();

      const { params } = speciesRequest().request;
      expect([params.get('sortBy'), params.get('skip')]).toEqual(['Author', String(STATISTICS_PAGE_SIZE)]);
    });

    it('sorts the categories in the same order as the filter panel', async () => {
      await respond(overview(), { total: 1, species: speciesRows(1, 1) });

      clickHeader(0, 3);

      const { params } = speciesRequest().request;
      expect(params.get('sortBy')).toBe('Category');
      expect(params.getAll('categoryOrder')).toEqual(['5', '6', '7']);
    });

    it('sorts the short tables without asking the API', async () => {
      await respond(
        overview({
          years: [
            { year: 2026, count: 1 },
            { year: 2025, count: 9 },
          ],
          institutions: [
            { id: 8, count: 5, speciesCount: 1 },
            { id: 7, count: 3, speciesCount: 2 },
          ],
          taxonGroups: [
            { id: 1, count: 3 },
            { id: 2, count: 1 },
          ],
        }),
        { total: 0, species: [] },
      );

      clickHeader(1, 1);
      clickHeader(2, 2);
      clickHeader(3, 2);

      expect(bodyRows(tables()[1]).map(([year]) => year)).toEqual(['2025', '2026']);
      expect(bodyRows(tables()[2]).map(([name]) => name)).toEqual(['Birdlife Norge', '8']);
      expect(bodyRows(tables()[3]).map(([name]) => name)).toEqual(['Sopper', 'Alger']);
    });
  });

  it('offers a retry when the statistics could not be loaded', async () => {
    fixture.detectChanges();
    httpTesting.expectOne((r) => r.url === OVERVIEW_URL).flush('Feil', { status: 503, statusText: 'Service Unavailable' });
    speciesRequest().flush({ total: 0, species: [] });
    await fixture.whenStable();

    expect(text()).toContain('statistics.failed');
    fixture.nativeElement.querySelector('.failed adb-button').click();
    fixture.detectChanges();
    httpTesting.expectOne((r) => r.url === OVERVIEW_URL);
  });

  it('hides the error while the species load again', async () => {
    fixture.detectChanges();
    httpTesting.expectOne((r) => r.url === OVERVIEW_URL).flush(overview());
    speciesRequest().flush('Feil', { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();
    expect(text()).toContain('statistics.failed');

    fixture.nativeElement.querySelector('.failed adb-button').click();
    fixture.detectChanges();

    expect(text()).not.toContain('statistics.failed');
    speciesRequest().flush({ total: 1, species: speciesRows(1, 1) });
    await fixture.whenStable();
    expect(bodyRows(tables()[0]).length).toBe(1);
  });

  it('sends nothing while hidden, and catches up when shown again', async () => {
    await respond(overview(), { total: 0, species: [] });

    fixture.componentRef.setInput('active', false);
    TestBed.inject(FilterStateService).toggleCategory(5);
    await filterSettled();
    fixture.detectChanges();
    await fixture.whenStable();
    httpTesting.expectNone((r) => r.url === OVERVIEW_URL || r.url === SPECIES_URL);

    fixture.componentRef.setInput('active', true);
    await nextRequest(OVERVIEW_URL);
    speciesRequest();
  });
});
