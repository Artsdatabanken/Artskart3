import { Resource, signal } from '@angular/core';
import { TableSort, idsInNameOrder, keepWhileSorting, sortRows } from './table-sort';

describe('sortRows', () => {
  interface Row {
    name: string | null;
    count?: number;
  }
  const rows: Row[] = [
    { name: 'øre', count: 10 },
    { name: null, count: 9 },
    { name: 'ål', count: 100 },
    { name: 'ask' },
    { name: '', count: 9 },
  ];
  const sorted = (column: keyof Row, descending: boolean) =>
    sortRows(rows, { column, descending }, (row, key) => row[key], 'nb-NO').map((row) => rows.indexOf(row));

  it('sorts text in Norwegian order with blank values last in both directions', () => {
    expect(sorted('name', false)).toEqual([3, 0, 2, 1, 4]);
    expect(sorted('name', true)).toEqual([2, 0, 3, 1, 4]);
  });

  it('sorts numbers by value and keeps the order of equal rows', () => {
    expect(sorted('count', false)).toEqual([1, 4, 0, 2, 3]);
    expect(sorted('count', true)).toEqual([2, 0, 1, 4, 3]);
  });
});

describe('idsInNameOrder', () => {
  it('lists the ids in the order of their names', () => {
    const names = new Map([
      [1, 'Ørret'],
      [2, 'Alge'],
      [3, 'Måke'],
    ]);

    expect(idsInNameOrder(names, 'nb-NO')).toEqual([2, 3, 1]);
  });
});

describe('keepWhileSorting', () => {
  const byDate: TableSort = { column: 'date', descending: true };
  const byName: TableSort = { column: 'name', descending: false };

  function setUp() {
    const rows = signal<string | undefined>('by date');
    const loading = signal(false);
    const sort = signal(byDate);
    const filter = signal('birds');
    const resource = { value: rows, hasValue: () => rows() !== undefined, isLoading: loading } as unknown as Resource<string | undefined>;
    const kept = keepWhileSorting(resource, sort, filter);
    // Read after each change, as the template does.
    const shown = () => [kept.value(), kept.isSorting()];

    return {
      shown,
      ask(next: { sort?: TableSort; filter?: string }) {
        if (next.sort) sort.set(next.sort);
        if (next.filter) filter.set(next.filter);
        rows.set(undefined);
        loading.set(true);
        return shown();
      },
      respond(value: string | undefined) {
        rows.set(value);
        loading.set(false);
        return shown();
      },
    };
  }

  it('shows the previous rows until the new order has loaded', () => {
    const { shown, ask, respond } = setUp();
    expect(shown()).toEqual(['by date', false]);

    expect(ask({ sort: byName })).toEqual(['by date', true]);
    expect(respond('by name')).toEqual(['by name', false]);
  });

  it('keeps the rows when the order is changed back before the new one has loaded', () => {
    const { shown, ask, respond } = setUp();
    shown();

    ask({ sort: byName });

    expect(ask({ sort: byDate })).toEqual(['by date', true]);
    expect(respond('by date again')).toEqual(['by date again', false]);
  });

  it('drops the rows when the filter changes, also while sorting', () => {
    const { shown, ask } = setUp();
    shown();

    ask({ sort: byName });

    expect(ask({ filter: 'plants' })).toEqual([undefined, false]);
  });

  it('drops the rows when the same request loads again', () => {
    const { shown, ask, respond } = setUp();
    shown();
    expect(ask({})).toEqual([undefined, false]);

    respond('by date');
    ask({ sort: byName });
    respond('by name');
    expect(ask({})).toEqual([undefined, false]);
  });

  it('shows nothing when the new order fails to load', () => {
    const { shown, ask, respond } = setUp();
    shown();

    ask({ sort: byName });

    expect(respond(undefined)).toEqual([undefined, false]);
  });
});
