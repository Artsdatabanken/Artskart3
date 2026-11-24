import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { Observable, of, throwError } from 'rxjs';
import '@artsdatabanken/components';
import { LoggingService } from '@shared/logging.service';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationAnnotationDto } from '@shared/types/api.types';
import { ObservationDetailsComponent } from './observation-details.component';

interface DesignSystemElement extends HTMLElement {
  readonly updateComplete: Promise<boolean>;
}

describe('ObservationDetails', () => {
  const getAnnotations = vi.fn<(id: number) => Observable<ObservationAnnotationDto[]>>();

  beforeEach(() => {
    getAnnotations.mockReset().mockReturnValue(of([]));
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  async function settle(fixture: ComponentFixture<ObservationDetailsComponent>): Promise<void> {
    await fixture.whenStable();
    const host: HTMLElement = fixture.nativeElement;
    const elements = host.querySelectorAll<DesignSystemElement>('adb-icon-button, adb-minimal-button, adb-accordion-item');
    await Promise.all([...elements].map((element) => element.updateComplete));
  }

  function headerButtons(fixture: ComponentFixture<ObservationDetailsComponent>): HTMLButtonElement[] {
    const element: HTMLElement = fixture.nativeElement;
    return [...element.querySelectorAll('.navigation adb-icon-button, .navigation adb-minimal-button')].map((host) =>
      host.shadowRoot!.querySelector('button')!,
    );
  }

  function accordionDetails(fixture: ComponentFixture<ObservationDetailsComponent>): HTMLDetailsElement[] {
    const element: HTMLElement = fixture.nativeElement;
    return [...element.querySelectorAll('adb-accordion-item')].map((host) => host.shadowRoot!.querySelector('details')!);
  }

  async function create() {
    await TestBed.configureTestingModule({
      imports: [ObservationDetailsComponent, TranslateModule.forRoot()],
      providers: [{ provide: ObservationService, useValue: { getAnnotations } }],
    }).compileComponents();
    const fixture = TestBed.createComponent(ObservationDetailsComponent);
    fixture.componentRef.setInput('observationId', 42);
    fixture.componentRef.setInput('detail', { id: 42, scientificName: 'Vulpes vulpes', images: [] });
    fixture.componentRef.setInput('state', 'ready');
    await settle(fixture);
    return fixture;
  }

  it('starts with only the first section open without inventing validation, coordinates or photos', async () => {
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelectorAll('adb-accordion')).toHaveLength(1);
    expect(element.querySelectorAll('[ngAccordionGroup], [ngAccordionTrigger]')).toHaveLength(0);
    expect(accordionDetails(fixture)).toHaveLength(3);
    expect(accordionDetails(fixture).map((details) => details.open)).toEqual([true, false, false]);
    expect(element.textContent).toContain('observationDetails.noCoordinates');
    expect(element.textContent).not.toContain('observationDetails.validated');
    expect(element.querySelector('app-observation-gallery')).toBeNull();
  });

  it('preserves section choices across observations and layout changes', async () => {
    const fixture = await create();
    const component = fixture.componentInstance;
    accordionDetails(fixture)[0].querySelector('summary')!.click();
    accordionDetails(fixture)[1].querySelector('summary')!.click();
    await vi.waitFor(() => expect(component.openSections().has('observation')).toBe(false));
    await vi.waitFor(() => expect(component.openSections().has('place')).toBe(true));
    expect(component.openSections().has('dataset')).toBe(false);
    component.toggleExpanded();
    await settle(fixture);
    expect(fixture.nativeElement.querySelector('dialog').classList.contains('expanded')).toBe(true);
    fixture.componentRef.setInput('state', 'loading');
    await settle(fixture);
    fixture.componentRef.setInput('observationId', 43);
    fixture.componentRef.setInput('detail', { id: 43 });
    fixture.componentRef.setInput('state', 'ready');
    await settle(fixture);
    expect(component.openSections().has('observation')).toBe(false);
    expect(accordionDetails(fixture).map((details) => details.open)).toEqual([false, true, false]);
    component.toggleExpanded();
    await settle(fixture);
    expect(component.openSections().has('observation')).toBe(false);
  });

  it('opens the sections the user left open in earlier details', async () => {
    const first = await create();
    accordionDetails(first)[0].querySelector('summary')!.click();
    accordionDetails(first)[2].querySelector('summary')!.click();
    await vi.waitFor(() => expect(first.componentInstance.openSections().has('dataset')).toBe(true));
    first.destroy();

    const second = TestBed.createComponent(ObservationDetailsComponent);
    second.componentRef.setInput('observationId', 43);
    second.componentRef.setInput('detail', { id: 43 });
    second.componentRef.setInput('state', 'ready');
    await settle(second);
    expect(accordionDetails(second).map((details) => details.open)).toEqual([false, false, true]);
  });

  it('disables navigation for standalone records and lets Escape close details', async () => {
    const fixture = await create();
    const dismiss = vi.fn();
    const previous = vi.fn();
    const next = vi.fn();
    fixture.componentInstance.dismiss.subscribe(dismiss);
    fixture.componentInstance.previous.subscribe(previous);
    fixture.componentInstance.next.subscribe(next);
    const buttons = headerButtons(fixture);
    expect(buttons).toHaveLength(5);
    expect(buttons[1].disabled).toBe(true);
    expect(buttons[2].disabled).toBe(true);
    buttons[1].click();
    buttons[2].click();
    expect(previous).not.toHaveBeenCalled();
    expect(next).not.toHaveBeenCalled();
    fixture.nativeElement.querySelector('dialog').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(dismiss).toHaveBeenCalledOnce();
  });

  it('separates thousands in the position counter the way the language does', async () => {
    const fixture = await create();
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', { observationDetails: { counter: 'Funn {{current}} av {{total}}' } });
    translate.setTranslation('en', { observationDetails: { counter: 'Observation {{current}} of {{total}}' } });
    translate.use('no');
    fixture.componentRef.setInput('count', 12345);
    fixture.componentRef.setInput('position', 1001);
    await settle(fixture);
    const counter = () => fixture.nativeElement.querySelector('.navigation [role="status"]').textContent;
    expect(counter()).toBe('Funn 1\u00a0001 av 12\u00a0345');
    translate.use('en');
    await settle(fixture);
    expect(counter()).toBe('Observation 1,001 of 12,345');
  });

  it('reopens to take focus when the observation changes while focus is outside the details', async () => {
    const fixture = await create();
    const dialog: HTMLDialogElement = fixture.nativeElement.querySelector('dialog');
    const outside = document.body.appendChild(document.createElement('button'));
    outside.focus();
    const show = vi.spyOn(dialog, 'show');

    fixture.componentRef.setInput('observationId', 43);
    await settle(fixture);

    expect(show).toHaveBeenCalledOnce();
    expect(dialog.open).toBe(true);
    outside.remove();
  });

  it('keeps focus where it is when the observation changes from inside the details', async () => {
    const fixture = await create();
    const dialog: HTMLDialogElement = fixture.nativeElement.querySelector('dialog');
    headerButtons(fixture)[3].focus();
    const show = vi.spyOn(dialog, 'show');

    fixture.componentRef.setInput('observationId', 43);
    await settle(fixture);

    expect(show).not.toHaveBeenCalled();
  });

  it('shows mode-specific layout controls without dismissing details and transfers shadow focus', async () => {
    const fixture = await create();
    const component = fixture.componentInstance;
    fixture.componentRef.setInput('count', 2);
    await settle(fixture);
    const previous = vi.fn();
    const next = vi.fn();
    const dismiss = vi.fn();
    component.previous.subscribe(previous);
    component.next.subscribe(next);
    component.dismiss.subscribe(dismiss);
    const buttons = headerButtons(fixture);
    const element: HTMLElement = fixture.nativeElement;
    const back = element.querySelector<HTMLElement>('adb-minimal-button[aria-label="observationDetails.back"]')!;
    const expand = element.querySelector<HTMLElement>('adb-minimal-button[aria-label="observationDetails.expand"]')!;
    expect(back.hidden).toBe(true);
    expect(expand.hidden).toBe(false);
    expect(element.querySelectorAll('.navigation > button, .pager > button')).toHaveLength(0);
    for (const host of element.querySelectorAll('adb-icon-button, adb-minimal-button')) {
      expect(host.getAttribute('aria-label')).toBeTruthy();
      expect(host.querySelector('.visually-hidden, .adb-sr-only')?.textContent).toBe(host.getAttribute('aria-label'));
    }
    buttons[1].click();
    buttons[2].click();
    expect(previous).toHaveBeenCalledOnce();
    expect(next).toHaveBeenCalledOnce();
    buttons[3].focus();
    buttons[3].click();
    await settle(fixture);
    expect(component.expanded()).toBe(true);
    expect(back.hidden).toBe(false);
    expect(expand.hidden).toBe(true);
    expect(back.shadowRoot!.activeElement).toBe(buttons[0]);
    expect(dismiss).not.toHaveBeenCalled();
    buttons[0].click();
    await settle(fixture);
    expect(component.expanded()).toBe(false);
    expect(back.hidden).toBe(true);
    expect(expand.hidden).toBe(false);
    expect(expand.shadowRoot!.activeElement).toBe(buttons[3]);
    expect(component.observationId()).toBe(42);
    expect(dismiss).not.toHaveBeenCalled();
    buttons[4].click();
    expect(dismiss).toHaveBeenCalledOnce();
    buttons[3].click();
    await settle(fixture);
    buttons[4].click();
    expect(dismiss).toHaveBeenCalledTimes(2);
  });

  it('replaces close with a back-to-list button in the narrow layout when there is a list', async () => {
    const fixture = await create();
    const component = fixture.componentInstance;
    const element: HTMLElement = fixture.nativeElement;
    const dismiss = vi.fn();
    component.dismiss.subscribe(dismiss);
    const backToList = () => element.querySelector<HTMLElement>('adb-minimal-button[aria-label="observationDetails.backToList"]');
    const close = element.querySelector<HTMLElement>('adb-minimal-button[aria-label="common.close"]')!;
    expect(backToList()).toBeNull();
    expect(close.hidden).toBe(false);
    fixture.componentRef.setInput('hasList', true);
    await settle(fixture);
    expect(close.hidden).toBe(true);
    expect(backToList()!.querySelector('.visually-hidden')?.textContent).toBe('observationDetails.backToList');
    backToList()!.shadowRoot!.querySelector('button')!.click();
    expect(dismiss).toHaveBeenCalledOnce();
    component.toggleExpanded();
    await settle(fixture);
    expect(backToList()).toBeNull();
    expect(close.hidden).toBe(false);
  });

  it('marks missing values as empty with field-specific text and reports no known quality issues', async () => {
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    const value = (label: string) => [...element.querySelectorAll('dt')].find((dt) => dt.textContent === label + ':')!.nextElementSibling!;
    expect(value('observationDetails.fields.collector').textContent).toBe('observationDetails.notProvided');
    expect(value('observationDetails.fields.collector').classList).toContain('empty');
    expect(value('observationDetails.fields.institution').textContent).toBe('observationDetails.noInstitution');
    expect(value('observationDetails.fields.projects').textContent).toBe('observationDetails.noProjects');
    expect(value('observationDetails.fields.dataset').textContent).toBe('observationDetails.noDataset');
    expect(value('observationDetails.fields.quality').textContent).toBe('observationDetails.noKnownIssues');
    expect(value('observationDetails.fields.quality').classList).not.toContain('empty');
  });

  it('shows locality, protected areas, municipality, and county in that order', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('detail', {
      id: 42,
      locality: 'Test locality',
      protectedAreas: ['Lomsdal-Visten nasjonalpark', 'Testmarka naturreservat'],
      municipalities: ['Test municipality'],
      counties: ['Test county'],
    });

    await fixture.whenStable();

    const placeRows = [...fixture.nativeElement.querySelectorAll('adb-accordion-item')][1].querySelectorAll('dt');
    expect([...placeRows].slice(0, 4).map((row) => row.nextElementSibling?.textContent?.trim())).toEqual([
      'Test locality',
      'Lomsdal-Visten nasjonalpark, Testmarka naturreservat',
      'Test municipality',
      'Test county',
    ]);
  });

  it('leaves out the optional fields an observation does not have', async () => {
    const fixture = await create();
    const labels = [...fixture.nativeElement.querySelectorAll('dt')].map((dt: Element) => dt.textContent);
    for (const field of [
      'identifiedBy',
      'identificationRemarks',
      'count',
      'habitat',
      'substrate',
      'notes',
      'protectedAreas',
      'occurrenceId',
    ]) {
      expect(labels).not.toContain(`observationDetails.fields.${field}:`);
    }
    expect(labels).toContain('observationDetails.fields.date:');
    expect(labels).not.toContain('observationDetails.fields.period:');
  });

  it('shows the detailed observation fields in the order of the sketch, with the period instead of the date', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('detail', {
      id: 42,
      collected: '2005-03-28T00:00:00',
      collectedPeriod: { start: '2005-03-28', end: '2005-04-03' },
      collector: 'Rune Zakariassen',
      identifiedBy: 'Leif Galten',
      identifiedYear: 2021,
      identificationRemarks: 'BIN based',
      basisOfRecord: 'HumanObservation',
      count: '12',
      countUnit: 'Fruit-bodies',
      habitat: 'Bjørke oreskog',
      substrate: 'Bjørkelåg',
      notes: 'Omtrent midt på sletta',
      catalogNumber: '227504',
      occurrenceId: 'urn:uuid:51a77337',
    });
    await fixture.whenStable();

    const rows = (section: number) =>
      [...fixture.nativeElement.querySelectorAll('adb-accordion-item')][section].querySelectorAll('dt') as NodeListOf<HTMLElement>;
    const fields = (section: number) =>
      [...rows(section)].map((dt) => [
        dt.textContent!.replace('observationDetails.fields.', ''),
        dt.nextElementSibling!.textContent!.trim(),
      ]);
    expect(fields(0)).toEqual([
      ['registration:', 'observationList.found'],
      ['period:', '28. mars 2005 – 3. april 2005'],
      ['collector:', 'Rune Zakariassen'],
      ['identifiedBy:', 'Leif Galten, 2021'],
      ['identificationRemarks:', 'BIN based'],
      ['basis:', 'HumanObservation'],
      ['activity:', 'observationDetails.notProvided'],
      ['count:', '12 Fruit-bodies'],
      ['quality:', 'observationDetails.noKnownIssues'],
      ['habitat:', 'Bjørke oreskog'],
      ['substrate:', 'Bjørkelåg'],
      ['notes:', 'Omtrent midt på sletta'],
    ]);
    expect(fields(2).at(-1)).toEqual(['occurrenceId:', 'urn:uuid:51a77337']);
  });

  it('translates known count units in the form the count calls for and shows others as given', async () => {
    const fixture = await create();
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', {
      observationDetails: { countUnits: { plants: { one: 'plante', other: 'planter' }, '% cover': '% dekning' } },
    });
    translate.use('no');
    const count = async (value: string, countUnit: string | null) => {
      fixture.componentRef.setInput('detail', { id: 42, count: value, countUnit });
      await fixture.whenStable();
      const element: HTMLElement = fixture.nativeElement;
      return [...element.querySelectorAll('dt')].find((dt) => dt.textContent === 'observationDetails.fields.count:')!.nextElementSibling!
        .textContent;
    };

    expect(await count('1', 'Plants')).toBe('1 plante');
    expect(await count('99', 'Plants')).toBe('99 planter');
    expect(await count('40', '% cover')).toBe('40 % dekning');
    expect(await count('3', 'Individantall marin bløtbunnsfauna (takson) per arealenhet')).toBe(
      '3 Individantall marin bløtbunnsfauna (takson) per arealenhet',
    );
    expect(await count('o: present', 'Plants')).toBe('o: present planter');
    expect(await count('5', null)).toBe('5');
  });

  it('adds the detailed activity to the main behaviour without repeating it', async () => {
    const fixture = await create();
    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', {
      sidebar: { behaviorName: { stationary: 'Stasjonær', feeding: 'Fødesøkende' } },
      observationDetails: {
        activities: {
          call: 'Lokkelyd, øvrige lyder',
          forage: 'Næringssøkende',
          stationary: 'Stasjonær',
          migratingnortheast: 'Trekkende mot NØ',
        },
      },
    });
    translate.use('no');
    const activity = async (behaviors: string[], code: string | null) => {
      fixture.componentRef.setInput('detail', { id: 42, behaviors, activity: code });
      await fixture.whenStable();
      const element: HTMLElement = fixture.nativeElement;
      return [...element.querySelectorAll('dt')].find((dt) => dt.textContent === 'observationDetails.fields.activity:')!.nextElementSibling!
        .textContent;
    };

    expect(await activity(['stationary'], 'Call')).toBe('Stasjonær – lokkelyd, øvrige lyder');
    expect(await activity(['feeding'], 'Forage')).toBe('Fødesøkende');
    expect(await activity(['stationary'], 'Stationary')).toBe('Stasjonær');
    expect(await activity([], 'Call')).toBe('Lokkelyd, øvrige lyder');
    expect(await activity([], 'Forage')).toBe('Næringssøkende');
    expect(await activity(['stationary'], 'Staging')).toBe('Stasjonær – staging');
    expect(await activity([], 'Staging')).toBe('Staging');
    expect(await activity(['moving'], 'MigratingNorthEast')).toBe('moving – trekkende mot NØ');
    expect(await activity(['stationary'], null)).toBe('Stasjonær');
  });

  it('separates several collectors with commas', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('detail', { id: 42, collector: 'Ellen Svalheim|Liv Guri Velle' });
    await fixture.whenStable();

    const element: HTMLElement = fixture.nativeElement;
    const collector = [...element.querySelectorAll('dt')].find((dt) => dt.textContent === 'observationDetails.fields.collector:')!;
    expect(collector.nextElementSibling!.textContent).toBe('Ellen Svalheim, Liv Guri Velle');
  });

  it('shows simultaneous red-list and alien-species categories without inventing a 2023 link', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('detail', {
      id: 42,
      images: [],
      assessments: [
        { categoryId: 13, categoryCode: 'EN', categoryTypeId: 1, assessmentUrl: 'https://example.com/red' },
        { categoryId: 7, categoryCode: 'HI', categoryTypeId: 2, assessmentUrl: null },
      ],
    });
    await settle(fixture);

    const element: HTMLElement = fixture.nativeElement;
    const links = [...element.querySelectorAll<HTMLAnchorElement>('.species a')];
    expect(element.textContent).toContain('observationList.categories.EN');
    expect(element.textContent).toContain('observationList.categories.HI');
    expect(links.map((link) => link.href)).toEqual(['https://example.com/red']);
    expect(element.textContent).not.toContain('observationDetails.alienAssessment');
  });

  it('shows the registration type first, with a description for not found records', async () => {
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    const registration = () => element.querySelector('dt')!.nextElementSibling!;
    expect(element.querySelector('dt')!.textContent).toBe('observationDetails.fields.registration:');
    expect(registration().querySelector('app-registration-marker')!.classList).toContain('found');
    expect(registration().textContent!.trim()).toBe('observationList.found');

    const translate = TestBed.inject(TranslateService);
    translate.setTranslation('no', {
      sidebar: {
        registreringStatus: {
          absentDescription: 'Målrettet søk uten funn',
          notrefoundDescription: 'Målrettet søk på tidligere kjent lokalitet uten gjenfunn',
        },
      },
    });
    translate.use('no');
    fixture.componentRef.setInput('detail', { id: 42, tags: ['Absent'] });
    await fixture.whenStable();
    const marker = registration().querySelector('app-registration-marker')!;
    expect(marker.classList).toContain('negative');
    expect(marker.getAttribute('aria-hidden')).toBe('true');
    expect(marker.querySelector('adb-icon')!.getAttribute('name')).toBe('close');
    expect(registration().textContent!.replace(/\s+/g, ' ').trim()).toBe('observationList.absent – målrettet søk uten funn');

    fixture.componentRef.setInput('detail', { id: 42, tags: ['NotRecovered'] });
    await fixture.whenStable();
    expect(registration().querySelector('adb-icon')!.getAttribute('name')).toBe('remove');
    expect(registration().textContent).toContain('– målrettet søk på tidligere kjent lokalitet uten gjenfunn');
  });

  it('explains the masked position of sensitive observations with the coordinates', async () => {
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.masked-position')).toBeNull();

    fixture.componentRef.setInput('detail', { id: 42, tags: ['Sensitive'] });
    await fixture.whenStable();
    const notice = element.querySelector('.masked-position')!;
    expect(notice.tagName).toBe('DD');
    expect(notice.parentElement!.querySelector('dt')!.textContent).toBe('observationDetails.fields.longitude:');
    expect(notice.textContent).toContain('observationDetails.maskedPosition');
    const link = notice.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('https://sensitive-artsdata.miljodirektoratet.no');
    expect(link.target).toBe('_blank');
    expect(link.rel).toBe('noopener noreferrer');
    expect(link.textContent).toContain('observationDetails.sensitiveDataLink');
  });

  it('links to the original observation in the observation section only when there is one', async () => {
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.original-link')).toBeNull();

    fixture.componentRef.setInput('detail', { id: 42, originalUrl: 'https://mobil.artsobservasjoner.no/sighting/5299619' });
    await fixture.whenStable();
    const links = element.querySelectorAll<HTMLAnchorElement>('.original-link a');
    expect(links).toHaveLength(1);
    expect(links[0].closest('adb-accordion-item')).toBe(element.querySelector('adb-accordion-item'));
    expect(links[0].href).toBe('https://mobil.artsobservasjoner.no/sighting/5299619');
    expect(links[0].target).toBe('_blank');
    expect(links[0].rel).toBe('noopener noreferrer');
    expect(links[0].textContent).toContain('observationDetails.originalLink.artsobservasjoner');
    expect(links[0].textContent).toContain('feedback.opensInNewTab');
  });

  it('links the map data sources when a map is enlarged', async () => {
    const fixture = await create();
    fixture.componentInstance.enlargeMap('overview');
    await settle(fixture);

    const element: HTMLElement = fixture.nativeElement;
    const links = [...element.querySelectorAll<HTMLAnchorElement>('app-image-viewer .map-sources a')];
    expect(links.map((link) => link.textContent!.replace('feedback.opensInNewTab', '').trim())).toEqual([
      'Kartverket',
      'GEBCO',
      'Norsk Polarinstitutt',
    ]);
    expect(links[0].href).toBe('https://www.kartverket.no/');
  });

  it('never hides a quality warning behind a validated label', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('detail', { id: 42, quality: 2, tags: ['Validated'], hasErrors: true });
    await fixture.whenStable();
    expect(fixture.nativeElement.textContent).toContain('observationDetails.validated');
    expect(fixture.nativeElement.textContent).toContain('observationDetails.qualities.2');
    expect(fixture.nativeElement.textContent).toContain('observationDetails.qualityWarning');
  });

  it('lists annotations in a closed section of their own with the comment and the old and new values', async () => {
    getAnnotations.mockReturnValue(
      of([
        {
          author: 'Reidar Elven',
          created: '2025-01-15T15:25:00',
          comment: 'Funnet flyttet dit.',
          changes: [{ field: 'Longitude', originalValue: '8.80075', newValue: '9.10019' }],
        },
        { author: null, created: null, comment: null, changes: [] },
      ]),
    );
    const fixture = await create();
    const element: HTMLElement = fixture.nativeElement;
    expect(getAnnotations).toHaveBeenCalledExactlyOnceWith(42);
    const items = element.querySelectorAll('adb-accordion-item');
    expect(items).toHaveLength(4);
    expect(items[3].getAttribute('heading')).toBe('observationDetails.sections.annotations');
    expect(accordionDetails(fixture).map((details) => details.open)).toEqual([true, false, false, false]);
    const block = items[3].querySelector('.annotations')!;

    const [changed, anonymous] = [...block.querySelectorAll(':scope > ul > li')];
    expect(changed.querySelector('.byline')!.textContent).toContain('Reidar Elven');
    expect(changed.querySelector('.byline')!.textContent).toContain('2025');
    expect(changed.querySelector('q')!.textContent).toBe('Funnet flyttet dit.');
    const change = changed.querySelector('.changes li')!;
    expect(change.textContent).toContain('Longitude:');
    expect(change.querySelector('del')!.textContent).toBe('observationDetails.annotations.originalValue8.80075');
    expect(change.querySelector('ins')!.textContent).toBe('observationDetails.annotations.newValue9.10019');
    expect(anonymous.querySelector('.byline')!.textContent!.trim()).toBe('observationDetails.annotations.unknownAuthor');
    expect(anonymous.querySelector('q')).toBeNull();
    expect(anonymous.querySelector('.changes')).toBeNull();
  });

  it('loads annotations only once the details have loaded', async () => {
    const fixture = await create();
    fixture.componentRef.setInput('observationId', 43);
    fixture.componentRef.setInput('state', 'loading');
    fixture.componentRef.setInput('detail', null);
    await settle(fixture);
    expect(getAnnotations).not.toHaveBeenCalledWith(43);

    fixture.componentRef.setInput('state', 'ready');
    fixture.componentRef.setInput('detail', { id: 43 });
    await settle(fixture);
    expect(getAnnotations).toHaveBeenLastCalledWith(43);
  });

  it('offers a retry when annotations fail, and fetches them again when the details are retried', async () => {
    getAnnotations.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 502 })));
    const logWarn = vi.spyOn(LoggingService.prototype, 'warn').mockImplementation(() => undefined);
    const fixture = await create();
    expect(logWarn).toHaveBeenCalledWith('Annotations unavailable', 'ObservationDetails', { id: 42, error: expect.any(HttpErrorResponse) });
    const element: HTMLElement = fixture.nativeElement;
    const block = () => element.querySelector('.annotations');
    expect(block()!.closest('adb-accordion-item')!.getAttribute('heading')).toBe('observationDetails.sections.annotations');
    expect(block()!.querySelector('[role="status"]')!.textContent).toBe('observationDetails.annotations.unavailable');
    expect(block()!.querySelector('ul')).toBeNull();

    getAnnotations.mockReturnValueOnce(of([{ author: 'A', comment: 'Forkastes', changes: [] }]));
    block()!.querySelector('button')!.click();
    await settle(fixture);
    expect(getAnnotations).toHaveBeenCalledTimes(2);
    expect(block()!.querySelector('q')!.textContent).toBe('Forkastes');
    expect(block()!.querySelector('[role="status"]')).toBeNull();

    // Both hosts clear the details while retrying them.
    fixture.componentRef.setInput('state', 'loading');
    fixture.componentRef.setInput('detail', null);
    await settle(fixture);
    fixture.componentRef.setInput('state', 'ready');
    fixture.componentRef.setInput('detail', { id: 42 });
    await settle(fixture);
    expect(getAnnotations).toHaveBeenCalledTimes(3);
    expect(getAnnotations).toHaveBeenLastCalledWith(42);
  });
});
