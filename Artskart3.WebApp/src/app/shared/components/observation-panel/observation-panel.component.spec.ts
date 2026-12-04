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
import { ObservationDetailDto } from '@shared/types/api.types';
import { ObservationPanelComponent } from './observation-panel.component';
import { ViewPreferencesService } from '@shared/services/view-preferences/view-preferences.service';

describe('ObservationPanel', () => {
  let harness: RouterTestingHarness;
  let panel: ObservationPanelComponent;
  const getDetail = vi.fn((id: number) => of<ObservationDetailDto>({ id, scientificName: `Species ${id}` }));
  const findIdByOccurrenceId = vi.fn<(occurrenceId: string) => Observable<number>>();

  beforeEach(async () => {
    getDetail.mockReset().mockImplementation((id: number) => of({ id, scientificName: `Species ${id}` }));
    findIdByOccurrenceId.mockReset().mockReturnValue(of(42));
    await TestBed.configureTestingModule({
      imports: [TranslateModule.forRoot()],
      providers: [
        provideRouter(
          [
            {
              path: '',
              component: ObservationPanelComponent,
              data: {
                selection: { key: 1, kind: 'point', locationIds: [5], geometryLabel: 'UTM33 1, 2' },
                requestState: 'ready',
                observations: [
                  { id: 1, taxonId: 1, displayName: 'Species', dateTimeCollected: '2024-01-01', locationId: 5 },
                  { id: 2, taxonId: 1, displayName: 'Species', dateTimeCollected: '2025-01-01', locationId: 5 },
                ],
              },
            },
          ],
          withComponentInputBinding(),
        ),
        provideLocationMocks(),
        { provide: ObservationService, useValue: { getDetail, findIdByOccurrenceId, getAnnotations: () => of([]) } },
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

  it('preserves the list, follows tree order, wraps, and records browser history', async () => {
    const list = panel.list()!;
    TestBed.inject(ViewPreferencesService).setObservationGrouping('location');
    await harness.fixture.whenStable();
    expect(list.orderedObservationIds()).toEqual([2, 1]);
    panel.open(2);
    await harness.fixture.whenStable();
    expect(panel.list()).toBe(list);
    expect(panel.count()).toBe(2);
    expect(panel.position()).toBe(0);
    expect(harness.routeNativeElement!.querySelector('app-observation-list')!.hasAttribute('hidden')).toBe(true);
    panel.move(-1);
    await harness.fixture.whenStable();
    expect(panel.selectedId()).toBe(1);
    TestBed.inject(Location).back();
    await vi.waitFor(() => expect(panel.selectedId()).toBe(2));
    panel.dismiss();
    await harness.fixture.whenStable();
    expect(panel.list()).toBe(list);
    expect(list.currentFilter()).toBe('location');
    expect(harness.routeNativeElement!.querySelector('app-observation-list')!.hasAttribute('hidden')).toBe(false);
  });
});
