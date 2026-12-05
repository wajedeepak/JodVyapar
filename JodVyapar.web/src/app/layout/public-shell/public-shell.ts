import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { ActivatedRoute, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

import { LogoMark } from '../../shared/ui/logo-mark/logo-mark';

/** The support inbox (also App:SupportEmail on the API, shown in the "account suspended" message). */
export const CONTACT_EMAIL = 'support@jodvyapar.com';

/**
 * The layout for signed-out visitors: the landing page "/", /browse and /products/:id. A simple top bar (logo,
 * Browse, Sign in, Get started) and the footer (Privacy Policy, Terms, contact). Signed-in users get the app shell
 * on the same URLs instead (see app.routes.ts). Pages get the app shell's width and margins, except a route with
 * `data: { fullWidth: true }` (the landing page, whose hero runs edge to edge and which sets its own margins).
 */
@Component({
  selector: 'app-public-shell',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, MatButtonModule, MatIcon, LogoMark],
  template: `
    <a class="skip-link" href="#main">Skip to main content</a>
    <header class="bar">
      <nav class="bar-inner" [class.full-width]="fullWidth()" aria-label="Main">
        <a routerLink="/" class="brand" aria-label="JodVyapar home"><app-logo-mark size="sm" /></a>
        <div class="links">
          <a mat-button routerLink="/browse" routerLinkActive="is-active" ariaCurrentWhenActive="page" class="browse">
            <mat-icon aria-hidden="true">storefront</mat-icon><span class="browse-label">Browse</span>
          </a>
          <a mat-button routerLink="/auth/login">Sign in</a>
          <a mat-flat-button routerLink="/auth/register" class="get-started">Get started</a>
        </div>
      </nav>
    </header>

    <main id="main" class="content" [class.full-width]="fullWidth()" tabindex="-1">
      <router-outlet (activate)="activated()" />
    </main>

    <footer class="footer">
      <div class="footer-inner">
        <div class="footer-brand">
          <app-logo-mark size="sm" variant="inverse" />
          <p>A B2B marketplace for India. Contact details are shared only after both sides agree a deal.</p>
        </div>
        <nav aria-label="Footer">
          <ul class="footer-links">
            <li><a routerLink="/browse">Browse products</a></li>
            <li><a routerLink="/legal/privacy">Privacy Policy</a></li>
            <li><a routerLink="/legal/terms">Terms of Use</a></li>
            <li><a [href]="'mailto:' + contactEmail">{{ contactEmail }}</a></li>
          </ul>
        </nav>
        <p class="copyright">© {{ year }} JodVyapar</p>
      </div>
    </footer>
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      display: flex;
      flex-direction: column;
      min-height: 100vh;
      min-height: 100dvh;
      background: var(--jv-color-surface);
    }
    .skip-link {
      position: absolute;
      top: var(--jv-space-2);
      left: var(--jv-space-2);
      z-index: 10;
      padding: var(--jv-space-2) var(--jv-space-3);
      border-radius: var(--jv-radius-md);
      background: var(--jv-color-surface);
      transform: translateY(-200%);

      &:focus {
        transform: none;
      }
    }
    .bar {
      position: sticky;
      top: 0;
      z-index: 5;
      border-bottom: var(--jv-border-width) solid var(--jv-color-border);
      background: var(--jv-color-surface);
    }
    .bar-inner {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
      // Lines up with the page below: the app pages' width, or the landing page's.
      max-width: var(--jv-content-width);
      height: var(--jv-top-bar-height);
      margin: 0 auto;
      padding: 0 var(--jv-space-3);

      @include bp.up(sm) {
        padding: 0 var(--jv-space-6);
      }

      &.full-width {
        max-width: var(--jv-landing-width);
      }
    }
    .brand {
      display: inline-flex;
      flex: none;
      border-radius: var(--jv-radius-md);

      &:hover {
        text-decoration: none;
      }
    }
    .links {
      display: flex;
      align-items: center;
      gap: var(--jv-space-1);

      @include bp.up(sm) {
        gap: var(--jv-space-2);
      }
    }
    // Phones: Browse is an icon (its name stays for screen readers); from sm the label shows.
    .browse-label {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
      white-space: nowrap;

      @include bp.up(sm) {
        position: static;
        width: auto;
        height: auto;
        overflow: visible;
        clip-path: none;
      }
    }
    .browse mat-icon {
      margin: 0;

      @include bp.up(sm) {
        margin-right: var(--jv-space-2);
      }
    }
    .is-active {
      color: var(--jv-color-primary);
    }
    // The same width and margins as the app shell's pages.
    .content {
      flex: 1;
      width: 100%;
      max-width: var(--jv-content-width);
      margin: 0 auto;
      padding: var(--jv-space-4) var(--jv-space-4) var(--jv-space-10);

      &:focus {
        outline: none;
      }

      @include bp.up(sm) {
        padding-left: var(--jv-space-6);
        padding-right: var(--jv-space-6);
      }

      @include bp.up(nav) {
        padding: var(--jv-space-8) var(--jv-space-6) var(--jv-space-12);
      }

      &.full-width {
        max-width: none;
        padding: 0;
      }
    }
    .footer {
      background: var(--jv-gradient-brand);
      color: var(--jv-color-text-inverse);
    }
    .footer-inner {
      display: grid;
      gap: var(--jv-space-6);
      max-width: var(--jv-landing-width);
      margin: 0 auto;
      padding: var(--jv-space-10) var(--jv-space-4) var(--jv-space-8);

      @include bp.up(sm) {
        grid-template-columns: 2fr 1fr;
        padding: var(--jv-space-12) var(--jv-space-6) var(--jv-space-8);
      }
    }
    .footer-brand p {
      max-width: var(--jv-prose-width);
      margin: var(--jv-space-3) 0 0;
      color: var(--jv-color-on-brand-muted);
    }
    .footer-links {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
      margin: 0;
      padding: 0;
      list-style: none;

      a {
        color: var(--jv-color-text-inverse);
      }
    }
    .copyright {
      margin: 0;
      padding-top: var(--jv-space-4);
      border-top: var(--jv-border-width) solid var(--jv-color-on-brand-border);
      color: var(--jv-color-on-brand-muted);
      font-size: var(--jv-font-size-sm);

      @include bp.up(sm) {
        grid-column: 1 / -1;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PublicShell {
  private readonly route = inject(ActivatedRoute);

  /** The active page asked for the whole width (route data `fullWidth`). */
  protected readonly fullWidth = signal(false);

  protected activated(): void {
    this.fullWidth.set(this.route.firstChild?.snapshot.data['fullWidth'] === true);
  }

  protected readonly contactEmail = CONTACT_EMAIL;
  protected readonly year = new Date().getFullYear();
}
