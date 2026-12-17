import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  CUSTOM_ELEMENTS_SCHEMA,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  output,
  signal,
  untracked,
} from '@angular/core';
import { LoggingService } from '@shared/logging.service';
import { Tree, TreeItem, TreeItemGroup } from '@angular/aria/tree';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { MeterUnitPipe } from '@shared/pipes/meter-unit.pipe';
import { FormatNumberPipe } from '@shared/pipes/format-number.pipe';
import { ObservationTreeNode, SpeciesQuery } from '../observation-list.component/observation-list.model';
import { RegistrationMarkerComponent } from '../registration-marker/registration-marker.component';
import { RiskCategoryBadgeComponent } from '../risk-category-badge/risk-category-badge.component';
import { TooltipComponent } from '../tooltip/tooltip.component';

@Component({
  imports: [
    Tree,
    TreeItem,
    TreeItemGroup,
    NgTemplateOutlet,
    TranslateModule,
    RegistrationMarkerComponent,
    RiskCategoryBadgeComponent,
    TooltipComponent,
    MeterUnitPipe,
    FormatNumberPipe,
  ],
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  selector: 'app-observation-tree',
  styleUrl: './observation-tree.component.css',
  templateUrl: './observation-tree.component.html',
})
export class ObservationTreeComponent {
  readonly nodes = input<readonly ObservationTreeNode[]>([]);
  readonly resetKey = input('');
  readonly openFirstSection = input(false);
  readonly expandedNodeIds = linkedSignal({
    source: this.resetKey,
    // Untracked so only resetKey resets expansions, not rebuilt nodes (e.g. after a language change).
    computation: () =>
      untracked(
        () =>
          new Set<string>(
            this.openFirstSection() ? this.nodes().flatMap((group) => group.children.slice(0, 1).map((section) => section.id)) : [],
          ),
      ),
  });
  readonly observationActivated = output<number>();
  readonly pageRequested = output<{ query: SpeciesQuery; page: number }>();
  protected readonly translate = inject(TranslateService);
  private readonly logger = inject(LoggingService);
  private readonly document = inject(DOCUMENT);
  /** Where the first observation of a page asked for with "show more" will be, and the row that asked. */
  private readonly pendingFocus = signal<{ speciesId: string; index: number; row: Element | null } | null>(null);
  /** The species whose page is announced while it loads or after it fails. */
  private readonly announcedSpeciesId = signal<string | null>(null);
  readonly pageStatus = computed(() => {
    const speciesId = this.announcedSpeciesId();
    const more = speciesId ? findNode(this.nodes(), speciesId)?.children.at(-1) : undefined;
    return more?.kind === 'more' && more.pageState !== 'idle' ? more.label : '';
  });

  activateLeaf(node: ObservationTreeNode): void {
    if (node.kind === 'more') this.requestMore(node);
    else this.openObservation(node);
  }

  private openObservation(node: ObservationTreeNode): void {
    if (node.kind !== 'observation') return;
    if (node.observationId == null || node.observationId <= 0) {
      this.logger.error('Observation leaf has no valid ID', 'ObservationTree', node.id);
      return;
    }
    this.observationActivated.emit(node.observationId);
  }

  private requestMore(node: ObservationTreeNode): void {
    if (!node.query || node.page === undefined || node.pageState === 'loading') return;
    const speciesId = node.id.slice(0, -'/more'.length);
    const index = (findNode(this.nodes(), speciesId)?.children.length ?? 1) - 1;
    this.pendingFocus.set({ speciesId, index, row: this.document.activeElement });
    this.announcedSpeciesId.set(speciesId);
    this.pageRequested.emit({ query: node.query, page: node.page });
  }

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const document = this.document;
    const injector = inject(Injector);
    effect(() => {
      this.resetKey();
      if (host.contains(document.activeElement)) {
        afterNextRender(() => host.querySelector<HTMLElement>('[role="treeitem"]')?.focus(), { injector });
      }
    });
    effect(() => {
      const pending = this.pendingFocus();
      if (!pending) return;
      const row = findNode(this.nodes(), pending.speciesId)?.children[pending.index];
      if (row?.kind === 'more' && row.pageState === 'loading') return;
      this.pendingFocus.set(null);
      if (row?.kind !== 'observation') return;
      afterNextRender(
        () => {
          // Only from the row that asked, or from nowhere once the last page removed that row.
          const active = document.activeElement;
          if (active && active !== document.body && active !== pending.row) return;
          host.querySelector<HTMLElement>(`[data-observation-id="${row.observationId}"]`)?.focus();
        },
        { injector },
      );
    });
  }

  onExpandedChange(node: ObservationTreeNode, item: TreeItem<string>, expanded: boolean): void {
    if (node.kind === 'group') {
      if (!expanded) item.expanded.set(true);
      return;
    }
    const [first] = node.children;
    if (expanded && node.query && first?.kind === 'more' && first.page === 0 && first.pageState !== 'loading') {
      this.announcedSpeciesId.set(node.id);
      this.pageRequested.emit({ query: node.query, page: 0 });
    }
    this.expandedNodeIds.update((ids) => {
      const next = new Set(ids);
      if (expanded) {
        next.add(node.id);
      } else {
        const collapse = (branch: ObservationTreeNode) => {
          next.delete(branch.id);
          branch.children.forEach(collapse);
        };
        collapse(node);
      }
      return next;
    });
  }

  activate(event: KeyboardEvent, node: ObservationTreeNode, item: TreeItem<string>): void {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    event.preventDefault();
    event.stopPropagation();
    if (node.kind === 'status' || node.kind === 'species') item.expanded.update((value) => !value);
    else this.activateLeaf(node);
  }
}

function findNode(nodes: readonly ObservationTreeNode[], id: string): ObservationTreeNode | undefined {
  for (const node of nodes) {
    if (node.id === id) return node;
    if (id.startsWith(`${node.id}/`)) return findNode(node.children, id);
  }
  return undefined;
}
