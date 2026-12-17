import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TableSort } from '../../helpers/table-sort/table-sort';
import { SortHeaderComponent } from './sort-header.component';

@Component({
  imports: [SortHeaderComponent],
  template: `
    <table>
      <thead>
        <tr>
          <th appSortHeader="name" [(sort)]="sort">Navn</th>
          <th appSortHeader="count" descendingFirst [(sort)]="sort" [disabled]="disabled()">Antall</th>
        </tr>
      </thead>
    </table>
  `,
})
class HostComponent {
  readonly sort = signal<TableSort<'name' | 'count'>>({ column: 'name', descending: false });
  readonly disabled = signal(false);
}

describe('SortHeaderComponent', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(() => {
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  const headers = (): HTMLTableCellElement[] => Array.from(fixture.nativeElement.querySelectorAll('th'));
  const ariaSort = () => headers().map((th) => th.getAttribute('aria-sort'));
  const icons = () => headers().map((th) => th.querySelector('adb-icon')?.getAttribute('name'));

  function click(index: number): void {
    headers()[index].querySelector('button')!.click();
    fixture.detectChanges();
  }

  it('marks only the sorted column', () => {
    expect(ariaSort()).toEqual(['ascending', null]);
    expect(icons()).toEqual(['arrow-upward', 'sort']);
  });

  it('turns the direction when the sorted column is clicked', () => {
    click(0);

    expect(fixture.componentInstance.sort()).toEqual({ column: 'name', descending: true });
    expect(ariaSort()).toEqual(['descending', null]);
  });

  it('starts another column in its own first direction', () => {
    click(1);
    expect(fixture.componentInstance.sort()).toEqual({ column: 'count', descending: true });

    click(0);
    expect(fixture.componentInstance.sort()).toEqual({ column: 'name', descending: false });
  });

  it('does nothing when disabled', () => {
    fixture.componentInstance.disabled.set(true);
    fixture.detectChanges();
    click(1);

    expect(fixture.componentInstance.sort().column).toBe('name');
  });
});
