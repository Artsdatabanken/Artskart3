import { ALIEN_SPECIES_CATEGORY_ORDER, CATEGORY_ORDER, RED_LIST_CATEGORY_ORDER } from '@shared/constants/category-order.const';
import { RegistrationStatus, registrationStatusFromTags } from '@shared/helpers/registration-status/registration-status';
import { localeFromLanguage } from '@shared/helpers/locale/locale';
import { ObservationListInfoDto } from '@shared/types/api.types';
import { formatCollectors } from '@shared/helpers/collector/format-collectors';

export const OBSERVATION_GROUPINGS = ['taxonGroup', 'location', 'redList', 'alienSpecies'] as const;
export type ObservationGrouping = (typeof OBSERVATION_GROUPINGS)[number];
export type ObservationRequestState = 'loading' | 'ready' | 'error';

export interface ObservationSelection {
  readonly key: number;
  readonly locationIds: readonly number[];
  readonly kind: 'point' | 'polygon' | 'selection';
  readonly geometryLabel: string;
}

export interface CategoryBadge {
  readonly code: string;
  readonly label: string;
}

export interface ObservationTreeNode {
  readonly id: string;
  readonly kind: 'group' | 'status' | 'species' | 'observation';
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
}

export function observationTreeIds(nodes: readonly ObservationTreeNode[]): number[] {
  return nodes.flatMap((node) =>
    node.kind === 'observation' && node.observationId != null ? [node.observationId] : observationTreeIds(node.children),
  );
}

const STATUS_ORDER: RegistrationStatus[] = ['found', 'notRecovered', 'absent'];
const CATEGORY_TYPES = { redList: 1, alienSpecies: 2 } as const;
type TranslateLabel = (key: string, params?: Record<string, string>) => string;

export function registrationStatus(observation: ObservationListInfoDto): RegistrationStatus {
  return registrationStatusFromTags(observation.registrationType);
}

export function hasUnknownCategory(observation: ObservationListInfoDto): boolean {
  return (
    !!observation.categoryCode &&
    (!CATEGORY_ORDER.includes(observation.categoryCode) || (observation.categoryTypeId !== 1 && observation.categoryTypeId !== 2))
  );
}

export function buildObservationTree(
  observations: readonly ObservationListInfoDto[],
  mode: ObservationGrouping,
  language: string,
  translate: TranslateLabel,
  formatDate: (value: string | null | undefined) => string,
): ObservationTreeNode[] {
  const t = (key: string, params?: Record<string, string>) => translate(`observationList.${key}`, params);
  const locale = localeFromLanguage(language);
  const collator = new Intl.Collator(locale);
  const categoryLabel = (code: string) => t(`categories.${code}`);
  const categoryRank = (code: string) => CATEGORY_ORDER.indexOf(code);
  const badges = (records: readonly ObservationListInfoDto[]): CategoryBadge[] =>
    [...new Set(records.map((o) => o.categoryCode).filter((code): code is string => !!code))]
      .sort((a, b) => categoryRank(b) - categoryRank(a) || collator.compare(a, b))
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
  const groupBy = (records: readonly ObservationListInfoDto[], key: (o: ObservationListInfoDto) => string) => {
    const groups = new Map<string, ObservationListInfoDto[]>();
    for (const record of records) {
      const id = key(record);
      const group = groups.get(id);
      if (group) group.push(record);
      else groups.set(id, [record]);
    }
    return groups;
  };
  const topKey = (o: ObservationListInfoDto): string => {
    if (mode === 'taxonGroup') return String(o.taxonGroupId ?? 'unknown');
    if (mode === 'location') return String(o.locationId ?? 'unknown');
    return o.categoryCode && !hasUnknownCategory(o) && o.categoryTypeId === CATEGORY_TYPES[mode]
      ? o.categoryCode
      : mode === 'redList'
        ? 'NE'
        : 'NR';
  };
  const topLabel = (key: string, first: ObservationListInfoDto): string => {
    if (mode === 'taxonGroup') return first.taxonGroupName?.trim() || t('unknownTaxonGroup');
    if (mode === 'location') return first.locality?.trim() || t('unknownLocality');
    return categoryLabel(key);
  };
  const compareNodes = (a: ObservationTreeNode, b: ObservationTreeNode) =>
    collator.compare(a.label, b.label) || collator.compare(a.id, b.id);
  const dateValue = (value: string | null | undefined): number => {
    const timestamp = value ? Date.parse(value) : NaN;
    return Number.isNaN(timestamp) ? -Infinity : timestamp;
  };
  return [...groupBy(observations, topKey)]
    .map(([key, records]): ObservationTreeNode => {
      const id = `${mode}/${key}`;
      const first = records[0];
      const statuses = groupBy(records, registrationStatus);
      const statusSummary = STATUS_ORDER.filter((status) => status !== 'found' && statuses.has(status))
        .map((status, index) => `${index ? t(status).toLocaleLowerCase(locale) : t(status)} (${statuses.get(status)!.length})`)
        .join(', ');
      return {
        id,
        kind: 'group',
        label: topLabel(key, first),
        count: records.length,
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
            count: statusRecords.length,
            scientific: false,
            badges: statusBadges,
            categorySummary: categorySummary(statusBadges),
            children: [...groupBy(statusRecords, (o) => String(o.taxonId ?? `unknown-${o.id}`))]
              .map(([taxonId, speciesRecords]): ObservationTreeNode => {
                const species = speciesRecords[0];
                const speciesId = `${statusId}/${taxonId}`;
                const displayName = species.displayName?.trim();
                const popularName = species.preferredPopularName?.trim();
                const scientificName = species.scientificName?.trim();
                return {
                  id: speciesId,
                  kind: 'species',
                  count: speciesRecords.length,
                  label: displayName || popularName || scientificName || t('unknownSpecies'),
                  scientific: !popularName && !!scientificName,
                  badges: badges(speciesRecords),
                  children: [...speciesRecords]
                    .sort((a, b) => {
                      const aDate = dateValue(a.dateTimeCollected);
                      const bDate = dateValue(b.dateTimeCollected);
                      return (aDate === bDate ? 0 : aDate > bDate ? -1 : 1) || (b.id ?? 0) - (a.id ?? 0);
                    })
                    .map((o) => ({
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
