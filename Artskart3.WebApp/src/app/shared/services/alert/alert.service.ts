import { Injectable, signal, computed } from '@angular/core';

export type AlertVariant = 'danger' | 'warning' | 'success' | 'info';

export interface AlertLink {
  text: string;
  route: string;
}

export interface AlertOptions {
  heading?: string;
  closable?: boolean;
  /** Auto-dismiss delay in milliseconds. Defaults to 0, which keeps the alert open until closed. */
  autoDismissMs?: number;
  /** Optional link rendered below the message, navigates via Angular Router. */
  link?: AlertLink;
}

export interface AlertItem {
  id: number;
  message: string;
  variant: AlertVariant;
  heading?: string;
  closable: boolean;
  autoDismissMs: number;
  link?: AlertLink;
}

const DEFAULT_AUTO_DISMISS_MS = 0;
const MAX_VISIBLE = 3;

@Injectable({
  providedIn: 'root',
})
export class AlertService {
  private nextId = 0;
  private readonly items = signal<AlertItem[]>([]);
  private readonly timers = new Map<number, ReturnType<typeof setTimeout>>();

  /** The currently visible alerts (max 3). Remaining are queued. */
  readonly visibleAlerts = computed(() => this.items().slice(0, MAX_VISIBLE));

  show(message: string, variant: AlertVariant, options?: AlertOptions): number {
    const autoDismissMs = options?.autoDismissMs ?? DEFAULT_AUTO_DISMISS_MS;
    const id = this.nextId++;

    const item: AlertItem = {
      id,
      message,
      variant,
      heading: options?.heading,
      closable: options?.closable ?? true,
      autoDismissMs,
      link: options?.link,
    };

    this.items.update(list => [...list, item]);

    if (autoDismissMs > 0) {
      const timer = setTimeout(() => this.dismiss(id), autoDismissMs);
      this.timers.set(id, timer);
    }
    return id;
  }

  showError(message: string, options?: AlertOptions): void {
    this.show(message, 'danger', options);
  }

  showWarning(message: string, options?: AlertOptions): number {
    return this.show(message, 'warning', options);
  }

  showSuccess(message: string, options?: AlertOptions): void {
    this.show(message, 'success', options);
  }

  showInfo(message: string, options?: AlertOptions): void {
    this.show(message, 'info', options);
  }

  dismiss(id: number): void {
    const timer = this.timers.get(id);
    if (timer != null) {
      clearTimeout(timer);
      this.timers.delete(id);
    }
    this.items.update(list => list.filter(item => item.id !== id));
  }

  dismissAll(): void {
    for (const timer of this.timers.values()) {
      clearTimeout(timer);
    }
    this.timers.clear();
    this.items.set([]);
  }
}
