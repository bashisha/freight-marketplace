import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiService } from '../core/api.service';
import { poll } from '../core/poll';
import { SessionService } from '../core/session.service';

interface NavItem { path: string; label: string; adminOnly: boolean; count?: () => number }

/** The frame around every staff screen: who is signed in, the areas they may use, and what is waiting. */
@Component({
  selector: 'adm-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatToolbarModule, MatSidenavModule, MatListModule, MatButtonModule, MatIconModule, MatBadgeModule],
  template: `
    <mat-toolbar color="primary" class="top">
      <span class="brand">Freight staff</span>
      <span class="spacer"></span>
      @if (session.me(); as me) {
        <span class="who">{{ me.name }} · {{ me.role }}</span>
      }
      <a mat-button routerLink="/account">Account</a>
      <button mat-button type="button" (click)="signOut()">Sign out</button>
    </mat-toolbar>
    <mat-sidenav-container class="body">
      <mat-sidenav mode="side" opened class="side">
        <nav>
          <mat-nav-list>
            @for (item of items(); track item.path) {
              <a mat-list-item [routerLink]="item.path" routerLinkActive="active">
                {{ item.label }}
                @if (item.count && item.count() > 0) { <span class="count">{{ item.count() }}</span> }
              </a>
            }
          </mat-nav-list>
        </nav>
      </mat-sidenav>
      <mat-sidenav-content class="content"><router-outlet /></mat-sidenav-content>
    </mat-sidenav-container>
  `,
  styles: `
    :host { display: flex; flex-direction: column; height: 100vh; }
    .top { flex: 0 0 auto; }
    .spacer { flex: 1; }
    .who { margin-right: 12px; font-size: 14px; }
    .body { flex: 1; }
    .side { width: 220px; }
    .content { padding: 16px 24px; }
    .count { margin-left: 8px; background: #b3261e; color: #fff; border-radius: 10px; padding: 0 7px; font-size: 12px; }
    .active { font-weight: 600; }
  `,
})
export class ShellComponent {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  readonly queueCount = signal(0);
  readonly disputeCount = signal(0);

  private readonly all: NavItem[] = [
    { path: '/queue', label: 'Queue', adminOnly: false, count: () => this.queueCount() },
    { path: '/disputes', label: 'Disputes', adminOnly: false, count: () => this.disputeCount() },
    { path: '/loads', label: 'Loads', adminOnly: false },
    { path: '/people', label: 'Users & carriers', adminOnly: false },
    { path: '/money', label: 'Money', adminOnly: true },
    { path: '/audit', label: 'Audit', adminOnly: true },
    { path: '/settings', label: 'Settings', adminOnly: true },
    { path: '/staff', label: 'Staff', adminOnly: true },
  ];
  readonly items = computed(() => this.all.filter((i) => !i.adminOnly || this.session.isAdmin()));

  constructor() {
    poll(() => void this.refreshCounts(), inject(DestroyRef));
  }

  private async refreshCounts(): Promise<void> {
    const [queue, disputes] = await Promise.allSettled([
      firstValueFrom(this.api.verificationQueue()),
      firstValueFrom(this.api.disputes('Open', { page: 1, pageSize: 1 })),
    ]);
    if (queue.status === 'fulfilled') this.queueCount.set(queue.value.documentsTotal + queue.value.payoutAccountsTotal);
    if (disputes.status === 'fulfilled') this.disputeCount.set(disputes.value.total);
  }

  signOut(): void {
    void this.session.signOut('user');
  }
}
