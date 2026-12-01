import {
  Component,
  CUSTOM_ELEMENTS_SCHEMA,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  model,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { ModalComponent } from '../modal/modal.component';
import { AlertService } from '../../services/alert/alert.service';
import { AuthService } from '../../services/auth/auth.service';
import { SavedFilterService } from '../../services/saved-filter/saved-filter.service';
import { ShareFilterService } from '../../services/share-filter/share-filter.service';
import { SavedFilterDto } from '../../types/api.types';
import { apiErrorMessage } from '../../utils/api-error';

type ShareStep = 'link' | 'save' | 'login';

const COPIED_FEEDBACK_MS = 2000;

@Component({
  selector: 'app-share-filter-dialog',
  imports: [ModalComponent, TranslateModule],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './share-filter-dialog.component.html',
  styleUrls: ['../save-filter-dialog/save-filter-dialog.component.css', './share-filter-dialog.component.css'],
})
export class ShareFilterDialogComponent {
  private readonly shareFilter = inject(ShareFilterService);
  private readonly savedFilterService = inject(SavedFilterService);
  private readonly authService = inject(AuthService);
  private readonly alertService = inject(AlertService);
  private readonly translate = inject(TranslateService);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  readonly open = model(false);
  /** A saved filter to share. Without one, the dialog shares the filter set in the panel. */
  readonly savedFilter = input<SavedFilterDto | null>(null);

  private readonly savedHere = signal<SavedFilterDto | null>(null);
  readonly sharedSavedFilter = computed(() => this.savedFilter() ?? this.savedHere());

  readonly link = computed(() => {
    if (!this.open()) return null;
    const id = this.sharedSavedFilter()?.id;
    return id ? this.shareFilter.savedFilterLink(id) : this.shareFilter.currentFilterLink();
  });

  readonly step = computed<ShareStep>(() => {
    if (this.link()) return 'link';
    return this.authService.isAuthenticated() ? 'save' : 'login';
  });

  readonly name = signal('');
  readonly saving = signal(false);
  readonly copied = signal(false);
  readonly copyFailed = signal(false);

  readonly confirmLabel = computed(() => {
    switch (this.step()) {
      case 'link':
        return this.copied() ? 'shareFilter.copied' : 'shareFilter.copy';
      case 'save':
        return this.saving() ? 'savedFilters.saving' : 'savedFilters.saveConfirm';
      case 'login':
        return 'header.login';
    }
  });

  readonly canShareNatively =
    typeof navigator.share === 'function' && typeof matchMedia === 'function' && matchMedia('(pointer: coarse)').matches;

  private readonly linkInput = viewChild<ElementRef<HTMLInputElement>>('linkInput');
  private copiedTimer: ReturnType<typeof setTimeout> | undefined;
  private closeCount = 0;

  constructor() {
    this.destroyRef.onDestroy(() => clearTimeout(this.copiedTimer));
  }

  onConfirm(): void {
    switch (this.step()) {
      case 'link':
        void this.copy();
        return;
      case 'save':
        this.save();
        return;
      case 'login':
        this.shareFilter.loginToSave();
        return;
    }
  }

  selectLink(): void {
    this.linkInput()?.nativeElement.select();
  }

  async shareNatively(): Promise<void> {
    const url = this.link();
    if (!url) return;
    try {
      await navigator.share({ title: this.sharedSavedFilter()?.name, url });
    } catch {
      // Closing the share menu also rejects.
    }
  }

  close(): void {
    if (this.saving()) return;
    this.closeCount++;
    clearTimeout(this.copiedTimer);
    this.open.set(false);
    this.savedHere.set(null);
    this.name.set('');
    this.saving.set(false);
    this.copied.set(false);
    this.copyFailed.set(false);
  }

  private async copy(): Promise<void> {
    const url = this.link();
    if (!url) return;
    const opening = this.closeCount;
    try {
      await navigator.clipboard.writeText(url);
    } catch {
      if (opening !== this.closeCount) return;
      this.copyFailed.set(true);
      this.selectLink();
      return;
    }
    if (opening !== this.closeCount) return;
    this.copyFailed.set(false);
    this.copied.set(true);
    clearTimeout(this.copiedTimer);
    this.copiedTimer = setTimeout(() => this.copied.set(false), COPIED_FEEDBACK_MS);
  }

  private save(): void {
    const name = this.name().trim();
    if (!name || this.saving()) return;

    this.saving.set(true);
    this.savedFilterService
      .create(name, false)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          this.saving.set(false);
          this.savedHere.set(saved);
          afterNextRender(() => this.linkInput()?.nativeElement.focus(), { injector: this.injector });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.alertService.showError(apiErrorMessage(error, this.translate.instant('savedFilters.saveFailed')));
        },
      });
  }
}
