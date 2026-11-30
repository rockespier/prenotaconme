import { Component, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { API_CLIENT, Schemas } from '../../../core/api/api-client';
import { Notifier } from '../../../shared/api-errors';
import { confirmDelete } from '../../../shared/confirm-dialog';
import { CompensationDialog, CompensationDialogData } from './compensation-dialog';

type Compensation = Schemas['CompensationDto'];

interface StaffPay {
  id: string;
  displayName: string;
  isActive: boolean;
  /** Newest first. */
  history: Compensation[];
  /** In effect in the selected month. */
  current: Compensation | null;
}

/** F4-07: how each staff member is paid, with its history (a change applies from its month on). */
@Component({
  selector: 'app-compensations-tab',
  imports: [MatButtonModule, MatIconModule, TranslocoPipe],
  template: `
    <p class="muted intro">{{ 'finance.pay.intro' | transloco }}</p>
    <div class="table-card">
      <table>
        <thead><tr>
          <th>{{ 'common.name' | transloco }}</th>
          <th>{{ 'finance.pay.inMonth' | transloco }}</th>
          <th></th>
        </tr></thead>
        <tbody>
          @for (s of rows(); track s.id) {
            <tr [class.inactive]="!s.isActive">
              <td>{{ s.displayName }}</td>
              <td>
                @if (s.current; as c) {
                  <span class="pill">{{ 'finance.pay.' + c.kind | transloco }}</span> {{ describe(c) }}
                } @else {
                  <span class="muted">{{ 'finance.pay.notSet' | transloco }}</span>
                }
                @for (h of s.history; track h.id) {
                  <span class="history muted">
                    {{ 'finance.expenses.since' | transloco: { month: monthYear(h.from) } }}: {{ 'finance.pay.' + h.kind | transloco }} {{ describe(h) }}
                    <button mat-icon-button class="small-icon" (click)="remove(s, h)" [attr.aria-label]="'common.delete' | transloco">
                      <mat-icon>close</mat-icon>
                    </button>
                  </span>
                }
              </td>
              <td class="actions">
                <button mat-stroked-button (click)="edit(s)">{{ (s.current ? 'finance.pay.change' : 'finance.pay.set') | transloco }}</button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="3" class="empty">{{ 'finance.pay.noStaff' | transloco }}</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
  styles: `
    :host { display: block; }
    .intro { margin: var(--space-4) 0; }
    table { width: 100%; border-collapse: collapse; }
    th, td { padding: var(--space-2) var(--space-3); text-align: left; border-bottom: 1px solid var(--mat-sys-outline-variant); vertical-align: top; }
    th { font: var(--mat-sys-label-large); color: var(--mat-sys-on-surface-variant); }
    tbody tr:last-child td { border-bottom: 0; }
    .inactive td:first-child { color: var(--mat-sys-on-surface-variant); }
    .history { display: flex; align-items: center; gap: var(--space-1); font: var(--mat-sys-body-small); }
    .small-icon { --mdc-icon-button-state-layer-size: 28px; width: 28px; height: 28px; padding: 2px; }
    .small-icon mat-icon { font-size: 16px; width: 16px; height: 16px; }
    .actions { text-align: right; white-space: nowrap; }
    .empty { text-align: center; color: var(--mat-sys-on-surface-variant); padding: var(--space-5); }
  `,
})
export class CompensationsTab implements OnInit {
  private readonly api = inject(API_CLIENT);
  private readonly dialog = inject(MatDialog);
  private readonly notifier = inject(Notifier);
  private readonly transloco = inject(TranslocoService);
  private readonly lang = toSignal(this.transloco.langChanges$, { initialValue: this.transloco.getActiveLang() });

  /** yyyy-MM shown in the finance page. */
  readonly month = input.required<string>();
  /** The report must be reloaded. */
  readonly changed = output<void>();

  private readonly staff = signal<Schemas['StaffDto'][]>([]);
  private readonly compensations = signal<Compensation[]>([]);

  protected readonly rows = computed<StaffPay[]>(() => {
    const monthStart = `${this.month()}-01`;
    return this.staff()
      .map((s) => {
        const history = this.compensations()
          .filter((c) => c.staffMemberId === s.id)
          .sort((a, b) => b.from.localeCompare(a.from));
        return { id: s.id, displayName: s.displayName, isActive: s.isActive, history, current: history.find((c) => c.from <= monthStart) ?? null };
      })
      .filter((s) => s.isActive || s.history.length > 0);
  });

  ngOnInit(): void {
    void this.load();
  }

  protected describe(c: Compensation): string {
    const money = (v: number) => new Intl.NumberFormat(this.lang(), { style: 'currency', currency: 'EUR', maximumFractionDigits: 0 }).format(v);
    const perMonth = this.transloco.translate('finance.expenses.perMonth');
    switch (c.kind) {
      case 'Commission':
        return this.transloco.translate('finance.pay.keeps', { percent: c.percent });
      case 'ChairRent':
        return `${money(c.amount ?? 0)}${perMonth}`;
      default: {
        const bonus =
          c.bonus === 'Fixed' ? ` + ${money(c.bonusValue ?? 0)}${perMonth}` : c.bonus === 'Percent' ? ` + ${c.bonusValue}%` : '';
        return `${money(c.amount ?? 0)}${perMonth}${bonus}`;
      }
    }
  }

  protected monthYear = (iso: string) =>
    new Intl.DateTimeFormat(this.lang(), { month: 'short', year: 'numeric' }).format(new Date(`${iso}T12:00:00`));

  protected async edit(s: StaffPay): Promise<void> {
    const data: CompensationDialogData = { staff: s, current: s.current, month: this.month() };
    const saved = await firstValueFrom(this.dialog.open(CompensationDialog, { data, width: '520px', maxWidth: '95vw' }).afterClosed());
    if (saved) {
      await this.load();
      this.changed.emit();
    }
  }

  protected async remove(s: StaffPay, c: Compensation): Promise<void> {
    const text = this.transloco.translate('finance.pay.confirmDelete', { name: s.displayName, month: this.monthYear(c.from) });
    if (!(await confirmDelete(this.dialog, text))) return;
    const { error } = await this.api.DELETE('/api/finance/compensations/{id}', { params: { path: { id: c.id } } });
    if (error) this.notifier.error(error);
    await this.load();
    this.changed.emit();
  }

  private async load(): Promise<void> {
    const [staff, compensations] = await Promise.all([this.api.GET('/api/staff'), this.api.GET('/api/finance/compensations')]);
    this.staff.set(staff.data ?? []);
    this.compensations.set(compensations.data ?? []);
  }
}
