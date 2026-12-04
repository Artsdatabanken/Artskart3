import { formatPartialDate, formatPeriod } from './format-period';

describe('formatPeriod', () => {
  it('formats each end with the precision the source has', () => {
    expect(formatPartialDate('1902', 'no')).toBe('1902');
    expect(formatPartialDate('1993-05', 'no')).toBe('mai 1993');
    expect(formatPartialDate('2005-03-28', 'no')).toBe('28. mars 2005');
    expect(formatPartialDate('2005-03-28', 'en')).toBe('28 March 2005');
    expect(formatPartialDate('2012-08-28T10:35', 'no')).toContain('10:35');
    expect(formatPartialDate('2012-08-28T10:35', 'no')).toContain('28. august 2012');
  });

  it('keeps the calendar date regardless of the time zone', () => {
    expect(formatPartialDate('2005-01-01', 'no')).toBe('1. januar 2005');
    expect(formatPartialDate('2005-12-31T23:30', 'en')).toContain('31 December 2005');
  });

  it('joins start and end, and gives nothing for a missing or unreadable period', () => {
    expect(formatPeriod({ start: '2005-03-28', end: '2005-04-03' }, 'no')).toBe('28. mars 2005 – 3. april 2005');
    expect(formatPeriod({ start: '2005-03-28' }, 'no')).toBe('');
    expect(formatPeriod({ start: 'mars', end: '2005' }, 'no')).toBe('');
    expect(formatPeriod(null, 'no')).toBe('');
  });
});
