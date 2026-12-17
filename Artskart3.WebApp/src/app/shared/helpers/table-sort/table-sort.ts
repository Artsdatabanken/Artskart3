import { Resource, Signal, computed, linkedSignal } from '@angular/core';

export interface TableSort<Column extends string = string> {
  column: Column;
  descending: boolean;
}

type SortValue = string | number | null | undefined;

/** A sorted copy of the rows. Blank values come last in both directions, as in the API. */
export function sortRows<Row, Column extends string>(
  rows: readonly Row[],
  sort: TableSort<Column>,
  valueOf: (row: Row, column: Column) => SortValue,
  locale: string,
): Row[] {
  const collator = new Intl.Collator(locale);
  const direction = sort.descending ? -1 : 1;
  const isBlank = (value: SortValue) => value == null || value === '' || Number.isNaN(value);

  return rows
    .map((row) => ({ row, value: valueOf(row, sort.column) }))
    .sort(({ value: a }, { value: b }) => {
      if (isBlank(a) || isBlank(b)) return Number(isBlank(a)) - Number(isBlank(b));
      return direction * (typeof a === 'number' && typeof b === 'number' ? a - b : collator.compare(String(a), String(b)));
    })
    .map(({ row }) => row);
}

/** The order the API sorts by when the names it needs only exist in the language files. */
export function idsInNameOrder(names: ReadonlyMap<number, string>, locale: string): number[] {
  const collator = new Intl.Collator(locale);
  return [...names].sort(([, a], [, b]) => collator.compare(a, b)).map(([id]) => id);
}

/**
 * The value of a resource, or the previous one while only the sort order has changed. The table
 * then stays in place, with keyboard focus still on the header that was clicked.
 */
export function keepWhileSorting<T>(
  resource: Resource<T | undefined>,
  sort: () => TableSort,
  unsortedRequest: () => unknown,
): { value: Signal<T | undefined>; isSorting: Signal<boolean> } {
  interface Loaded {
    value: T;
    sort: string;
    request: string;
    sorting: boolean;
  }

  const current = computed(() => (resource.hasValue() ? resource.value() : undefined));
  const loaded = linkedSignal<{ value: T | undefined; sort: string; request: string }, Loaded | undefined>({
    source: () => ({ value: current(), sort: JSON.stringify(sort()), request: JSON.stringify(unsortedRequest()) }),
    computation: ({ value, ...asked }, previous) => {
      if (value !== undefined) return { value, ...asked, sorting: false };
      const last = previous?.value;
      if (last?.request !== asked.request) return undefined;
      // The order can be changed back while the new one loads.
      return last.sorting || last.sort !== asked.sort ? { ...last, sorting: true } : undefined;
    },
  });

  const isSorting = computed(() => loaded() !== undefined && resource.isLoading());
  const value = computed(() => {
    // Read on every change: a linkedSignal only remembers the values it was read with.
    const last = loaded();
    return current() ?? (resource.isLoading() ? last?.value : undefined);
  });
  return { value, isSorting };
}
