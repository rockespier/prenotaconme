import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { TranslocoPipe } from '@jsverse/transloco';
import { API_CLIENT } from '../../core/api/api-client';

/**
 * F3-02: link this account to the business's WhatsApp number. The wa.me link opens WhatsApp with a one-time code
 * already written; sending it links the number. Hidden when the business has no WhatsApp. The state is read again
 * when the user comes back from WhatsApp.
 */
@Component({
  selector: 'app-whatsapp-link',
  imports: [MatButtonModule, MatIconModule, TranslocoPipe],
  template: `
    @if (number()) {
      <section class="whatsapp" [class.on]="linked()">
        <mat-icon class="lead" aria-hidden="true">chat</mat-icon>
        <div class="text">
          <strong>WhatsApp</strong>
          <span class="muted">{{ (linked() ? 'whatsapp.linked' : 'whatsapp.linkHint') | transloco }}</span>
        </div>
        @if (linked()) {
          <button mat-button (click)="unlink()" [disabled]="busy()">{{ 'whatsapp.unlink' | transloco }}</button>
        } @else {
          <button mat-flat-button (click)="link()" [disabled]="busy()">{{ 'whatsapp.link' | transloco }}</button>
        }
      </section>
    }
  `,
  styles: `
    .whatsapp {
      display: flex;
      align-items: center;
      gap: var(--space-3);
      margin: 0 0 var(--space-5);
      padding: var(--space-3) var(--space-4);
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--radius-l);
    }
    .whatsapp.on { background: color-mix(in srgb, var(--mat-sys-primary) 5%, transparent); }
    .lead { color: #25d366; flex: none; }
    .text { flex: 1; display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .muted { font: var(--mat-sys-body-small); }
    button { flex: none; }
    @media (max-width: 599px) {
      .whatsapp { flex-wrap: wrap; }
      button { margin-left: auto; }
    }
  `,
})
export class WhatsAppLink {
  private readonly api = inject(API_CLIENT);

  /** Business slug for public pages; in the backoffice the selected business is used. */
  readonly slug = input<string | null>(null);

  protected readonly number = signal<string | null>(null);
  protected readonly linked = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    effect(() => {
      this.slug();
      untracked(() => void this.load());
    });

    const onFocus = () => void this.load();
    window.addEventListener('focus', onFocus);
    inject(DestroyRef).onDestroy(() => window.removeEventListener('focus', onFocus));
  }

  /** The tab is opened before the await so popup blockers allow it. */
  protected async link(): Promise<void> {
    const tab = window.open('', '_blank');
    this.busy.set(true);
    const { data } = await this.api.POST('/api/notifications/whatsapp/link', { headers: this.headers() });
    this.busy.set(false);
    if (!tab) return;
    if (data) {
      tab.opener = null;
      tab.location.href = data.url;
    } else {
      tab.close();
    }
  }

  protected async unlink(): Promise<void> {
    this.busy.set(true);
    await this.api.DELETE('/api/notifications/whatsapp/link', { headers: this.headers() });
    this.busy.set(false);
    this.linked.set(false);
  }

  private async load(): Promise<void> {
    const { data } = await this.api.GET('/api/notifications/whatsapp/link', { headers: this.headers() });
    this.number.set(data?.phoneNumber ?? null);
    this.linked.set(data?.linked ?? false);
  }

  private headers(): Record<string, string> | undefined {
    const slug = this.slug();
    return slug ? { 'X-Tenant': slug } : undefined;
  }
}
