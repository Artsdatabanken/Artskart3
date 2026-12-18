import { Component, computed, inject, CUSTOM_ELEMENTS_SCHEMA, effect, signal, untracked, OnDestroy } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { ExportService } from '../../shared/services/export/export.service';
import { AlertService } from '../../shared/services/alert/alert.service';
import { AuthService, Session } from '../../shared/services/auth/auth.service';
import { CsvExportJobDto, CSV_EXPORT_STATUS } from '../../shared/types/api.types';
import { LocaleDateTimePipe } from '../../shared/pipes/locale-date-time.pipe';
import { FormatFileSizePipe } from '../../shared/pipes/format-file-size.pipe';
import { apiErrorMessage } from '../../shared/utils/api-error';
import { SortHeaderComponent } from '../../shared/components/sort-header/sort-header.component';
import { localeFromLanguage } from '../../shared/helpers/locale/locale';
import { TableSort, sortRows } from '../../shared/helpers/table-sort/table-sort';
import { SavedFiltersTableComponent } from './saved-filters-table/saved-filters-table.component';

@Component({
  selector: 'app-mitt-artskart',
  imports: [LocaleDateTimePipe, FormatFileSizePipe, TranslateModule, SavedFiltersTableComponent, SortHeaderComponent],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './mitt-artskart.component.html',
  styleUrls: ['./data-table.css', './mitt-artskart.component.css'],
})
export class MittArtskartComponent implements OnDestroy {
  private readonly exportService = inject(ExportService);
  protected readonly translate = inject(TranslateService);
  protected readonly authService = inject(AuthService);
  private readonly alertService = inject(AlertService);
  private pollTimer: ReturnType<typeof setInterval> | null = null;

  readonly historyResource = rxResource<CsvExportJobDto[], Session | undefined>({
    params: () => this.authService.sessionResolved() ? this.authService.session() : undefined,
    stream: () => this.exportService.getHistory(),
  });

  readonly sort = signal<TableSort<'date' | 'name' | 'fileSize'>>({ column: 'date', descending: true });

  readonly jobs = computed(() =>
    sortRows(
      this.historyResource.hasValue() ? this.historyResource.value() : [],
      this.sort(),
      (job, column) => {
        if (column === 'name') return this.baseName(job);
        // Exports without a file have size 0, which is shown as blank.
        return column === 'fileSize' ? job.fileSize || null : Date.parse(job.createdAt ?? '');
      },
      localeFromLanguage(this.translate.currentLang),
    ),
  );

  constructor() {
    effect(() => {
      this.exportService.historyVersion();
      untracked(() => {
        if (this.authService.sessionResolved()) this.historyResource.reload();
      });
    });

    effect(() => {
      const jobs = this.historyResource.value() ?? [];
      const hasActiveJobs = jobs.some((j) => j.status === CSV_EXPORT_STATUS.Pending || j.status === CSV_EXPORT_STATUS.Processing);

      if (hasActiveJobs && !this.pollTimer) {
        this.pollTimer = setInterval(() => this.historyResource.reload(), 1000);
      } else if (!hasActiveJobs && this.pollTimer) {
        clearInterval(this.pollTimer);
        this.pollTimer = null;
      }
    });
  }

  ngOnDestroy(): void {
    if (this.pollTimer) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }

  getExportName(job: CsvExportJobDto): string {
    const baseName = this.baseName(job);
    if (job.status === CSV_EXPORT_STATUS.Processing && (job.totalRows ?? 0) > 0) {
      // Note: maxes out at "95%" as it takes few seconds from the file is finished procesing and it is uploaded to blob storage
      const percent = Math.min(Math.round(((job.rowsProcessed ?? 0) / job.totalRows!) * 100), 95);
      return this.translate.instant('mittArtskart.exportProcessing', { percent, name: baseName });
    }
    if (job.status === CSV_EXPORT_STATUS.Pending) {
      return this.translate.instant('mittArtskart.exportPending', { name: baseName });
    }
    return baseName;
  }

  private baseName(job: CsvExportJobDto): string {
    return job.name ?? this.translate.instant('mittArtskart.exportBaseName', { id: job.id });
  }

  getFileName(job: CsvExportJobDto, extension: string): string {
    return `${job.fileName}.${extension}`;
  }

  isDownloadable(job: CsvExportJobDto): boolean {
    return job.status === CSV_EXPORT_STATUS.Complete;
  }

  isFailed(job: CsvExportJobDto): boolean {
    return job.status === CSV_EXPORT_STATUS.Failed;
  }

  /** En jobb kan avbrytes så lenge den ikke er ferdig, feilet eller alt avbrutt. */
  isCancellable(job: CsvExportJobDto): boolean {
    return job.status === CSV_EXPORT_STATUS.Pending || job.status === CSV_EXPORT_STATUS.Processing;
  }

  isCancelled(job: CsvExportJobDto): boolean {
    return job.status === CSV_EXPORT_STATUS.Cancelled;
  }

  onCancel(job: CsvExportJobDto): void {
    if (!job.id || !this.isCancellable(job)) return;

    this.exportService.cancelExport(job.id).subscribe({
      next: () => {
        // Pollingen må stoppes eksplisitt — ellers fortsetter den å spørre etter
        // en jobb som ikke lenger kommer til å endre status, og avslutter med en
        // «eksporten feilet»-toast for noe brukeren selv avbrøt.
        this.exportService.stopTracking(job.id!);
        this.historyResource.reload();
        this.alertService.showSuccess(this.translate.instant('mittArtskart.cancelled'));
      },
      error: (error: unknown) =>
        this.alertService.showError(
          apiErrorMessage(error, this.translate.instant('mittArtskart.cancelFailed')),
        ),
    });
  }

  onDownload(job: CsvExportJobDto): void {
    if (!job.id) return;
    this.exportService.downloadFile(job.id).subscribe({
      next: (blob) => this.triggerDownload(blob, this.getFileName(job, 'csv')),
      error: () => this.alertService.showError(this.translate.instant('mittArtskart.downloadFailed')),
    });
  }

  onDownloadExcel(job: CsvExportJobDto): void {
    if (!job.id) return;
    this.exportService.downloadExcelFile(job.id).subscribe({
      next: (blob) => this.triggerDownload(blob, this.getFileName(job, 'xlsx')),
      error: () => this.alertService.showError(this.translate.instant('mittArtskart.downloadFailed')),
    });
  }

  private triggerDownload(blob: Blob, fileName: string): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
  }
}
