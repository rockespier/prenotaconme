import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { API_CLIENT, Schemas } from '../../core/api/api-client';
import { Notifier } from '../../shared/api-errors';
import { confirmDelete } from '../../shared/confirm-dialog';

/**
 * F2-04: the business's WhatsApp number on Meta's Cloud API (ids from the Meta app's "API setup" page). Admin only,
 * on the dashboard; hidden while the platform has no WhatsApp set up. Embedded Signup (F5-01) will replace the form.
 */
@Component({
  selector: 'app-whatsapp-settings',
  imports: [FormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, TranslocoPipe],
  template: `
    @if (account(); as a) {
      @if (a.phoneNumberId || a.available) {
        <section class="whatsapp">
          <h2>WhatsApp</h2>
          @if (a.phoneNumberId) {
            <p class="muted">{{ 'whatsapp.connected' | transloco }}</p>
            <div class="connected">
              <a mat-stroked-button [href]="'https://wa.me/' + a.displayPhoneNumber" target="_blank" rel="noopener">
                <mat-icon>chat</mat-icon>+{{ a.displayPhoneNumber }}@if (a.verifiedName) { · {{ a.verifiedName }}}
              </a>
              <button mat-button (click)="remove()" [disabled]="busy()">{{ 'whatsapp.remove' | transloco }}</button>
            </div>
          } @else {
            <p class="muted">{{ 'whatsapp.hint' | transloco }}</p>
            <form class="ids" (ngSubmit)="save()">
              <mat-form-field subscriptSizing="dynamic">
                <mat-label>{{ 'whatsapp.phoneNumberId' | transloco }}</mat-label>
                <input matInput name="phoneNumberId" [(ngModel)]="phoneNumberId" inputmode="numeric" autocomplete="off" />
              </mat-form-field>
              <mat-form-field subscriptSizing="dynamic">
                <mat-label>{{ 'whatsapp.wabaId' | transloco }}</mat-label>
                <input matInput name="wabaId" [(ngModel)]="wabaId" inputmode="numeric" autocomplete="off" />
              </mat-form-field>
              <mat-form-field subscriptSizing="dynamic" class="wide">
                <mat-label>{{ 'whatsapp.token' | transloco }}</mat-label>
                <input matInput name="accessToken" [(ngModel)]="accessToken" type="password" autocomplete="off" spellcheck="false" />
                <mat-hint>{{ 'whatsapp.tokenHint' | transloco }}</mat-hint>
              </mat-form-field>
              <button mat-flat-button type="submit" [disabled]="!phoneNumberId.trim() || !wabaId.trim() || busy()">
                {{ 'whatsapp.connect' | transloco }}
              </button>
            </form>
          }
          @if (a.webhookUrl) {
            <p class="muted webhook">{{ 'whatsapp.webhook' | transloco }} <code>{{ a.webhookUrl }}</code></p>
          }
        </section>
      }
    }
  `,
  styles: `
    .whatsapp {
      margin: 0 0 var(--space-6);
      padding: var(--space-5);
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--radius-l);
    }
    h2 { margin: 0 0 var(--space-1); font: var(--mat-sys-title-medium); font-weight: 600; }
    .connected, .ids { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-3); margin-top: var(--space-3); }
    .ids mat-form-field { flex: 1; min-width: 200px; }
    .ids .wide { flex-basis: 100%; }
    .webhook { margin: var(--space-4) 0 0; font: var(--mat-sys-body-small); overflow-wrap: anywhere; }
  `,
})
export class WhatsAppSettings implements OnInit {
  private readonly api = inject(API_CLIENT);
  private readonly dialog = inject(MatDialog);
  private readonly notifier = inject(Notifier);
  private readonly transloco = inject(TranslocoService);

  protected readonly account = signal<Schemas['WhatsAppAccountDto'] | null>(null);
  protected readonly busy = signal(false);
  protected phoneNumberId = '';
  protected wabaId = '';
  protected accessToken = '';

  ngOnInit(): void {
    void this.load();
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    const { data, error } = await this.api.PUT('/api/notifications/whatsapp/account', {
      body: { phoneNumberId: this.phoneNumberId.trim(), wabaId: this.wabaId.trim(), accessToken: this.accessToken.trim() || null },
    });
    this.busy.set(false);
    if (error) {
      this.notifier.error(error);
      return;
    }
    this.accessToken = '';
    this.account.set(data);
    this.notifier.saved();
  }

  protected async remove(): Promise<void> {
    if (!(await confirmDelete(this.dialog, this.transloco.translate('whatsapp.confirmRemove')))) return;
    this.busy.set(true);
    const { error } = await this.api.DELETE('/api/notifications/whatsapp/account');
    this.busy.set(false);
    if (error) this.notifier.error(error);
    else await this.load();
  }

  private async load(): Promise<void> {
    const { data } = await this.api.GET('/api/notifications/whatsapp/account');
    this.account.set(data ?? null);
  }
}
