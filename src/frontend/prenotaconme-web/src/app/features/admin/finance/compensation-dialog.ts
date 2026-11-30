import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { TranslocoPipe } from '@jsverse/transloco';
import { API_CLIENT, Schemas } from '../../../core/api/api-client';
import { Notifier } from '../../../shared/api-errors';

type Compensation = Schemas['CompensationDto'];
type Kind = Compensation['kind'];
type Bonus = Compensation['bonus'];

export interface CompensationDialogData {
  staff: { id: string; displayName: string };
  /** The row in effect, used as the starting values. */
  current: Compensation | null;
  /** yyyy-MM: default first month. */
  month: string;
}

/**
 * F4-07: how a staff member is paid from a month on: commission (share they keep), chair rent (monthly rent, their
 * appointments leave the business's income) or employee (total monthly cost + optional bonus).
 */
@Component({
  selector: 'app-compensation-dialog',
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatButtonToggleModule, MatFormFieldModule, MatInputModule, MatSelectModule, TranslocoPipe],
  template: `
    <h2 mat-dialog-title>{{ 'finance.pay.titleFor' | transloco: { name: data.staff.displayName } }}</h2>
    <mat-dialog-content [formGroup]="form">
      <mat-button-toggle-group formControlName="kind" class="kind">
        @for (k of kinds; track k) {
          <mat-button-toggle [value]="k">{{ 'finance.pay.' + k | transloco }}</mat-button-toggle>
        }
      </mat-button-toggle-group>
      <p class="muted hint">{{ 'finance.pay.hint' + form.controls.kind.value | transloco }}</p>

      @switch (form.controls.kind.value) {
        @case ('Commission') {
          <mat-form-field appearance="outline">
            <mat-label>{{ 'finance.pay.percent' | transloco }}</mat-label>
            <input matInput type="number" min="1" max="100" step="1" formControlName="percent" />
            <span matTextSuffix>%</span>
            <mat-hint>{{ 'finance.pay.percentHint' | transloco }}</mat-hint>
          </mat-form-field>
        }
        @case ('ChairRent') {
          <mat-form-field appearance="outline">
            <mat-label>{{ 'finance.pay.rent' | transloco }}</mat-label>
            <input matInput type="number" min="0" step="1" formControlName="amount" />
            <span matTextSuffix>€{{ 'finance.expenses.perMonth' | transloco }}</span>
          </mat-form-field>
        }
        @case ('Employee') {
          <mat-form-field appearance="outline">
            <mat-label>{{ 'finance.pay.cost' | transloco }}</mat-label>
            <input matInput type="number" min="0" step="1" formControlName="amount" />
            <span matTextSuffix>€{{ 'finance.expenses.perMonth' | transloco }}</span>
            <mat-hint>{{ 'finance.pay.costHint' | transloco }}</mat-hint>
          </mat-form-field>
          <div class="row">
            <mat-form-field appearance="outline">
              <mat-label>{{ 'finance.pay.bonus' | transloco }}</mat-label>
              <mat-select formControlName="bonus">
                <mat-option value="None">{{ 'finance.pay.bonusNone' | transloco }}</mat-option>
                <mat-option value="Fixed">{{ 'finance.pay.bonusFixed' | transloco }}</mat-option>
                <mat-option value="Percent">{{ 'finance.pay.bonusPercent' | transloco }}</mat-option>
              </mat-select>
            </mat-form-field>
            @if (form.controls.bonus.value !== 'None') {
              <mat-form-field appearance="outline">
                <mat-label>{{ 'finance.pay.bonusValue' | transloco }}</mat-label>
                <input matInput type="number" min="0" step="1" formControlName="bonusValue" />
                <span matTextSuffix>{{ form.controls.bonus.value === 'Percent' ? '%' : '€' + ('finance.expenses.perMonth' | transloco) }}</span>
              </mat-form-field>
            }
          </div>
        }
      }

      <mat-form-field appearance="outline">
        <mat-label>{{ 'finance.pay.from' | transloco }}</mat-label>
        <input matInput type="month" formControlName="month" />
        <mat-hint>{{ 'finance.pay.fromHint' | transloco }}</mat-hint>
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
      <button mat-flat-button (click)="save()" [disabled]="!valid() || busy()">{{ 'common.save' | transloco }}</button>
    </mat-dialog-actions>
  `,
  styles: `
    mat-dialog-content { display: flex; flex-direction: column; gap: var(--space-2); }
    .kind { align-self: flex-start; flex-wrap: wrap; }
    .hint { margin: 0 0 var(--space-2); font: var(--mat-sys-body-small); }
    .row { display: flex; gap: var(--space-3); flex-wrap: wrap; }
    .row mat-form-field { flex: 1; min-width: 160px; }
  `,
})
export class CompensationDialog {
  private readonly api = inject(API_CLIENT);
  private readonly notifier = inject(Notifier);
  private readonly ref = inject(MatDialogRef<CompensationDialog, boolean>);
  protected readonly data = inject<CompensationDialogData>(MAT_DIALOG_DATA);
  protected readonly busy = signal(false);
  protected readonly kinds: Kind[] = ['Commission', 'ChairRent', 'Employee'];

  private readonly c = this.data.current;
  protected readonly form = new FormGroup({
    kind: new FormControl<Kind>(this.c?.kind ?? 'Commission', { nonNullable: true }),
    percent: new FormControl<number | null>(this.c?.percent ?? 50),
    amount: new FormControl<number | null>(this.c?.amount ?? null),
    bonus: new FormControl<Bonus>(this.c?.bonus ?? 'None', { nonNullable: true }),
    bonusValue: new FormControl<number | null>(this.c?.bonusValue ?? null),
    month: new FormControl(this.data.month, { nonNullable: true, validators: Validators.required }),
  });

  /** Same rules as the API (CompensationRules). */
  protected valid(): boolean {
    const v = this.form.getRawValue();
    const positive = (n: number | null) => n != null && n > 0;
    if (!v.month) return false;
    if (v.kind === 'Commission') return positive(v.percent) && v.percent! <= 100;
    if (!positive(v.amount)) return false;
    if (v.kind === 'Employee' && v.bonus !== 'None') return positive(v.bonusValue) && (v.bonus !== 'Percent' || v.bonusValue! <= 100);
    return true;
  }

  protected async save(): Promise<void> {
    const v = this.form.getRawValue();
    this.busy.set(true);
    const { error } = await this.api.PUT('/api/finance/compensations', {
      body: {
        staffMemberId: this.data.staff.id,
        from: `${v.month}-01`,
        kind: v.kind,
        percent: v.kind === 'Commission' ? Number(v.percent) : null,
        amount: v.kind === 'Commission' ? null : Number(v.amount),
        bonus: v.kind === 'Employee' ? v.bonus : 'None',
        bonusValue: v.kind === 'Employee' && v.bonus !== 'None' ? Number(v.bonusValue) : null,
      },
    });
    this.busy.set(false);
    if (error) {
      this.notifier.error(error);
      return;
    }
    this.notifier.saved();
    this.ref.close(true);
  }
}
