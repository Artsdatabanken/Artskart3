import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideTranslateService } from '@ngx-translate/core';
import { MapPanelStateService } from '../../services/map/map-panel-state.service';
import { HeaderComponent } from './header.component';

describe('HeaderComponent', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('reports the mobile navigation opening and closing', async () => {
    vi.stubGlobal('matchMedia', () => ({ matches: true, addEventListener: vi.fn(), removeEventListener: vi.fn() }));
    await TestBed.configureTestingModule({
      imports: [HeaderComponent],
      providers: [provideRouter([]), provideTranslateService(), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(HeaderComponent);
    fixture.detectChanges();
    const state = vi.spyOn(TestBed.inject(MapPanelStateService), 'setOpen');

    fixture.nativeElement.querySelector('.burger-menu-btn').click();
    fixture.detectChanges();
    expect(state).toHaveBeenLastCalledWith('navigation', true);
    fixture.nativeElement.querySelector('.close-btn').click();
    fixture.detectChanges();
    expect(state).toHaveBeenLastCalledWith('navigation', false);
  });
});
