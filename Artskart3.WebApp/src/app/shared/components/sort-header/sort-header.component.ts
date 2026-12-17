import { Component, CUSTOM_ELEMENTS_SCHEMA, booleanAttribute, computed, input, model } from '@angular/core';
import { TableSort } from '@shared/helpers/table-sort/table-sort';

/** A table header that sorts the table by its column. */
@Component({
  // aria-sort only works on the <th> itself.
  // eslint-disable-next-line @angular-eslint/component-selector
  selector: 'th[appSortHeader]',
  template: `
    <button type="button" class="sort-button" [disabled]="disabled()" (click)="toggle()">
      <ng-content />
      <adb-icon class="sort-icon" [class.active]="isActive()" [attr.name]="icon()" size="sm" aria-hidden="true" />
    </button>
  `,
  styleUrl: './sort-header.component.css',
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  host: { '[attr.aria-sort]': 'ariaSort()' },
})
export class SortHeaderComponent<Column extends string> {
  readonly column = input.required<Column>({ alias: 'appSortHeader' });
  readonly sort = model.required<TableSort<Column>>();
  /** The direction of the first click, for numbers and dates that are read from the highest. */
  readonly descendingFirst = input(false, { transform: booleanAttribute });
  readonly disabled = input(false);

  protected readonly isActive = computed(() => this.sort().column === this.column());

  protected readonly ariaSort = computed(() => {
    if (!this.isActive()) return null;
    return this.sort().descending ? 'descending' : 'ascending';
  });

  protected readonly icon = computed(() => {
    if (!this.isActive()) return 'sort';
    return this.sort().descending ? 'arrow-downward' : 'arrow-upward';
  });

  protected toggle(): void {
    this.sort.set({ column: this.column(), descending: this.isActive() ? !this.sort().descending : this.descendingFirst() });
  }
}
