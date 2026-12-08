import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { Injectable, effect, inject, signal, untracked } from '@angular/core';
import { Observable, Subscription, timer, switchMap, takeWhile, last, of, map, tap, finalize, shareReplay, catchError, throwError, firstValueFrom, from } from 'rxjs';
import { TranslateService } from '@ngx-translate/core';
import { CsvExportJobDto, CSV_EXPORT_STATUS, ExportSummaryDto, ObservationSearchFilter, StartExportRequestDto, StartExportResponseDto } from '../../types/api.types';
import { AlertService } from '../alert/alert.service';
import { AuthService } from '../auth/auth.service';
import { clearAnonymousToken, peekAnonymousToken, storeAnonymousToken } from '../../utils/anonymous-user-token';
import { ANONYMOUS_EXPORT_TOKEN } from '../../interceptors/anonymous-user.interceptor';

@Injectable({
  providedIn: 'root',
})
export class ExportService {
  private readonly http = inject(HttpClient);
  private readonly alertService = inject(AlertService);
  private readonly translate = inject(TranslateService);
  private readonly authService = inject(AuthService);
  private readonly baseUrl = '/api/export/csv';
  private readonly activePolls = new Map<number, Subscription>();
  private anonymousStartQueue = Promise.resolve();
  private anonymousExportClaimedToken: string | null = null;
  private anonymousExportClaim$: { token: string; request: Observable<void> } | null = null;

  /** Incremented when an export completes — use as a dependency to trigger refetch. */
  readonly historyVersion = signal(0);

  constructor() {
    // Claim right after login, so anonymous exports aren't lost if the user
    // logs out again before history or status has been fetched.
    effect(() => {
      if (this.authService.isAuthenticated()) {
        untracked(() => this.claimAnonymousExports().subscribe());
      }
    });
  }

  getSummary(filter: ObservationSearchFilter, name: string): Observable<ExportSummaryDto> {
    const request: StartExportRequestDto = {
      name,
      filter,
      selectedColumns: [],
    };
    return this.http.post<ExportSummaryDto>(`${this.baseUrl}/summary`, request);
  }

  startExport(filter: ObservationSearchFilter, name: string): Observable<StartExportResponseDto> {
    const request: StartExportRequestDto = {
      name,
      filter,
      selectedColumns: [],
    };
    return this.authService.getSession().pipe(
      switchMap((session) => session
        ? this.http.post<StartExportResponseDto>(`${this.baseUrl}/start`, request)
        : from(this.startAnonymousExport(request))),
    );
  }

  private startAnonymousExport(request: StartExportRequestDto): Promise<StartExportResponseDto> {
    const start = () => firstValueFrom(
      this.http.post<StartExportResponseDto>(`${this.baseUrl}/start`, { ...request, startAnonymously: true }, {
        context: this.anonymousContext(peekAnonymousToken()),
      }).pipe(tap(({ anonymousToken }) => {
        if (anonymousToken) storeAnonymousToken(anonymousToken);
      })),
    );

    // Hold låsen til tokenet er lagret, også når eksport startes i flere faner.
    if (typeof navigator !== 'undefined' && navigator.locks) {
      return navigator.locks.request('artskart-anonymous-export-start', start);
    }

    const result = this.anonymousStartQueue.then(start);
    this.anonymousStartQueue = result.then(() => undefined, () => undefined);
    return result;
  }

  getStatus(jobId: number): Observable<CsvExportJobDto> {
    return this.withAnonymousClaim((context) => this.http.get<CsvExportJobDto>(`${this.baseUrl}/${jobId}/status`, { context }));
  }

  /**
   * Avbryter en eksportjobb som ennå ikke er ferdig.
   *
   * Endepunktet har eksistert hele tiden, men var aldri koblet opp i klienten.
   * Uten det var grensen på tre samtidige jobber en blindvei: tre jobber som ble
   * stående låste brukeren ute fra all eksport, med «prøv igjen senere» som
   * eneste tilbakemelding og en manuell databaseoppdatering som eneste utvei.
   */
  cancelExport(jobId: number): Observable<void> {
    return this.withExportContext((context) => this.http.post<void>(`${this.baseUrl}/${jobId}/cancel`, {}, { context }));
  }

  /** Stopper statuspollingen for en jobb, f.eks. når den er avbrutt. */
  stopTracking(jobId: number): void {
    this.activePolls.get(jobId)?.unsubscribe();
    this.activePolls.delete(jobId);
  }

  /**
   * Polls the export status every `intervalMs` until it completes or fails.
   * Emits intermediate statuses and completes with the final one.
   */
  pollUntilDone(jobId: number, intervalMs = 5000): Observable<CsvExportJobDto> {
    return timer(0, intervalMs).pipe(
      switchMap(() => this.getStatus(jobId)),
      takeWhile(
        (job) => job.status === CSV_EXPORT_STATUS.Pending || job.status === CSV_EXPORT_STATUS.Processing,
        true,
      ),
      last(),
    );
  }

  /**
   * Starts polling for an export job and shows alerts on completion/failure.
   * Survives navigation since ExportService is root-scoped.
   */
  trackExport(jobId: number): void {
    if (this.activePolls.has(jobId)) return;

    const sub = this.pollUntilDone(jobId).subscribe({
      next: (job) => {
        this.activePolls.delete(jobId);
        if (job.status === CSV_EXPORT_STATUS.Complete) {
          this.alertService.showSuccess('', {
            heading: this.translate.instant('export.complete'),
            autoDismissMs: 10000,
            link: {
              text: this.translate.instant('export.goToExport'),
              route: '/mittartskart',
            },
          });
        } else if (job.status !== CSV_EXPORT_STATUS.Cancelled) {
          // Avbrutt er brukerens eget valg, ikke en feil — ingen toast.
          this.alertService.showError(this.translate.instant('export.failed'));
        }
        this.historyVersion.update((v) => v + 1);
      },
      error: () => {
        this.activePolls.delete(jobId);
        this.alertService.showError(this.translate.instant('export.statusCheckFailed'));
      },
    });

    this.activePolls.set(jobId, sub);
  }

  getHistory(): Observable<CsvExportJobDto[]> {
    const request = (context: HttpContext) => this.http.get<CsvExportJobDto[]>(`${this.baseUrl}/history`, { context });
    return this.withAnonymousClaim(request, (context) => {
      const token = context.get(ANONYMOUS_EXPORT_TOKEN);
      if (!token) return of([]);

      return request(context).pipe(
        catchError((error: unknown) => {
          if (!(error instanceof HttpErrorResponse) || error.status !== 401) return throwError(() => error);
          clearAnonymousToken(token);
          return of([]);
        }),
      );
    });
  }

  private withExportContext<T>(request: (context: HttpContext) => Observable<T>): Observable<T> {
    return this.authService.getSession().pipe(
      switchMap((session) => request(this.anonymousContext(session ? null : peekAnonymousToken()))),
    );
  }

  private withAnonymousClaim<T>(request: (context: HttpContext) => Observable<T>, anonymousRequest = request): Observable<T> {
    return this.authService.getSession().pipe(
      switchMap((session) => session
        ? this.claimAnonymousExports().pipe(switchMap(() => request(new HttpContext())))
        : anonymousRequest(this.anonymousContext(peekAnonymousToken()))),
    );
  }

  private anonymousContext(token: string | null): HttpContext {
    return new HttpContext().set(ANONYMOUS_EXPORT_TOKEN, token);
  }

  private claimAnonymousExports(): Observable<void> {
    // Bare claim når det faktisk ligger et token lagra — ellers ville hver
    // innloggede bruker opprettet et token bare for å ha noe å sende.
    const token = peekAnonymousToken();
    if (!token || this.anonymousExportClaimedToken === token) return of(undefined);

    if (this.anonymousExportClaim$?.token === token) return this.anonymousExportClaim$.request;

    const request = this.http
      .post<{ claimedCount: number }>(`${this.baseUrl}/claim-anonymous`, {}, { context: this.anonymousContext(token) })
      .pipe(
        map(() => undefined),
        tap(() => {
          this.anonymousExportClaimedToken = token;
          // Jobbene er flyttet til kontoen — tokenet skal ikke gjenbrukes,
          // ellers kunne neste innlogging på en delt maskin arvet andres eksporter.
          clearAnonymousToken(token);
        }),
        catchError((error) => {
          // Ikke sperr for et nytt forsøk hvis en eksportstart holdt låsen.
          console.error('Kunne ikke overføre anonyme eksporter', error);
          if (!(error instanceof HttpErrorResponse) || error.status !== 409) {
            this.anonymousExportClaimedToken = token;
          }
          return of(undefined);
        }),
        finalize(() => {
          if (this.anonymousExportClaim$?.token === token) this.anonymousExportClaim$ = null;
        }),
        shareReplay({ bufferSize: 1, refCount: false }),
      );

    this.anonymousExportClaim$ = { token, request };
    return request;
  }

  downloadFile(jobId: number): Observable<Blob> {
    return this.withExportContext((context) => this.http.get(`${this.baseUrl}/${jobId}/download`, { context, responseType: 'blob' }));
  }

  downloadExcelFile(jobId: number): Observable<Blob> {
    return this.withExportContext((context) => this.http.get(`${this.baseUrl}/${jobId}/download/excel`, { context, responseType: 'blob' }));
  }
}
