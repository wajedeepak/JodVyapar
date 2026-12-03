import { Component, DestroyRef, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';

import { SeoService } from './core/seo/seo.service';

/**
 * Root component. Layout belongs to the routes: PublicShell (landing page, browse and product pages for visitors),
 * AuthLayout (sign-in pages), PublicLayout (legal pages) and AppShell (every signed-in page). See app.routes.ts.
 * It also keeps the meta description in step with the route (SeoService).
 */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
  styleUrl: './app.scss',
})
export class App {
  constructor() {
    inject(SeoService).watchRoutes(inject(DestroyRef));
  }
}
