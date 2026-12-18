import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { TranslateModule } from '@ngx-translate/core';
import { Subject, of, throwError } from 'rxjs';
import { ShareFilterDialogComponent } from './share-filter-dialog.component';
import { AlertService } from '../../services/alert/alert.service';
import { AuthService } from '../../services/auth/auth.service';
import { SavedFilterService } from '../../services/saved-filter/saved-filter.service';
import { ShareFilterService } from '../../services/share-filter/share-filter.service';
import { SavedFilterDto } from '../../types/api.types';

describe('ShareFilterDialogComponent', () => {
  let fixture: ComponentFixture<ShareFilterDialogComponent>;
  const isAuthenticated = signal(true);
  const shareFilter = {
    currentFilterLink: vi.fn<() => string | null>(),
    savedFilterLink: (id: string) => `https://artskart.test/?savedFilter=${id}`,
    loginToSave: vi.fn(),
  };
  const savedFilterService = { create: vi.fn() };
  const alertService = { showError: vi.fn() };
  const writeText = vi.fn<(text: string) => Promise<void>>();

  const saved: SavedFilterDto = { id: 'abc', name: 'Fugler i Oslo', filter: {}, isDefault: false };
  const originalClipboard = Object.getOwnPropertyDescriptor(navigator, 'clipboard');

  afterEach(() => {
    if (originalClipboard) Object.defineProperty(navigator, 'clipboard', originalClipboard);
    else delete (navigator as { clipboard?: Clipboard }).clipboard;
  });

  beforeEach(async () => {
    vi.clearAllMocks();
    isAuthenticated.set(true);
    shareFilter.currentFilterLink.mockReturnValue('https://artskart.test/?filter=%7B%7D');
    writeText.mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });

    await TestBed.configureTestingModule({
      imports: [ShareFilterDialogComponent, TranslateModule.forRoot()],
      providers: [
        { provide: ShareFilterService, useValue: shareFilter },
        { provide: SavedFilterService, useValue: savedFilterService },
        { provide: AuthService, useValue: { isAuthenticated } },
        { provide: AlertService, useValue: alertService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ShareFilterDialogComponent);
  });

  async function open(): Promise<void> {
    fixture.componentInstance.open.set(true);
    fixture.detectChanges();
    await fixture.whenStable();
  }

  const el = (): HTMLElement => fixture.nativeElement;
  const linkInput = (): HTMLInputElement | null => el().querySelector('#share-filter-link');
  const footerButtons = (): HTMLElement[] => Array.from(el().querySelectorAll('.modal-footer adb-button'));
  const confirmButton = (): HTMLElement => footerButtons()[footerButtons().length - 1];

  async function confirm(): Promise<void> {
    confirmButton().click();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('builds no link while closed', () => {
    fixture.detectChanges();

    expect(shareFilter.currentFilterLink).not.toHaveBeenCalled();
  });

  it('shows the link to the current filter and copies it', async () => {
    await open();

    expect(linkInput()?.value).toBe('https://artskart.test/?filter=%7B%7D');
    expect(el().querySelector('.hint')?.textContent?.trim()).toBe('shareFilter.snapshotHint');
    expect(confirmButton().textContent?.trim()).toBe('shareFilter.copy');

    await confirm();

    expect(writeText).toHaveBeenCalledWith('https://artskart.test/?filter=%7B%7D');
    expect(confirmButton().textContent?.trim()).toBe('shareFilter.copied');
    expect(el().querySelector('[aria-live]')?.textContent?.trim()).toBe('shareFilter.copiedAnnouncement');
  });

  it('shares the link using the native share button in the footer', async () => {
    const originalShare = Object.getOwnPropertyDescriptor(navigator, 'share');
    Object.defineProperty(navigator, 'share', { value: () => Promise.resolve(), configurable: true });
    const share = vi.spyOn(navigator, 'share');
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query === '(pointer: coarse)' }));
    onTestFinished(() => {
      share.mockRestore();
      if (originalShare) Object.defineProperty(navigator, 'share', originalShare);
      else Reflect.deleteProperty(navigator, 'share');
      vi.unstubAllGlobals();
    });

    fixture.destroy();
    fixture = TestBed.createComponent(ShareFilterDialogComponent);
    await open();

    const button = el().querySelector<HTMLElement>('.modal-footer adb-icon-button');
    expect(button).not.toBeNull();
    expect(button?.getAttribute('aria-label')).toBe('shareFilter.shareVia');
    button?.click();

    expect(share).toHaveBeenCalledWith({ title: undefined, url: 'https://artskart.test/?filter=%7B%7D' });
  });

  it('focuses and selects the link when the dialog opens', async () => {
    await open();
    await new Promise((resolve) => setTimeout(resolve, 0));

    const input = linkInput();
    expect(input).not.toBeNull();
    expect(document.activeElement).toBe(input);
    expect(input?.selectionStart).toBe(0);
    expect(input?.selectionEnd).toBe(input?.value.length);
  });

  it('closes the link dialog using the header button', async () => {
    await open();

    expect(footerButtons()).toHaveLength(1);
    const closeButton = el().querySelector<HTMLButtonElement>('.modal-header button');
    expect(closeButton?.getAttribute('aria-label')).toBe('common.close');
    closeButton?.click();

    expect(fixture.componentInstance.open()).toBe(false);
  });

  it('asks the user to copy by hand when the browser refuses the clipboard', async () => {
    writeText.mockRejectedValue(new Error('NotAllowedError'));
    await open();

    await confirm();

    const failure = el().querySelector('.copy-failed');
    expect(failure?.textContent?.trim()).toBe('shareFilter.copyFailed');
    expect(failure?.getAttribute('role')).toBe('alert');
    expect(confirmButton().textContent?.trim()).toBe('shareFilter.copy');
  });

  it('shares a saved filter by its ID and says that the name is visible', async () => {
    fixture.componentRef.setInput('savedFilter', saved);
    await open();

    expect(linkInput()?.value).toBe('https://artskart.test/?savedFilter=abc');
    expect(el().querySelector('.hint')?.textContent?.trim()).toBe('shareFilter.savedHint');
    expect(shareFilter.currentFilterLink).not.toHaveBeenCalled();
  });

  describe('a filter too long for a link', () => {
    beforeEach(() => shareFilter.currentFilterLink.mockReturnValue(null));

    it('saves it under a name and then shows the short link', async () => {
      savedFilterService.create.mockReturnValue(of(saved));
      await open();
      expect(linkInput()).toBeNull();
      expect(el().querySelector('.modal-header button')).toBeNull();
      expect(footerButtons()).toHaveLength(2);

      const name = el().querySelector('#share-filter-name-input') as HTMLInputElement;
      name.value = '  Fugler i Oslo ';
      name.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      await confirm();

      expect(savedFilterService.create).toHaveBeenCalledWith('Fugler i Oslo', false);
      expect(linkInput()?.value).toBe('https://artskart.test/?savedFilter=abc');
      expect(el().querySelector('.modal-header button')).not.toBeNull();
      expect(footerButtons()).toHaveLength(1);
    });

    it('keeps the name field when saving fails', async () => {
      savedFilterService.create.mockReturnValue(throwError(() => new Error('500')));
      await open();
      fixture.componentInstance.name.set('Fugler');
      fixture.detectChanges();

      await confirm();

      expect(alertService.showError).toHaveBeenCalled();
      expect(el().querySelector('#share-filter-name-input')).not.toBeNull();
    });

    it('offers login to anonymous users', async () => {
      isAuthenticated.set(false);
      await open();

      expect(el().querySelector('.hint')?.textContent?.trim()).toBe('shareFilter.tooLongLogin');
      await confirm();

      expect(shareFilter.loginToSave).toHaveBeenCalled();
    });
  });

  it('stays open while saving, so the save is neither lost from view nor repeated', async () => {
    shareFilter.currentFilterLink.mockReturnValue(null);
    const response = new Subject<SavedFilterDto>();
    savedFilterService.create.mockReturnValue(response);
    await open();
    fixture.componentInstance.name.set('Fugler');
    fixture.detectChanges();
    await confirm();

    fixture.componentInstance.close();
    expect(fixture.componentInstance.open()).toBe(true);

    response.next(saved);
    response.complete();
    fixture.detectChanges();

    expect(linkInput()?.value).toBe('https://artskart.test/?savedFilter=abc');
    expect(savedFilterService.create).toHaveBeenCalledTimes(1);
  });

  it('ignores a copy that finishes after the dialog was closed', async () => {
    let finishCopy!: () => void;
    writeText.mockReturnValue(new Promise<void>((resolve) => (finishCopy = resolve)));
    await open();
    confirmButton().click();

    fixture.componentInstance.close();
    finishCopy();
    await fixture.whenStable();
    await open();

    expect(confirmButton().textContent?.trim()).toBe('shareFilter.copy');
  });

  it('starts over when it is opened again', async () => {
    shareFilter.currentFilterLink.mockReturnValue(null);
    savedFilterService.create.mockReturnValue(of(saved));
    await open();
    fixture.componentInstance.name.set('Fugler');
    fixture.detectChanges();
    await confirm();
    expect(linkInput()).not.toBeNull();

    fixture.componentInstance.close();
    fixture.detectChanges();
    await open();

    expect(linkInput()).toBeNull();
    expect((el().querySelector('#share-filter-name-input') as HTMLInputElement).value).toBe('');
  });
});
