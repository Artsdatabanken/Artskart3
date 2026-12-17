import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ObservationTreeComponent } from './observation-tree.component';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { buildObservationTree, PageState, SpeciesObservationLookup } from '../observation-list.component/observation-list.model';
import { ObservationSummaryItemDto } from '@shared/types/api.types';
import { By } from '@angular/platform-browser';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { Tree } from '@angular/aria/tree';

const observations = (first: number, length: number): ObservationSummaryItemDto[] =>
  Array.from({ length }, (_, index) => ({ id: first + index, locationId: 5 }));
/** One loaded observation per species, with the taxon's ID. */
const oneEach: SpeciesObservationLookup = (query) => ({ items: observations(query.taxonId, 1), next: null });
const nodes = (observationsOf: SpeciesObservationLookup = oneEach, count = 1) =>
  buildObservationTree(
    [
      {
        locationId: 5,
        taxonId: 1,
        preferredPopularName: 'Lav',
        taxonGroupId: 1,
        taxonGroupName: 'Lav',
        categoryCode: 'VU',
        categoryTypeId: 1,
        count,
      },
      { locationId: 5, taxonId: 2, preferredPopularName: 'Sopp', taxonGroupId: 2, taxonGroupName: 'Sopp', count: 1 },
    ],
    'taxonGroup',
    'no',
    (key) => key,
    () => '2024',
    observationsOf,
  );

describe('ObservationTreeComponent', () => {
  let component: ObservationTreeComponent;
  let fixture: ComponentFixture<ObservationTreeComponent>;

  const create = async (openFirstSection = false) => {
    fixture = TestBed.createComponent(ObservationTreeComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('nodes', nodes());
    fixture.componentRef.setInput('openFirstSection', openFirstSection);
    await fixture.whenStable();
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ObservationTreeComponent, TranslateModule.forRoot()],
    }).compileComponents();
    await create();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  const rows = (): HTMLElement[] => [...fixture.nativeElement.querySelectorAll('[role="treeitem"]')];
  const press = async (element: HTMLElement, key: string) => {
    element.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true }));
    await fixture.whenStable();
  };

  it('starts with headings open and lazy status children collapsed', () => {
    expect(rows()).toHaveLength(4);
    expect(rows()[0].getAttribute('aria-expanded')).toBe('true');
    expect(rows()[1].getAttribute('aria-expanded')).toBe('false');
    expect(rows().filter((row) => row.tabIndex === 0)).toHaveLength(1);
  });

  it('separates thousands in the counts', async () => {
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', { observationList: { registrations: '{{number}} registreringer' } });
    translate.use('no');
    fixture.componentRef.setInput('nodes', nodes(oneEach, 1234));
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('.group-detail').textContent).toBe('1\u00a0234 registreringer');
    expect(rows()[1].querySelector('.label')!.textContent).toContain('(1\u00a0234)');
  });

  it('shows the coordinate precision under locality headings that have one', async () => {
    expect(fixture.nativeElement.querySelector('.precision')).toBeNull();
    fixture.componentRef.setInput(
      'nodes',
      buildObservationTree(
        [
          { taxonId: 1, preferredPopularName: 'Lav', locationId: 5, locality: 'Åsen', coordinatePrecision: 100, count: 1 },
          { taxonId: 1, preferredPopularName: 'Lav', locationId: 6, locality: 'Bø', coordinatePrecision: null, count: 1 },
        ],
        'location',
        'no',
        (key) => key,
        () => '2024',
      ),
    );
    await fixture.whenStable();
    const precision: HTMLElement[] = [...fixture.nativeElement.querySelectorAll('.precision')];
    expect(precision).toHaveLength(1);
    expect(precision[0].closest('[role="treeitem"]')?.textContent).toContain('Åsen');
  });

  it('pins headings open for clicks and keyboard collapse', async () => {
    rows()[0].click();
    await fixture.whenStable();
    await press(rows()[0], 'ArrowLeft');
    expect(rows()[0].getAttribute('aria-expanded')).toBe('true');
  });

  it('uses the shared badge for species while keeping status indicators as dots', async () => {
    rows()[1].click();
    await fixture.whenStable();
    const badges = fixture.debugElement.queryAll(By.directive(RiskCategoryBadgeComponent));
    expect(badges).toHaveLength(1);
    expect(badges[0].injector.get(RiskCategoryBadgeComponent).code()).toBe('VU');
    expect(badges[0].nativeElement.getAttribute('aria-label')).toBe('VU: observationList.categories.VU');
    expect(fixture.nativeElement.querySelector('.dot.VU')).not.toBeNull();
  });

  it('describes the status dots in one tooltip', () => {
    const categories: HTMLElement = rows()[1].querySelector('.categories')!;
    const tooltip: HTMLElement = fixture.nativeElement.querySelector(`#${categories.getAttribute('aria-describedby')}`);
    expect(tooltip.textContent?.trim()).toBe('observationList.categorySummary.redList');
    expect(categories.querySelector('.dot')?.hasAttribute('title')).toBe(false);
    expect(fixture.nativeElement.querySelectorAll('app-tooltip')).toHaveLength(1);
  });

  it('expands whole rows and activates observation leaves without changing tree selection', async () => {
    const root = fixture.nativeElement.querySelector('[role="tree"]');
    const tree = fixture.debugElement.query(By.directive(Tree)).injector.get(Tree);
    const activated = vi.fn();
    component.observationActivated.subscribe(activated);
    rows()[1].click();
    await fixture.whenStable();
    expect(rows()).toHaveLength(5);
    await press(rows()[2], 'Enter');
    expect(rows()).toHaveLength(6);
    expect(rows()[3].classList.contains('leaf')).toBe(true);
    await press(rows()[3], 'Enter');
    expect(activated).toHaveBeenLastCalledWith(1);
    await press(rows()[3], ' ');
    rows()[3].click();
    expect(activated).toHaveBeenCalledTimes(3);
    expect(rows()[3].getAttribute('aria-selected')).toBeNull();
    rows()[3].focus();
    fixture.componentRef.setInput('resetKey', 'new-selection');
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[role="tree"]')).toBe(root);
    expect(fixture.debugElement.query(By.directive(Tree)).injector.get(Tree)).toBe(tree);
    expect(rows()).toHaveLength(4);
    expect(document.activeElement).toBe(rows()[0]);
    expect(rows().filter((row) => row.tabIndex === 0)).toEqual([rows()[0]]);
    await press(rows()[0], 'ArrowDown');
    expect(document.activeElement).toBe(rows()[1]);
  });

  it('preserves expansion and focus when node data updates without a reset', async () => {
    rows()[1].click();
    await fixture.whenStable();
    await press(rows()[2], 'Enter');
    const leaf = rows()[3];
    leaf.focus();
    fixture.componentRef.setInput('nodes', structuredClone(component.nodes()));
    await fixture.whenStable();
    expect(rows()).toHaveLength(6);
    expect(rows()[3]).toBe(leaf);
    expect(document.activeElement).toBe(leaf);
    expect(component.expandedNodeIds().size).toBe(2);
  });

  it('resets branches without stealing focus from outside the tree or recreating the root', async () => {
    rows()[1].click();
    await fixture.whenStable();
    await press(rows()[2], 'Enter');
    const root = fixture.nativeElement.querySelector('[role="tree"]');
    const outside = document.createElement('button');
    document.body.append(outside);
    try {
      outside.focus();
      fixture.componentRef.setInput('resetKey', 'another-selection');
      await fixture.whenStable();
      expect(fixture.nativeElement.querySelector('[role="tree"]')).toBe(root);
      expect(rows()).toHaveLength(4);
      expect(component.expandedNodeIds().size).toBe(0);
      expect(document.activeElement).toBe(outside);
      rows()[1].click();
      await fixture.whenStable();
      expect(rows()).toHaveLength(5);
      expect(rows()[2].getAttribute('aria-expanded')).toBe('false');
    } finally {
      outside.remove();
    }
  });

  it('keeps descendants collapsed when a parent branch is closed and reopened', async () => {
    rows()[1].click();
    await fixture.whenStable();
    await press(rows()[2], 'Enter');
    expect(rows()).toHaveLength(6);
    rows()[1].click();
    await fixture.whenStable();
    expect(rows()).toHaveLength(4);
    rows()[1].click();
    await fixture.whenStable();
    expect(rows()).toHaveLength(5);
    expect(rows()[2].getAttribute('aria-expanded')).toBe('false');
  });

  it('opens the first section of each group while keeping species collapsed', async () => {
    await create(true);
    expect(rows()).toHaveLength(6);
    expect(rows()[1].getAttribute('aria-expanded')).toBe('true');
    expect(rows()[2].getAttribute('aria-expanded')).toBe('false');
  });

  it('keeps user changes to the default sections until a reset', async () => {
    await create(true);
    rows()[1].click();
    await fixture.whenStable();
    expect(rows()).toHaveLength(5);
    fixture.componentRef.setInput('nodes', structuredClone(component.nodes()));
    await fixture.whenStable();
    expect(rows()).toHaveLength(5);
    fixture.componentRef.setInput('resetKey', 'another-selection');
    await fixture.whenStable();
    expect(rows()).toHaveLength(6);
  });

  it('navigates across groups with arrow keys and Home/End', async () => {
    rows()[0].click();
    await fixture.whenStable();
    await press(rows()[0], 'ArrowDown');
    expect(document.activeElement).toBe(rows()[1]);
    await press(rows()[1], 'End');
    expect(document.activeElement).toBe(rows().at(-1));
    await press(rows().at(-1)!, 'Home');
    expect(document.activeElement).toBe(rows()[0]);
  });

  it('keeps independent branches open and returns to the parent on Left', async () => {
    rows()[1].click();
    await fixture.whenStable();
    rows().at(-1)!.click();
    await fixture.whenStable();
    expect(rows().filter((row) => !row.classList.contains('group-heading') && row.getAttribute('aria-expanded') === 'true')).toHaveLength(
      2,
    );
    await press(rows().at(-1)!, 'Home');
    await press(rows()[0], 'ArrowDown');
    await press(rows()[1], 'ArrowRight');
    await press(rows()[2], 'ArrowLeft');
    expect(document.activeElement).toBe(rows()[1]);
  });

  it('asks for the first page when a species without observations opens', async () => {
    const requested = vi.fn();
    component.pageRequested.subscribe(requested);
    fixture.componentRef.setInput(
      'nodes',
      nodes(() => ({ items: [], next: { page: 0, state: 'idle' } })),
    );
    await fixture.whenStable();
    rows()[1].click();
    await fixture.whenStable();
    rows()[2].click();
    await fixture.whenStable();
    expect(requested).toHaveBeenCalledExactlyOnceWith({ query: component.nodes()[0].children[0].children[0].query, page: 0 });
    expect(rows()[3].classList.contains('more')).toBe(true);
    expect(rows()[3].textContent).toContain('observationList.showMore');
  });

  it('asks for the next page from the show more row and focuses its first observation once loaded', async () => {
    const requested = vi.fn();
    component.pageRequested.subscribe(requested);
    const firstPage = (state: PageState) => nodes(() => ({ items: observations(1, 25), next: { page: 1, state } }), 26);
    fixture.componentRef.setInput('nodes', firstPage('idle'));
    await fixture.whenStable();
    rows()[1].click();
    await fixture.whenStable();
    rows()[2].click();
    await fixture.whenStable();
    expect(requested).not.toHaveBeenCalled();
    const more = rows()[28];
    expect(more.classList.contains('more')).toBe(true);
    more.focus();
    await press(more, 'Enter');
    const query = component.nodes()[0].children[0].children[0].query;
    expect(requested).toHaveBeenCalledExactlyOnceWith({ query, page: 1 });

    const status = () => fixture.nativeElement.querySelector('.sr-only[role="status"]').textContent.trim();
    expect(status()).toBe('');
    fixture.componentRef.setInput('nodes', firstPage('loading'));
    await fixture.whenStable();
    rows()[28].click();
    expect(requested).toHaveBeenCalledOnce();
    expect(rows()[28]).toBe(more);
    expect(document.activeElement).toBe(more);
    expect(status()).toBe('observationList.loading');

    fixture.componentRef.setInput('nodes', firstPage('error'));
    await fixture.whenStable();
    expect(status()).toBe('observationList.pageError');
    rows()[28].click();
    expect(requested).toHaveBeenCalledTimes(2);

    fixture.componentRef.setInput(
      'nodes',
      nodes(() => ({ items: observations(1, 26), next: null }), 26),
    );
    await fixture.whenStable();
    expect(rows()[28].dataset['observationId']).toBe('26');
    expect(document.activeElement).toBe(rows()[28]);
    expect(status()).toBe('');
  });

  it('leaves focus where the user moved it while the next page loaded', async () => {
    fixture.componentRef.setInput(
      'nodes',
      nodes(() => ({ items: observations(1, 25), next: { page: 1, state: 'idle' } }), 30),
    );
    await fixture.whenStable();
    rows()[1].click();
    await fixture.whenStable();
    rows()[2].click();
    await fixture.whenStable();
    rows()[28].focus();
    await press(rows()[28], 'Enter');
    fixture.componentRef.setInput(
      'nodes',
      nodes(() => ({ items: observations(1, 25), next: { page: 1, state: 'loading' } }), 30),
    );
    await fixture.whenStable();
    rows()[3].focus();
    fixture.componentRef.setInput(
      'nodes',
      nodes(() => ({ items: observations(1, 30), next: null }), 30),
    );
    await fixture.whenStable();
    expect(rows()[28].dataset['observationId']).toBe('26');
    expect(document.activeElement).toBe(rows()[3]);
  });
});
