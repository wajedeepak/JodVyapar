import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { filter } from 'rxjs';

import { AdminCategory } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { errorMessage } from '../../core/forms/form-errors';
import { AlertBanner, Badge, PageHeader, Skeleton, confirm } from '../../shared/ui';
import { AdminActionRunner, adminErrorMessage } from './admin-actions';

/**
 * /admin/categories: the two-level tree including inactive categories, with product counts. Add (top level or
 * under a parent), rename, move up/down and activate/deactivate. There is no delete: deactivated categories leave
 * forms and filters, but existing products keep them. Validation messages come from the API.
 */
@Component({
  selector: 'app-admin-categories-page',
  imports: [NgTemplateOutlet, ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, AlertBanner, Badge, PageHeader, Skeleton],
  templateUrl: './categories-page.html',
  styleUrls: ['./admin-pages.scss', './categories-page.scss'],
  changeDetection: ChangeDetectionStrategy.Default,
})
export class AdminCategoriesPage {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject(MatDialog);
  private readonly actions = inject(AdminActionRunner);

  protected readonly status = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly tree = signal<AdminCategory[]>([]);
  protected readonly busy = signal(false);

  /** The row being renamed, or the parent getting a new subcategory ("root" for a new top-level category). */
  protected readonly editing = signal<string | null>(null);
  protected readonly adding = signal<string | null>(null);
  protected readonly nameControl = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100)] });
  protected readonly formError = signal<string | null>(null);

  constructor() {
    this.load();
  }

  protected load(): void {
    this.status.set('loading');
    this.admin.categories().subscribe({
      next: (tree) => {
        this.tree.set(tree);
        this.status.set('ready');
      },
      error: (err: unknown) => {
        this.loadError.set(errorMessage(err));
        this.status.set('error');
      },
    });
  }

  protected startAdd(parentId: string | null): void {
    this.editing.set(null);
    this.adding.set(parentId ?? 'root');
    this.nameControl.reset('');
    this.formError.set(null);
  }

  protected startRename(category: AdminCategory): void {
    this.adding.set(null);
    this.editing.set(category.id);
    this.nameControl.reset(category.name);
    this.formError.set(null);
  }

  protected cancel(): void {
    this.adding.set(null);
    this.editing.set(null);
    this.formError.set(null);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const name = this.nameControl.value.trim();
    if (!name) {
      this.formError.set('Please enter a name.');
      return;
    }
    const adding = this.adding();
    const editing = this.editing();
    const request = editing
      ? this.admin.renameCategory(editing, name)
      : this.admin.createCategory(name, adding === 'root' ? null : adding);
    this.busy.set(true);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.cancel();
        this.reloadTree();
      },
      error: (err: unknown) => {
        this.busy.set(false);
        this.formError.set(adminErrorMessage(err));
      },
    });
  }

  protected toggleActive(category: AdminCategory): void {
    const deactivate = category.isActive;
    const run = () => {
      this.busy.set(true);
      this.actions.run(
        this.admin.setCategoryActive(category.id, !deactivate),
        deactivate ? `${category.name} deactivated.` : `${category.name} activated.`,
        () => this.reloadTree(),
        () => this.busy.set(false),
      );
    };
    if (!deactivate) {
      run();
      return;
    }
    confirm(this.dialog, {
      title: `Deactivate ${category.name}?`,
      message: `It disappears from product forms, the category list and search filters${category.children.length ? ', with its subcategories' : ''}. The ${category.productCount} product(s) already in it keep it. You can activate it again.`,
      confirmLabel: 'Deactivate',
    })
      .pipe(filter(Boolean))
      .subscribe(run);
  }

  protected move(siblings: AdminCategory[], index: number, step: -1 | 1, parentId: string | null): void {
    const target = index + step;
    if (target < 0 || target >= siblings.length) {
      return;
    }
    const ids = siblings.map((c) => c.id);
    [ids[index], ids[target]] = [ids[target], ids[index]];
    this.busy.set(true);
    this.actions.run(this.admin.reorderCategories(parentId, ids), 'Order saved.', (tree) => this.tree.set(tree), () => this.busy.set(false));
  }

  private reloadTree(): void {
    this.admin.categories().subscribe({ next: (tree) => this.tree.set(tree), error: () => this.load() });
  }
}
