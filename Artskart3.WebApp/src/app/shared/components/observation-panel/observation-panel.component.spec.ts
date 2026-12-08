import { TestBed } from '@angular/core/testing';
import { Location } from '@angular/common';
import { provideLocationMocks } from '@angular/common/testing';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { TranslateModule } from '@ngx-translate/core';
import { Observable, of, Subject, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { LoggingService } from '@shared/logging.service';
import { ObservationService } from '@shared/services/observation/observation.service';
import { ObservationDetailDto, ObservationSummaryItemDto, ObservationSummaryPageRequestDto } from '@shared/types/api.types';
import { ObservationPanelComponent } from './observation-panel.component';
import { ObservationPages } from '../observation-list.component/observation-pages';
import { ViewPreferencesService } from '@shared/services/view-preferences/view-preferences.service';

/** Species 1 has 30 observations with IDs 1001–1030, species 2 two with IDs 2001–2002, newest first. */
const COUNTS: Record<number, number> = { 1: 30, 2: 2 };
const page = ({ taxonId = 0, skip = 0, take = 25 }: ObservationSummaryPageRequestDto): ObservationSummaryItemDto[] =>
  Array.from({ length: Math.max(0, Math.min(take, COUNTS[taxonId] - skip)) }, (_, index) => ({
    id: taxonId * 1000 + skip + index + 1,
    locationId: 5,
  }));

describe('ObservationPanel', () => {
  let harness: RouterTestingHarness;
  let panel: ObservationPanelComponent;
  const getDetail = vi.fn((id: number) => of<ObservationDetailDto>({ id, scientificName: `Species ${id}` }));
  const findIdByOccurrenceId = vi.fn<(occurrenceId: string) => Observable<number>>();
  const getObservationSummaryPage = vi.fn((request: ObservationSummaryPageRequestDto) => of(page(request)));

  beforeEach(async () => {
    getDetail.mockReset().mockImplementation((id: number) => of({ id, scientificName: `Species ${id}` }));
    findIdByOccurrenceId.mockReset().mockReturnValue(of(42));
    getObservationSummaryPage.mockReset().mockImplementation((request) => of(page(request)));
    await TestBed.configureTestingModule({
      imports: [TranslateModule.forRoot()],
      providers: [
        provideRouter(
          [
            {
              path: '',
              component: ObservationPanelComponent,
              data: {
                selection: { key: 1, kind: 'point', locationIds: [5], geometryLabel: 'UTM33 1, 2', filter: { taxonGroupIds: [1] } },
                requestState: 'ready',
                rows: [
                  { locationId: 5, taxonId: 1, preferredPopularName: 'A species', taxonGroupId: 1, registrationStatusId: 1, count: 30 },
                  { locationId: 5, taxonId: 2, preferredPopularName: 'B species', taxonGroupId: 1, registrationStatusId: 1, count: 2 },
                ],
              },
            },
          ],
          withComponentInputBinding(),
        ),
        provideLocationMocks(),
        {
          provide: ObservationService,
          useValue: { getDetail, findIdByOccurrenceId, getObservationSummaryPage, getAnnotations: () => of([]) },
        },
      ],
    }).compileComponents();
    harness = await RouterTestingHarness.create();
    TestBed.inject(Router).setUpLocationChangeListener();
    panel = await harness.navigateByUrl('/', ObservationPanelComponent);
    const ref = harness.routeDebugElement!.componentInstance;
    expect(ref).toBe(panel);
    harness.fixture.detectChanges();
  });

  afterEach(() => localStorage.clear());

  it('loads a direct URL as one observation and handles invalid IDs without a request', async () => {
    await harness.navigateByUrl('/?observationId=42', ObservationPanelComponent);
    expect(panel.detail()?.id).toBe(42);
    expect(panel.count()).toBe(1);
    panel.move(1);
    expect(getDetail).toHaveBeenCalledTimes(1);
    const logWarn = vi.spyOn(TestBed.inject(LoggingService), 'warn').mockImplementation(() => undefined);
    await harness.navigateByUrl('/?observationId=invalid', ObservationPanelComponent);
    expect(panel.state()).toBe('notFound');
    expect(getDetail).toHaveBeenCalledTimes(1);
    expect(logWarn).toHaveBeenCalledWith('Invalid observation URL parameter', 'ObservationPanel', 'invalid');
  });

  it('resolves an external occurrenceId link and replaces it with the observation ID', async () => {
    await harness.navigateByUrl(
      '/?occurrenceId=nina%2Fskandobs%2F0008ef28-6c98-4791-b3f6-914b3908e4a3&other=kept',
      ObservationPanelComponent,
    );
    await vi.waitFor(() => expect(panel.detail()?.id).toBe(42));
    expect(findIdByOccurrenceId).toHaveBeenCalledExactlyOnceWith('nina/skandobs/0008ef28-6c98-4791-b3f6-914b3908e4a3');
    expect(getDetail).toHaveBeenCalledExactlyOnceWith(42);
    const router = TestBed.inject(Router);
    expect(router.parseUrl(router.url).queryParams).toEqual({ other: 'kept', observationId: '42' });
  });

  it('does not treat a numeric occurrenceId as an observation ID while resolving it', async () => {
    findIdByOccurrenceId.mockReturnValueOnce(new Subject<number>());
    await harness.navigateByUrl('/?occurrenceId=7', ObservationPanelComponent);
    expect(panel.state()).toBe('loading');
    expect(panel.selectedId()).toBeNull();
    expect(getDetail).not.toHaveBeenCalled();
  });

  it('surfaces an unknown occurrenceId and removes it when dismissed', async () => {
    findIdByOccurrenceId.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    const logWarn = vi.spyOn(TestBed.inject(LoggingService), 'warn').mockImplementation(() => undefined);
    await harness.navigateByUrl('/?occurrenceId=unknown', ObservationPanelComponent);
    expect(panel.state()).toBe('notFound');
    expect(logWarn).toHaveBeenCalledWith('Observation not found', 'ObservationPanel', null);
    expect(getDetail).not.toHaveBeenCalled();
    panel.dismiss();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/');
    expect(findIdByOccurrenceId).toHaveBeenCalledOnce();
  });

  it('lets observationId win over occurrenceId and treats an empty observationId as absent', async () => {
    await harness.navigateByUrl('/?observationId=43&occurrenceId=other', ObservationPanelComponent);
    expect(panel.detail()?.id).toBe(43);
    expect(findIdByOccurrenceId).not.toHaveBeenCalled();
    await harness.navigateByUrl('/?observationId=&occurrenceId=other', ObservationPanelComponent);
    await vi.waitFor(() => expect(panel.detail()?.id).toBe(42));
    expect(findIdByOccurrenceId).toHaveBeenCalledExactlyOnceWith('other');
  });

  it('cancels a pending occurrenceId lookup when dismissed', async () => {
    const pending = new Subject<number>();
    findIdByOccurrenceId.mockReturnValueOnce(pending);
    await harness.navigateByUrl('/?occurrenceId=slow', ObservationPanelComponent);
    panel.dismiss();
    await harness.fixture.whenStable();
    expect(pending.observed).toBe(false);
    expect(TestBed.inject(Router).url).toBe('/');
    expect(panel.rawId()).toBeNull();
  });

  it('retries a failed occurrenceId lookup', async () => {
    findIdByOccurrenceId.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    const logError = vi.spyOn(TestBed.inject(LoggingService), 'error').mockImplementation(() => undefined);
    await harness.navigateByUrl('/?occurrenceId=flaky', ObservationPanelComponent);
    expect(panel.state()).toBe('error');
    expect(logError).toHaveBeenCalledWith('Failed to load observation details', 'ObservationPanel', expect.any(HttpErrorResponse));
    panel.retryDetails();
    await vi.waitFor(() => expect(panel.detail()?.id).toBe(42));
    expect(findIdByOccurrenceId).toHaveBeenCalledTimes(2);
  });

  it('retains its component across URL changes and surfaces missing records', async () => {
    getDetail.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    const logWarn = vi.spyOn(TestBed.inject(LoggingService), 'warn').mockImplementation(() => undefined);
    const same = await harness.navigateByUrl('/?observationId=42', ObservationPanelComponent);
    expect(same).toBe(panel);
    expect(panel.state()).toBe('notFound');
    expect(logWarn).toHaveBeenCalledWith('Observation not found', 'ObservationPanel', null);
    await harness.navigateByUrl('/?observationId=43', ObservationPanelComponent);
    expect(panel.detail()?.id).toBe(43);
  });

  it('cancels superseded details and does not display stale responses', async () => {
    const pending = new Subject<ObservationDetailDto>();
    getDetail.mockReturnValueOnce(pending);
    await harness.navigateByUrl('/?observationId=42', ObservationPanelComponent);
    expect(panel.state()).toBe('loading');
    await harness.navigateByUrl('/?observationId=43', ObservationPanelComponent);
    expect(pending.observed).toBe(false);
    pending.next({ id: 42 });
    expect(panel.detail()?.id).toBe(43);
  });

  it('closes a standalone observation by removing only its query parameter', async () => {
    await harness.navigateByUrl('/?observationId=42&other=kept', ObservationPanelComponent);
    panel.dismiss();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/?other=kept');
    expect(panel.rawId()).toBeNull();
  });

  it('forwards closing the list', () => {
    const closed = vi.fn();
    panel.closed.subscribe(closed);
    panel.list()!.dismiss.emit();
    expect(closed).toHaveBeenCalledOnce();
  });

  const species = (taxonId: number) =>
    panel
      .list()!
      .speciesNodes()
      .find((node) => node.query?.taxonId === taxonId)!;
  const loadFirstPage = async (taxonId: number) => {
    panel.list()!.loadPage({ query: species(taxonId).query!, page: 0 });
    await harness.fixture.whenStable();
  };
  const pageRequests = () => getObservationSummaryPage.mock.calls.map(([request]) => [request.taxonId, request.skip]);

  it('preserves the list, steps through every species in tree order with totals, and records browser history', async () => {
    const list = panel.list()!;
    TestBed.inject(ViewPreferencesService).setObservationGrouping('location');
    await harness.fixture.whenStable();
    await loadFirstPage(2);
    panel.open(2001);
    await harness.fixture.whenStable();
    expect(panel.list()).toBe(list);
    expect(panel.position()).toBe(30);
    expect(panel.count()).toBe(32);
    expect(harness.routeNativeElement!.querySelector('app-observation-list')!.hasAttribute('hidden')).toBe(true);
    panel.move(-1);
    await vi.waitFor(() => expect(panel.selectedId()).toBe(1030));
    expect(panel.position()).toBe(29);
    expect(pageRequests()).toEqual([
      [2, 0],
      [1, 25],
    ]);
    expect(getObservationSummaryPage).toHaveBeenLastCalledWith(expect.objectContaining({ filter: { taxonGroupIds: [1] } }));
    TestBed.inject(Location).back();
    await vi.waitFor(() => expect(panel.selectedId()).toBe(2001));
    panel.dismiss();
    await harness.fixture.whenStable();
    expect(panel.list()).toBe(list);
    expect(list.currentFilter()).toBe('location');
    expect(harness.routeNativeElement!.querySelector('app-observation-list')!.hasAttribute('hidden')).toBe(false);
  });

  it('loads 25 more when stepping past the loaded observations and counts on while they load', async () => {
    await loadFirstPage(1);
    const pending = new Subject<ObservationSummaryItemDto[]>();
    getObservationSummaryPage.mockReturnValueOnce(pending);
    panel.open(1025);
    await harness.fixture.whenStable();
    expect(panel.position()).toBe(24);
    panel.move(1);
    expect(panel.position()).toBe(25);
    expect(panel.state()).toBe('loading');
    expect(pageRequests().at(-1)).toEqual([1, 25]);
    pending.next(page({ taxonId: 1, skip: 25 }));
    await vi.waitFor(() => expect(panel.selectedId()).toBe(1026));
    expect(panel.position()).toBe(25);
    expect(panel.count()).toBe(32);
  });

  it('wraps from the first observation to the last, loading only its page', async () => {
    await loadFirstPage(1);
    panel.open(1001);
    await harness.fixture.whenStable();
    panel.move(-1);
    await vi.waitFor(() => expect(panel.selectedId()).toBe(2002));
    expect(panel.position()).toBe(31);
    panel.move(1);
    await vi.waitFor(() => expect(panel.selectedId()).toBe(1001));
    expect(pageRequests()).toEqual([
      [1, 0],
      [2, 0],
    ]);
  });

  it('drops a step whose page is still loading when the details close', async () => {
    await loadFirstPage(1);
    const pending = new Subject<ObservationSummaryItemDto[]>();
    getObservationSummaryPage.mockReturnValueOnce(pending);
    panel.open(1025);
    await harness.fixture.whenStable();
    panel.move(1);
    panel.dismiss();
    await harness.fixture.whenStable();
    pending.next(page({ taxonId: 1, skip: 25 }));
    await harness.fixture.whenStable();
    expect(panel.rawId()).toBeNull();
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('reports a step whose page fails to load', async () => {
    await loadFirstPage(1);
    getObservationSummaryPage.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    const logError = vi.spyOn(TestBed.inject(LoggingService), 'error').mockImplementation(() => undefined);
    panel.open(1025);
    await harness.fixture.whenStable();
    panel.move(1);
    expect(panel.state()).toBe('error');
    expect(panel.navigationError()).toBe(true);
    expect(logError).toHaveBeenCalledWith('Failed to load observations of a species', 'ObservationPages', expect.any(HttpErrorResponse));
    expect(logError).toHaveBeenCalledWith('Failed to navigate to observation', 'ObservationPanel', expect.any(HttpErrorResponse));
    expect(panel.selectedId()).toBe(1025);
    expect(panel.position()).toBe(24);

    const pending = new Subject<ObservationSummaryItemDto[]>();
    getObservationSummaryPage.mockReturnValueOnce(pending);
    panel.move(1);
    expect(panel.state()).toBe('loading');
    expect(panel.navigationError()).toBe(false);
    expect(panel.position()).toBe(25);
  });

  it('reloads the open observation when stepping back to it while the next page loads', async () => {
    await loadFirstPage(1);
    const pending = new Subject<ObservationSummaryItemDto[]>();
    getObservationSummaryPage.mockReturnValueOnce(pending);
    panel.open(1025);
    await harness.fixture.whenStable();
    getDetail.mockClear();
    panel.move(1);
    expect(panel.position()).toBe(25);
    panel.move(-1);
    await vi.waitFor(() => expect(panel.detail()?.id).toBe(1025));
    expect(getDetail).toHaveBeenCalledExactlyOnceWith(1025);
    expect(panel.state()).toBe('ready');
    expect(panel.navigationError()).toBe(false);
    expect(panel.position()).toBe(24);

    pending.next(page({ taxonId: 1, skip: 25 }));
    await harness.fixture.whenStable();
    expect(panel.selectedId()).toBe(1025);
    panel.move(1);
    await vi.waitFor(() => expect(panel.selectedId()).toBe(1026));
  });

  it('fails a step whose page is dropped before it loads instead of loading forever', async () => {
    await loadFirstPage(1);
    getObservationSummaryPage.mockReturnValueOnce(new Subject<ObservationSummaryItemDto[]>());
    const logError = vi.spyOn(TestBed.inject(LoggingService), 'error').mockImplementation(() => undefined);
    panel.open(1025);
    await harness.fixture.whenStable();
    panel.move(1);
    harness.routeDebugElement!.injector.get(ObservationPages).reset({});
    expect(panel.state()).toBe('error');
    expect(panel.navigationError()).toBe(true);
    expect(panel.position()).toBe(-1);
    expect(logError).toHaveBeenCalledWith('Failed to navigate to observation', 'ObservationPanel', expect.any(Error));
  });
});
