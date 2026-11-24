import { ALIEN_SPECIES_CATEGORY_ORDER, CATEGORY_ORDER, RED_LIST_CATEGORY_ORDER } from '@shared/constants/category-order.const';
import { RegistrationStatus, registrationStatusFromId } from '@shared/helpers/registration-status/registration-status';
import { localeFromLanguage } from '@shared/helpers/locale/locale';
import { ObservationSearchFilter, ObservationSummaryItemDto, ObservationSummaryRowDto } from '@shared/types/api.types';
import { formatCollectors } from '@shared/helpers/collector/format-collectors';

export const OBSERVATION_GROUPINGS = ['taxonGroup', 'location', 'redList', 'alienSpecies'] as const;
export type ObservationGrouping = (typeof OBSERVATION_GROUPINGS)[number];
export type ObservationRequestState = 'loading' | 'ready' | 'error';

export interface ObservationSelection {
  readonly key: number;
  readonly locationIds: readonly number[];
  readonly kind: 'point' | 'polygon' | 'selection';
  readonly geometryLabel: string;
  readonly filter: ObservationSearchFilter;
}

export interface CategoryBadge {
  readonly code: string;
  readonly label: string;
}

/** Which observations a species node holds, as the paged observations endpoint takes it. */
export interface SpeciesQuery {
  readonly locationIds: readonly number[];
  readonly taxonId: number;
  readonly registrationStatusId: number;
  readonly taxonGroupId?: number;
  readonly categoryIds?: readonly (number | null)[];
}

export type PageState = 'idle' | 'loading' | 'error';

export interface SpeciesObservations {
  readonly items: readonly ObservationSummaryItemDto[];
  /** Null once every observation of the species is loaded. */
  readonly next: { readonly page: number; readonly state: PageState } | null;
}

export type SpeciesObservationLookup = (query: SpeciesQuery, count: number) => SpeciesObservations;

export interface ObservationTreeNode {
  readonly id: string;
  readonly kind: 'group' | 'status' | 'species' | 'observation' | 'more';
  readonly label: string;
  readonly count: number;
  readonly coordinatePrecision?: number;
  readonly scientific: boolean;
  readonly badges: readonly CategoryBadge[];
  readonly status?: RegistrationStatus;
  readonly statusSummary?: string;
  readonly categorySummary?: readonly string[];
  readonly children: readonly ObservationTreeNode[];
  readonly observationId?: number;
  readonly query?: SpeciesQuery;
  readonly page?: number;
  readonly pageState?: PageState;
}

export function speciesNodes(nodes: readonly ObservationTreeNode[]): ObservationTreeNode[] {
  return nodes.flatMap((node) => (node.kind === 'species' ? [node] : speciesNodes(node.children)));
}

export function totalCount(rows: readonly ObservationSummaryRowDto[]): number {
  return rows.reduce((sum, row) => sum + (row.count ?? 0), 0);
}

const STATUS_ORDER: RegistrationStatus[] = ['found', 'notRecovered', 'absent'];
const STATUS_IDS: Record<RegistrationStatus, number> = { found: 1, absent: 2, notRecovered: 3 };
const CATEGORY_TYPES = { redList: 1, alienSpecies: 2 } as const;
type TranslateLabel = (key: string, params?: Record<string, string>) => string;
type CategorizedRow = Pick<ObservationSummaryRowDto, 'categoryCode' | 'categoryTypeId'>;

export function registrationStatus(row: ObservationSummaryRowDto): RegistrationStatus {
  return registrationStatusFromId(row.registrationStatusId);
}

export function hasUnknownCategory(row: CategorizedRow): boolean {
  return !!row.categoryCode && (!CATEGORY_ORDER.includes(row.categoryCode) || (row.categoryTypeId !== 1 && row.categoryTypeId !== 2));
}

const noObservations: SpeciesObservationLookup = () => ({ items: [], next: { page: 0, state: 'idle' } });

const distinctSorted = <T extends number | null>(values: readonly T[]): T[] =>
  [...new Set(values)].sort((a, b) => (a ?? -Infinity) - (b ?? -Infinity));

function categoryFor(
  observation: ObservationListInfoDto,
  mode: ObservationGrouping,
): { code: string | null; typeId: number | null } {
  if (mode === 'alienSpecies' && observation.alienSpeciesCategoryCode) {
    return { code: observation.alienSpeciesCategoryCode, typeId: CATEGORY_TYPES.alienSpecies };
  }
  return { code: observation.categoryCode ?? null, typeId: observation.categoryTypeId ?? null };
}

export function buildObservationTree(
  rows: readonly ObservationSummaryRowDto[],
  mode: ObservationGrouping,
  language: string,
  translate: TranslateLabel,
  formatDate: (value: string | null | undefined) => string,
  observationsOf: SpeciesObservationLookup = noObservations,
): ObservationTreeNode[] {
  const t = (key: string, params?: Record<string, string>) => translate(`observationList.${key}`, params);
  const locale = localeFromLanguage(language);
  const collator = new Intl.Collator(locale);
  const numberFormat = new Intl.NumberFormat(locale);
  const categoryLabel = (code: string) => t(`categories.${code}`);
  const categoryRank = (code: string) => CATEGORY_ORDER.indexOf(code);
  const badges = (records: readonly ObservationSummaryRowDto[]): CategoryBadge[] =>
    [...new Set(records.map((o) => o.categoryCode).filter((code): code is string => !!code))]
      .sort((a, b) => categoryRank(b) - categoryRank(a) || collator.compare(a, b))
  // const badges = (records: readonly ObservationListInfoDto[]): CategoryBadge[] =>
  //   [
  //     ...new Set(
  //       records
  //         .flatMap((o) => [o.categoryCode, o.alienSpeciesCategoryCode])
  //         .filter((code): code is string => !!code),
  //     ),
  //   ]
  //     .sort((a, b) => categoryRank(a) - categoryRank(b) || collator.compare(a, b))
      .map((code) => ({
        code,
        label: CATEGORY_ORDER.includes(code) ? categoryLabel(code) : `${t('unknownCategory')} (${code})`,
      }));
  const categorySummary = (categoryBadges: readonly CategoryBadge[]): string[] => {
    const codes = categoryBadges.map((badge) => badge.code);
    const redList = codes.filter((code) => RED_LIST_CATEGORY_ORDER.includes(code));
    const alienSpecies = codes.filter((code) => ALIEN_SPECIES_CATEGORY_ORDER.includes(code));
    const unknown = codes.filter((code) => !CATEGORY_ORDER.includes(code));
    return [
      ...(redList.length ? [t('categorySummary.redList', { codes: redList.join(', ') })] : []),
      ...(alienSpecies.length ? [t('categorySummary.alienSpecies', { codes: alienSpecies.join(', ') })] : []),
      ...(unknown.length ? [`${t('unknownCategory')} (${unknown.join(', ')})`] : []),
    ];
  };
  const groupBy = (records: readonly ObservationSummaryRowDto[], key: (o: ObservationSummaryRowDto) => string) => {
    const groups = new Map<string, ObservationSummaryRowDto[]>();
    for (const record of records) {
      const id = key(record);
      const group = groups.get(id);
      if (group) group.push(record);
      else groups.set(id, [record]);
    }
    return groups;
  };
  const topKey = (o: ObservationSummaryRowDto): string => {
    if (mode === 'taxonGroup') return String(o.taxonGroupId ?? 'unknown');
    if (mode === 'location') return String(o.locationId ?? 'unknown');
    const category = categoryFor(o, mode);
    return category.code && category.typeId === CATEGORY_TYPES[mode] &&
      CATEGORY_ORDER.includes(category.code)
      ? category.code
      : mode === 'redList'
        ? 'NE'
        : 'NR';
  };
  const topLabel = (key: string, first: ObservationSummaryRowDto): string => {
    if (mode === 'taxonGroup') return first.taxonGroupName?.trim() || t('unknownTaxonGroup');
    if (mode === 'location') return first.locality?.trim() || t('unknownLocality');
    return categoryLabel(key);
  };
  const speciesQuery = (status: RegistrationStatus, records: readonly ObservationSummaryRowDto[]): SpeciesQuery => ({
    locationIds: distinctSorted(records.map((o) => o.locationId ?? 0)),
    taxonId: records[0].taxonId ?? 0,
    registrationStatusId: STATUS_IDS[status],
    ...(mode === 'taxonGroup' ? { taxonGroupId: records[0].taxonGroupId } : {}),
    ...(mode === 'redList' || mode === 'alienSpecies' ? { categoryIds: distinctSorted(records.map((o) => o.categoryId ?? null)) } : {}),
  });
  const compareNodes = (a: ObservationTreeNode, b: ObservationTreeNode) =>
    collator.compare(a.label, b.label) || collator.compare(a.id, b.id);
  return [...groupBy(rows, topKey)]
    .map(([key, records]): ObservationTreeNode => {
      const id = `${mode}/${key}`;
      const first = records[0];
      const statuses = groupBy(records, registrationStatus);
      const statusSummary = STATUS_ORDER.filter((status) => status !== 'found' && statuses.has(status))
        .map((status, index) => `${index ? t(status).toLocaleLowerCase(locale) : t(status)} (${numberFormat.format(totalCount(statuses.get(status)!))})`)
        .join(', ');
      return {
        id,
        kind: 'group',
        label: topLabel(key, first),
        count: totalCount(records),
        coordinatePrecision: mode === 'location' ? (first.coordinatePrecision ?? undefined) : undefined,
        scientific: false,
        statusSummary: statusSummary || undefined,
        badges:
          (mode === 'redList' || mode === 'alienSpecies') && CATEGORY_ORDER.includes(key) ? [{ code: key, label: categoryLabel(key) }] : [],
        children: STATUS_ORDER.filter((status) => statuses.has(status)).map((status) => {
          const statusRecords = statuses.get(status)!;
          const statusId = `${id}/${status}`;
          const statusBadges = badges(statusRecords);
          return {
            id: statusId,
            kind: 'status',
            status,
            label: t(status),
            count: totalCount(statusRecords),
            scientific: false,
            badges: statusBadges,
            categorySummary: categorySummary(statusBadges),
            children: [...groupBy(statusRecords, (o) => String(o.taxonId))]
              .map(([taxonId, speciesRecords]): ObservationTreeNode => {
                const species = speciesRecords[0];
                const speciesId = `${statusId}/${taxonId}`;
                const popularName = species.preferredPopularName?.trim();
                const scientificName = species.scientificName?.trim();
                const count = totalCount(speciesRecords);
                const query = speciesQuery(status, speciesRecords);
                const { items, next } = observationsOf(query, count);
                return {
                  id: speciesId,
                  kind: 'species',
                  count,
                  label: popularName || scientificName || t('unknownSpecies'),
                  scientific: !popularName && !!scientificName,
                  badges: badges(speciesRecords),
                  query,
                  children: [
                    ...items.map((o): ObservationTreeNode => ({
                      id: `${speciesId}/${o.id}`,
                      kind: 'observation',
                      status,
                      observationId: o.id,
                      label: `${formatDate(o.dateTimeCollected) || t('unknownDate')}: ${formatCollectors(o.collector) || t('unknownCollector')}`,
                      count: 1,
                      scientific: false,
                      badges: [],
                      children: [],
                    })),
                    ...(next
                      ? [
                          {
                            id: `${speciesId}/more`,
                            kind: 'more' as const,
                            label: t(next.state === 'error' ? 'pageError' : next.state === 'loading' ? 'loading' : 'showMore'),
                            count: 0,
                            scientific: false,
                            badges: [],
                            children: [],
                            query,
                            page: next.page,
                            pageState: next.state,
                          },
                        ]
                      : []),
                  ],
                };
              })
              .sort(compareNodes),
          };
        }),
      };
    })
    .sort((a, b) => {
      if (mode === 'taxonGroup' || mode === 'location') return compareNodes(a, b);
      const rank = (node: ObservationTreeNode) => (node.badges.length ? categoryRank(node.badges[0].code) : CATEGORY_ORDER.length);
      return rank(a) - rank(b) || compareNodes(a, b);
    });
}
