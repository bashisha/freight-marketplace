import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { TypeRow } from '../../core/api.types';

type Kind = 'truck' | 'cargo';

/** Truck and cargo types. Retiring hides a type from new loads and trucks; existing ones keep it. */
@Component({
  selector: 'adm-types',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <p><a routerLink="/settings">← Settings</a></p>
    <h1>Truck and cargo types</h1>
    <p class="muted">Retiring a type hides it when posting new loads and adding trucks. Loads and trucks that already use it are unchanged.</p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    <div class="cols">
      @for (k of kinds; track k.kind) {
        <section>
          <h3>{{ k.title }}</h3>
          <table [class]="'dense active-' + k.css">
            <tbody>
              @for (t of active(k.kind); track t.id) {
                <tr [class]="k.kind + '-type'"><td>{{ t.name }}</td><td class="muted">{{ t.code }}</td>
                  <td><button mat-button type="button" (click)="rename(k.kind, t)">Rename</button>
                      <button mat-button type="button" (click)="retire(k.kind, t, true)">Retire</button></td></tr>
              }
            </tbody>
          </table>
          <h4>Retired</h4>
          <table [class]="'dense retired-' + k.css">
            <tbody>
              @for (t of retired(k.kind); track t.id) {
                <tr [class]="k.kind + '-type'"><td>{{ t.name }}</td><td class="muted">{{ t.code }}</td>
                  <td><button mat-button type="button" (click)="retire(k.kind, t, false)">Bring back</button></td></tr>
              } @empty { <tr><td class="muted">None.</td></tr> }
            </tbody>
          </table>
          <div class="add">
            <input [name]="k.kind + 'Code'" placeholder="code, e.g. tipper" (input)="code[k.kind].set($any($event.target).value)" />
            <input [name]="k.kind + 'Name'" placeholder="Name shown to users" (input)="name[k.kind].set($any($event.target).value)" />
            <button mat-stroked-button type="button" (click)="add(k.kind)">Add</button>
          </div>
        </section>
      }
    </div>
  `,
  styles: `
    .cols { display: grid; grid-template-columns: 1fr 1fr; gap: 32px; }
    table { border-collapse: collapse; width: 100%; }
    td { padding: 4px 8px; border-bottom: 1px solid #eee; }
    .add { display: flex; gap: 8px; margin-top: 12px; }
    .add input { padding: 6px 8px; font: inherit; }
  `,
})
export class TypesPage {
  private readonly api = inject(ApiService);
  private readonly snack = inject(MatSnackBar);
  readonly kinds = [{ kind: 'truck' as Kind, title: 'Truck types', css: 'trucks' }, { kind: 'cargo' as Kind, title: 'Cargo types', css: 'cargo' }];
  private readonly rows = { truck: signal<TypeRow[]>([]), cargo: signal<TypeRow[]>([]) };
  readonly code = { truck: signal(''), cargo: signal('') };
  readonly name = { truck: signal(''), cargo: signal('') };
  readonly error = signal<string | null>(null);
  private readonly activeTruck = computed(() => this.rows.truck().filter((t) => !t.isRetired));
  private readonly activeCargo = computed(() => this.rows.cargo().filter((t) => !t.isRetired));

  constructor() {
    void this.load('truck');
    void this.load('cargo');
  }

  active(kind: Kind): TypeRow[] {
    return kind === 'truck' ? this.activeTruck() : this.activeCargo();
  }

  retired(kind: Kind): TypeRow[] {
    return this.rows[kind]().filter((t) => t.isRetired);
  }

  async retire(kind: Kind, t: TypeRow, isRetired: boolean): Promise<void> {
    await this.run(kind, firstValueFrom(this.api.updateType(kind, t.id, { isRetired }), { defaultValue: undefined }), isRetired ? `${t.name} retired` : `${t.name} is back`);
  }

  async rename(kind: Kind, t: TypeRow): Promise<void> {
    const name = window.prompt(`New name for ${t.name}`, t.name)?.trim();
    if (name && name !== t.name) await this.run(kind, firstValueFrom(this.api.updateType(kind, t.id, { name }), { defaultValue: undefined }), 'Renamed');
  }

  async add(kind: Kind): Promise<void> {
    const code = this.code[kind]().trim().toLowerCase();
    const name = this.name[kind]().trim();
    if (!code || !name) return this.error.set('Enter a code and a name.');
    await this.run(kind, firstValueFrom(this.api.addType(kind, code, name)), `${name} added`);
  }

  private async run(kind: Kind, work: Promise<unknown>, done: string): Promise<void> {
    this.error.set(null);
    try {
      await work;
      this.snack.open(done, undefined, { duration: 2000 });
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
    await this.load(kind);
  }

  private async load(kind: Kind): Promise<void> {
    try {
      this.rows[kind].set(await firstValueFrom(kind === 'truck' ? this.api.truckTypes() : this.api.cargoTypes()));
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
