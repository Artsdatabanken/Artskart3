import { DOCUMENT } from '@angular/common';
import { computed, DestroyRef, inject, Service, signal } from '@angular/core';

type Panel = 'filter' | 'feedback' | 'navigation' | 'observation';

@Service()
export class MapPanelStateService {
  private readonly panels = signal<Record<Panel, boolean>>({
    filter: false,
    feedback: false,
    navigation: false,
    observation: false,
  });
  private readonly media = inject(DOCUMENT).defaultView?.matchMedia?.('(max-width: 768px)');
  private readonly mobile = signal(this.media?.matches ?? false);

  readonly closeMapMenus = computed(() => this.mobile() && Object.values(this.panels()).some(Boolean));

  constructor() {
    const updateMobile = (event: MediaQueryListEvent) => this.mobile.set(event.matches);
    this.media?.addEventListener('change', updateMobile);
    inject(DestroyRef).onDestroy(() => this.media?.removeEventListener('change', updateMobile));
  }

  setOpen(panel: Panel, open: boolean): void {
    this.panels.update((panels) => (panels[panel] === open ? panels : { ...panels, [panel]: open }));
  }
}
