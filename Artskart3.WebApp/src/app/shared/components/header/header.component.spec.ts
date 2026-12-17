import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTranslateService } from '@ngx-translate/core';
import { of } from 'rxjs';
import '@artsdatabanken/components';
import { AuthService } from '../../services/auth/auth.service';
import { LanguageService } from '../../services/languages/language.service';
import { HeaderComponent } from './header.component';

describe('HeaderComponent', () => {
  beforeEach(() => {
    const root = document.documentElement;
    const theme = root.getAttribute('data-theme');
    vi.stubGlobal('matchMedia', () => ({ matches: false }));

    onTestFinished(() => {
      vi.unstubAllGlobals();
      if (theme === null) root.removeAttribute('data-theme');
      else root.setAttribute('data-theme', theme);
    });
  });

  function renderHeader(authenticated: boolean) {
    const authService = {
      sessionResolved: () => true,
      isAnonymous: () => !authenticated,
      isAuthenticated: () => authenticated,
      username: () => 'Test user',
      login: () => undefined,
      logout: () => undefined,
    };
    TestBed.configureTestingModule({
      imports: [HeaderComponent],
      providers: [
        provideRouter([]),
        provideTranslateService(),
        { provide: AuthService, useValue: authService },
        { provide: LanguageService, useValue: { getLanguage$: () => of('no'), getSupportedLanguages: () => ['no'] } },
      ],
    });
    const fixture = TestBed.createComponent(HeaderComponent);
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement, authService };
  }

  it('starts login directly from the desktop header when signed out', async () => {
    const { fixture, element, authService } = renderHeader(false);
    const login = vi.spyOn(authService, 'login');

    element.querySelector<HTMLButtonElement>('.header-right .user-control button')?.click();
    await fixture.whenStable();

    expect(login).toHaveBeenCalledOnce();
    expect(element.querySelector('.user-dropdown')).toBeNull();
  });

  it('keeps the profile and logout actions in the signed-in desktop menu', async () => {
    const { fixture, element, authService } = renderHeader(true);
    const logout = vi.spyOn(authService, 'logout');

    element.querySelector<HTMLButtonElement>('.header-right .user-control button')?.click();
    await fixture.whenStable();

    const menu = element.querySelector('.user-dropdown');
    expect(menu?.querySelector('a')?.getAttribute('href')).toBe(fixture.componentInstance.userProfileUrl);
    menu?.querySelector<HTMLElement>('adb-button')?.click();
    await fixture.whenStable();

    expect(logout).toHaveBeenCalledOnce();
    expect(element.querySelector('.user-dropdown')).toBeNull();
  });
});
