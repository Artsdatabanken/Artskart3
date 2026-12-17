import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { firstValueFrom, of } from 'rxjs';
import { TranslateService } from '@ngx-translate/core';
import { ExportService } from './export.service';
import { anonymousUserInterceptor } from '../../interceptors/anonymous-user.interceptor';
import { AuthService, Session } from '../auth/auth.service';
import { AlertService } from '../alert/alert.service';
import { CsvExportJobDto, CSV_EXPORT_STATUS } from '../../types/api.types';

const STORAGE_KEY = 'artskart.anonymousUserId';
const ANONYMOUS_USER_ID = '95e445a5-caa6-4b54-ae93-22d31ecc6b01';
const SECOND_ANONYMOUS_USER_ID = '81c9415f-ad70-42c6-9aa4-cfd898f8bb0f';
const AUTHENTICATED_SESSION: Session = [{ type: 'sub', value: '25db4012-849e-4411-8616-f46b94a390dd' }];

describe('ExportService', () => {
  let service: ExportService;
  let httpTesting: HttpTestingController;
  let session: Session;

  beforeEach(() => {
    session = AUTHENTICATED_SESSION;
    localStorage.setItem(STORAGE_KEY, ANONYMOUS_USER_ID);

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([anonymousUserInterceptor])),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: { getSession: () => of(session), isAnonymous: () => session === null, isAuthenticated: () => session !== null },
        },
        { provide: AlertService, useValue: { showError: vi.fn(), showSuccess: vi.fn() } },
        { provide: TranslateService, useValue: { instant: (key: string) => key } },
      ],
    });

    service = TestBed.inject(ExportService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
    localStorage.removeItem(STORAGE_KEY);
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('does not send an anonymous token when previewing an export', async () => {
    session = null;
    const preview = firstValueFrom(service.getSummary({}, 'eksport'));

    const request = httpTesting.expectOne('/api/export/csv/summary');
    expect(request.request.headers.has('X-Anonymous-User-Id')).toBe(false);
    request.flush({});
    await expect(preview).resolves.toEqual({});
  });

  it('serializes anonymous starts and stores the first token before sending the next start', async () => {
    session = null;
    localStorage.removeItem(STORAGE_KEY);
    vi.stubGlobal('navigator', {});

    const first = firstValueFrom(service.startExport({}, 'første'));
    const second = firstValueFrom(service.startExport({}, 'andre'));
    await Promise.resolve();

    const initialRequest = httpTesting.expectOne('/api/export/csv/start');
    expect(initialRequest.request.body).toMatchObject({ name: 'første', startAnonymously: true });
    expect(initialRequest.request.headers.has('X-Anonymous-User-Id')).toBe(false);
    initialRequest.flush({ jobId: 1, anonymousToken: ANONYMOUS_USER_ID });
    await expect(first).resolves.toMatchObject({ jobId: 1 });
    expect(localStorage.getItem(STORAGE_KEY)).toBe(ANONYMOUS_USER_ID);

    const nextRequest = httpTesting.expectOne('/api/export/csv/start');
    expect(nextRequest.request.body).toMatchObject({ name: 'andre', startAnonymously: true });
    expect(nextRequest.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    nextRequest.flush({ jobId: 2 });
    await expect(second).resolves.toMatchObject({ jobId: 2 });
    expect(localStorage.getItem(STORAGE_KEY)).toBe(ANONYMOUS_USER_ID);
  });

  it('stores a replacement from an anonymous start under the browser-wide lock', async () => {
    session = null;
    const lock = vi.fn(async (_name: string, start: () => Promise<unknown>) => {
      const response = await start();
      expect(localStorage.getItem(STORAGE_KEY)).toBe(SECOND_ANONYMOUS_USER_ID);
      return response;
    });
    vi.stubGlobal('navigator', { locks: { request: lock } });

    const started = firstValueFrom(service.startExport({}, 'eksport'));
    const request = httpTesting.expectOne('/api/export/csv/start');
    expect(request.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    request.flush({ jobId: 42, anonymousToken: SECOND_ANONYMOUS_USER_ID });

    await expect(started).resolves.toMatchObject({ jobId: 42 });
    expect(lock).toHaveBeenCalledOnce();
  });

  it('does not retry an expired signed-in start as a guest', async () => {
    const started = firstValueFrom(service.startExport({}, 'eksport'));
    const request = httpTesting.expectOne('/api/export/csv/start');
    expect(request.request.body.startAnonymously).toBeUndefined();
    expect(request.request.headers.has('X-Anonymous-User-Id')).toBe(false);
    request.flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(started).rejects.toMatchObject({ status: 401 });
    httpTesting.expectNone((req) => req.url.startsWith('/api/export/csv/'));
    expect(localStorage.getItem(STORAGE_KEY)).toBe(ANONYMOUS_USER_ID);
  });

  it('claims anonymous exports before fetching authenticated history', async () => {
    const historyPromise = firstValueFrom(service.getHistory());

    const claimRequest = httpTesting.expectOne('/api/export/csv/claim-anonymous');
    expect(claimRequest.request.method).toBe('POST');
    expect(claimRequest.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    claimRequest.flush({ claimedCount: 1 });

    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await expect(historyPromise).resolves.toEqual([]);
  });

  it('clears the stored token after a successful claim', async () => {
    const historyPromise = firstValueFrom(service.getHistory());

    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush({ claimedCount: 1 });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await historyPromise;

    expect(localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it('fetches history even when the claim fails', async () => {
    const consoleError = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const historyPromise = firstValueFrom(service.getHistory());

    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush('Server error', { status: 500, statusText: 'Server Error' });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await expect(historyPromise).resolves.toEqual([]);
    expect(consoleError).toHaveBeenCalledWith('Kunne ikke overføre anonyme eksporter', expect.any(HttpErrorResponse));
  });

  it('allows the next history request to claim again after a concurrent start', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const first = firstValueFrom(service.getHistory());
    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush(null, { status: 409, statusText: 'Conflict' });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await first;
    expect(localStorage.getItem(STORAGE_KEY)).toBe(ANONYMOUS_USER_ID);

    const second = firstValueFrom(service.getHistory());
    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush({ claimedCount: 1 });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await second;
    expect(localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it('fetches authenticated history even without a stored anonymous token', async () => {
    localStorage.removeItem(STORAGE_KEY);

    const historyPromise = firstValueFrom(service.getHistory());

    httpTesting.expectNone('/api/export/csv/claim-anonymous');
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await expect(historyPromise).resolves.toEqual([]);
  });

  it('only claims once after success', async () => {
    const firstHistory = firstValueFrom(service.getHistory());
    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush({ claimedCount: 1 });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await firstHistory;

    const secondHistory = firstValueFrom(service.getHistory());
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await secondHistory;
  });

  it('attempts a claim again when the anonymous token changes', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const firstHistory = firstValueFrom(service.getHistory());
    httpTesting.expectOne('/api/export/csv/claim-anonymous').flush('Server error', { status: 500, statusText: 'Server Error' });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await firstHistory;

    localStorage.setItem(STORAGE_KEY, SECOND_ANONYMOUS_USER_ID);
    const secondHistory = firstValueFrom(service.getHistory());
    const claimRequest = httpTesting.expectOne('/api/export/csv/claim-anonymous');
    expect(claimRequest.request.headers.get('X-Anonymous-User-Id')).toBe(SECOND_ANONYMOUS_USER_ID);
    claimRequest.flush({ claimedCount: 1 });
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await secondHistory;
  });

  it('claims anonymous exports before polling status for an authenticated user', async () => {
    const statusPromise = firstValueFrom(service.getStatus(42));

    const claimRequest = httpTesting.expectOne('/api/export/csv/claim-anonymous');
    expect(claimRequest.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    claimRequest.flush({ claimedCount: 1 });

    httpTesting.expectOne('/api/export/csv/42/status').flush(
      { id: 42, status: CSV_EXPORT_STATUS.Pending } as CsvExportJobDto,
    );
    await expect(statusPromise).resolves.toMatchObject({ id: 42 });
  });

  it('claims anonymous exports as soon as the user is authenticated', () => {
    TestBed.tick();

    const claimRequest = httpTesting.expectOne('/api/export/csv/claim-anonymous');
    expect(claimRequest.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    claimRequest.flush({ claimedCount: 1 });

    expect(localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it('does not claim exports for anonymous history requests', async () => {
    session = null;

    const historyPromise = firstValueFrom(service.getHistory());

    httpTesting.expectNone('/api/export/csv/claim-anonymous');
    httpTesting.expectOne('/api/export/csv/history').flush([]);
    await expect(historyPromise).resolves.toEqual([]);
  });

  it('returns empty anonymous history without calling the API when there is no token', async () => {
    session = null;
    localStorage.removeItem(STORAGE_KEY);

    const historyPromise = firstValueFrom(service.getHistory());

    httpTesting.expectNone((req) => req.url.startsWith('/api/export/csv/'));
    await expect(historyPromise).resolves.toEqual([]);
  });

  it('clears a rejected anonymous token without creating a session to load history', async () => {
    session = null;

    const historyPromise = firstValueFrom(service.getHistory());

    const request = httpTesting.expectOne('/api/export/csv/history');
    expect(request.request.headers.get('X-Anonymous-User-Id')).toBe(ANONYMOUS_USER_ID);
    request.flush(null, { status: 401, statusText: 'Unauthorized' });

    httpTesting.expectNone((req) => req.url.startsWith('/api/export/csv/'));
    await expect(historyPromise).resolves.toEqual([]);
    expect(localStorage.getItem(STORAGE_KEY)).toBeNull();
  });
});
