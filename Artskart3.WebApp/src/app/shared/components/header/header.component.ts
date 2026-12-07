import {
  Component,
  input,
  OnInit,
  OnDestroy,
  CUSTOM_ELEMENTS_SCHEMA,
  inject,
  viewChild,
  ElementRef,
  afterNextRender,
  Injector,
} from '@angular/core';
import { CommonModule, DOCUMENT } from '@angular/common';
import { RouterModule } from '@angular/router';
import { TranslateModule } from '@ngx-translate/core';
import { Subject } from 'rxjs';
import { takeUntil } from 'rxjs/operators';
import { LanguageService, SupportedLanguage } from '../../services/languages/language.service';
import { AuthService } from '../../services/auth/auth.service';
import { RUNTIME_ENVIRONMENT } from '../../runtime-environment';
import { MapPanelStateService } from '../../services/map/map-panel-state.service';

export interface MenuItem {
  label: string;
  href: string;
  ariaLabel?: string;
}

interface CookieConsentWindow {
  CookieConsent?: {
    renew?(): void;
  };
}

@Component({
  selector: 'app-header',
  imports: [CommonModule, RouterModule, TranslateModule],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  templateUrl: './header.component.html',
  styleUrl: './header.component.css',
})
export class HeaderComponent implements OnInit, OnDestroy {
  readonly projectName = input('Artskart');
  readonly menuItems = input<MenuItem[]>([]);
  readonly runtimeEnvironment = inject(RUNTIME_ENVIRONMENT);
  readonly aboutUrl = 'https://artsdatabanken.no/kart/om-artskart';
  readonly userProfileUrl = this.runtimeEnvironment.isProduction ? 'https://id.artsdatabanken.no' : 'https://id.test.artsdatabanken.no';

  isMenuOpen = false;
  isLanguageMenuOpen = false;
  isUserMenuOpen = false;
  currentLanguage: SupportedLanguage = 'no';
  supportedLanguages: SupportedLanguage[] = [];

  languageNames: Record<SupportedLanguage, string> = {
    en: 'English',
    no: 'Norsk',
  };

  private destroy$ = new Subject<void>();
  private readonly injector = inject(Injector);
  private readonly userMenuButton = viewChild<ElementRef<HTMLButtonElement>>('userMenuButton');
  private readonly burgerMenuButton = viewChild<ElementRef<HTMLButtonElement>>('burgerMenuButton');

  private readonly languageService = inject(LanguageService);
  private readonly mapPanelState = inject(MapPanelStateService);
  private readonly cookieWindow = inject(DOCUMENT).defaultView as (Window & CookieConsentWindow) | null;
  readonly authService = inject(AuthService);

  ngOnInit(): void {
    this.languageService
      .getLanguage$()
      .pipe(takeUntil(this.destroy$))
      .subscribe((lang) => {
        this.currentLanguage = lang;
        this.isLanguageMenuOpen = false;
      });

    this.supportedLanguages = this.languageService.getSupportedLanguages();
  }

  ngOnDestroy(): void {
    this.mapPanelState.setOpen('navigation', false);
    this.destroy$.next();
    this.destroy$.complete();
  }

  toggleBurgerMenu(): void {
    this.isMenuOpen = !this.isMenuOpen;
    this.mapPanelState.setOpen('navigation', this.isMenuOpen);
    if (this.isMenuOpen) {
      this.isLanguageMenuOpen = false;
    }
  }

  closeBurgerMenu(): void {
    this.isMenuOpen = false;
    this.mapPanelState.setOpen('navigation', false);
  }

  onMenuItemClick(): void {
    if (this.isMenuOpen) {
      this.closeBurgerMenu();
    }
  }

  // Closing the menu removes the focused link, which would drop focus to <body>.
  onExternalLinkClick(): void {
    const menuButton = this.isMenuOpen ? this.burgerMenuButton : this.userMenuButton;
    this.closeUserMenu();
    this.closeBurgerMenu();
    afterNextRender(() => menuButton()?.nativeElement.focus(), { injector: this.injector });
  }

  openCookieSettings(): void {
    this.cookieWindow?.CookieConsent?.renew?.();
    this.onMenuItemClick();
  }

  toggleLanguageMenu(): void {
    this.isLanguageMenuOpen = !this.isLanguageMenuOpen;
    if (this.isLanguageMenuOpen) {
      this.isUserMenuOpen = false;
    }
  }

  closeLanguageMenu(): void {
    this.isLanguageMenuOpen = false;
  }

  toggleUserMenu(): void {
    this.isUserMenuOpen = !this.isUserMenuOpen;
    if (this.isUserMenuOpen) {
      this.isLanguageMenuOpen = false;
    }
  }

  closeUserMenu(): void {
    this.isUserMenuOpen = false;
  }

  changeLanguage(lang: SupportedLanguage): void {
    this.languageService
      .setLanguage(lang)
      .pipe(takeUntil(this.destroy$))
      .subscribe(() => {
        this.closeLanguageMenu();
      });
  }

  getLanguageName(lang: SupportedLanguage): string {
    return this.languageNames[lang] || lang;
  }
}
