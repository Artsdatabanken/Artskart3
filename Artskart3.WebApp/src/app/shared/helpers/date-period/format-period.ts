import { localeFromLanguage } from '@shared/helpers/locale/locale';

export interface Period {
  start?: string;
  end?: string;
}

/** Formats `2005`, `2005-03`, `2005-03-28` or `2005-03-28T10:35` with the precision it has. */
export function formatPartialDate(value: string, lang: string): string {
  const [date, time] = value.split('T');
  const [year, month, day] = date.split('-').map(Number);
  const [hour, minute] = time ? time.split(':').map(Number) : [0, 0];
  if ([year, month ?? 1, day ?? 1, hour, minute].some((part) => !Number.isInteger(part))) return '';
  const moment = new Date(0);
  moment.setUTCFullYear(year, (month ?? 1) - 1, day ?? 1);
  moment.setUTCHours(hour, minute);
  const options: Intl.DateTimeFormatOptions = {
    timeZone: 'UTC',
    year: 'numeric',
    ...(month ? { month: 'long' } : {}),
    ...(day ? { day: 'numeric' } : {}),
    ...(time ? { hour: '2-digit', minute: '2-digit' } : {}),
  };
  return new Intl.DateTimeFormat(localeFromLanguage(lang), options).format(moment);
}

export function formatPeriod(period: Period | null | undefined, lang: string): string {
  if (!period?.start || !period.end) return '';
  const start = formatPartialDate(period.start, lang);
  const end = formatPartialDate(period.end, lang);
  return start && end ? `${start} – ${end}` : '';
}
