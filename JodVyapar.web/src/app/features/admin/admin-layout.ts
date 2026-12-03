import { ChangeDetectionStrategy, Component } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

interface AdminSection {
  label: string;
  icon: string;
  link: string;
}

export const ADMIN_SECTIONS: readonly AdminSection[] = [
  { label: 'Overview', icon: 'insights', link: '/admin/overview' },
  { label: 'Users', icon: 'group', link: '/admin/users' },
  { label: 'Products', icon: 'inventory_2', link: '/admin/products' },
  { label: 'Deals', icon: 'handshake', link: '/admin/deals' },
  { label: 'Verifications', icon: 'verified_user', link: '/admin/verifications' },
  { label: 'Reports', icon: 'flag', link: '/admin/reports' },
  { label: 'Categories', icon: 'category', link: '/admin/categories' },
  { label: 'Audit log', icon: 'history', link: '/admin/audit-log' },
];

/** The admin area: a side menu from md, scrollable tabs on phones, and the section page beside or below it. */
@Component({
  selector: 'app-admin-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, MatIcon],
  template: `
    <div class="layout">
      <nav class="sections" aria-label="Admin sections">
        <p class="heading">Admin</p>
        <ul>
          @for (section of sections; track section.link) {
            <li>
              <a [routerLink]="section.link" routerLinkActive="active" ariaCurrentWhenActive="page">
                <mat-icon aria-hidden="true">{{ section.icon }}</mat-icon>
                <span>{{ section.label }}</span>
              </a>
            </li>
          }
        </ul>
      </nav>
      <div class="content">
        <router-outlet />
      </div>
    </div>
  `,
  styles: `
    @use 'breakpoints' as bp;

    .layout {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);

      @include bp.up(md) {
        flex-direction: row;
        align-items: flex-start;
        gap: var(--jv-space-6);
      }
    }
    .sections {
      min-width: 0;

      @include bp.up(md) {
        position: sticky;
        top: calc(var(--jv-top-bar-height) + var(--jv-space-4));
        flex: none;
        width: calc(var(--jv-space-16) * 3);
      }
    }
    .heading {
      display: none;
      margin-bottom: var(--jv-space-2);
      padding: 0 var(--jv-space-3);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-semibold);
      text-transform: uppercase;

      @include bp.up(md) {
        display: block;
      }
    }
    ul {
      display: flex;
      gap: var(--jv-space-1);
      margin: 0;
      padding: 0 0 var(--jv-space-1);
      overflow-x: auto;
      list-style: none;
      scrollbar-width: thin;

      @include bp.up(md) {
        flex-direction: column;
        overflow: visible;
      }
    }
    a {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      min-height: var(--jv-control-height-sm);
      padding: var(--jv-space-2) var(--jv-space-3);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-surface);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-medium);
      text-decoration: none;
      white-space: nowrap;

      @include bp.up(md) {
        border-color: transparent;
        border-radius: var(--jv-radius-md);
        background: transparent;
      }

      &:hover {
        color: var(--jv-color-primary);
      }

      &.active {
        border-color: var(--jv-color-primary-border);
        background: var(--jv-color-primary-soft);
        color: var(--jv-color-primary);
      }

      mat-icon {
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .content {
      flex: 1;
      min-width: 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminLayout {
  protected readonly sections = ADMIN_SECTIONS;
}
