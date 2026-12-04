using System.Globalization;
using System.Text.RegularExpressions;
using Artskart3.Core.Application.DTOs;

namespace Artskart3.Core.Application.Validation;

/// <summary>
/// Gamle Artskart lagrer DwC eventDate i DynamicProperties.EventDate og klokkeslettene i EventTime
/// («10:35:00/12:00:00»). Artsobservasjoner skriver 00:00 i begge ender når tiden mangler.
/// Verdier med tidssone mister klokkeslettet.
/// </summary>
public static partial class ObservationEventPeriod
{
    public static ObservationPeriodDto? Parse(string? eventDate, string? eventTime)
    {
        if (eventDate?.Trim().Split('/') is not [var startText, var endText]) return null;
        if (FullMoment(startText) is not { } start) return null;
        if ((FullMoment(endText) ?? AbbreviatedEnd(endText, start)) is not { } end) return null;
        if (start.DateText == end.DateText || end.FirstDay < start.FirstDay) return null;

        var (startTime, endTime) = start.Time is not null || end.Time is not null
            ? (start.Time, end.Time)
            : TimeRange(eventTime);
        var withTime = start.Day is not null && end.Day is not null
            && startTime is { } from && endTime is { } to
            && !start.HasZone && !end.HasZone
            && (from != TimeOnly.MinValue || to != TimeOnly.MinValue);
        return withTime
            ? new(Format(start, startTime), Format(end, endTime))
            : new(start.DateText, end.DateText);
    }

    private static string Format(Moment moment, TimeOnly? time) =>
        $"{moment.DateText}T{time!.Value.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    private static Moment? FullMoment(string text)
    {
        var match = FullPattern().Match(text.Trim());
        if (!match.Success) return null;
        var time = match.Groups["hour"].Success ? Time(match.Groups["hour"].Value, match.Groups["minute"].Value) : null;
        if (match.Groups["hour"].Success && time is null) return null;
        return Moment.Create(
            int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture),
            Number(match.Groups["month"]), Number(match.Groups["day"]), time, match.Groups["zone"].Success);
    }

    /// <summary>ISO 8601 lar slutten utelate det den har felles med starten: «2009-07-07/10» og «2021-07-26/09-01».</summary>
    private static Moment? AbbreviatedEnd(string text, Moment start)
    {
        var match = AbbreviatedPattern().Match(text.Trim());
        if (!match.Success || start.Day is null || start.Time is not null) return null;
        return Moment.Create(start.Year, Number(match.Groups["month"]) ?? start.Month, Number(match.Groups["day"]), null, false);
    }

    private static (TimeOnly?, TimeOnly?) TimeRange(string? eventTime)
    {
        if (eventTime?.Trim().Split('/') is not [var from, var to]) return (null, null);
        var start = TimePattern().Match(from.Trim());
        var end = TimePattern().Match(to.Trim());
        return start.Success && end.Success
            ? (Time(start.Groups["hour"].Value, start.Groups["minute"].Value), Time(end.Groups["hour"].Value, end.Groups["minute"].Value))
            : (null, null);
    }

    private static TimeOnly? Time(string hour, string minute)
    {
        var (h, m) = (int.Parse(hour, CultureInfo.InvariantCulture), int.Parse(minute, CultureInfo.InvariantCulture));
        return h < 24 && m < 60 ? new TimeOnly(h, m) : null;
    }

    private static int? Number(Group group) => group.Success ? int.Parse(group.Value, CultureInfo.InvariantCulture) : null;

    private sealed record Moment(int Year, int? Month, int? Day, TimeOnly? Time, bool HasZone)
    {
        public static Moment? Create(int year, int? month, int? day, TimeOnly? time, bool hasZone)
        {
            if (year < 1 || month is < 1 or > 12 || (day is not null && month is null)) return null;
            if (day is { } d && (d < 1 || d > DateTime.DaysInMonth(year, month!.Value))) return null;
            return new Moment(year, month, day, time, hasZone);
        }

        public DateOnly FirstDay => new(Year, Month ?? 1, Day ?? 1);

        public string DateText => Day is not null ? FirstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : Month is not null ? FirstDay.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : Year.ToString("D4", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(?<year>\d{4})(?:-(?<month>\d{1,2})(?:-(?<day>\d{1,2})(?:[T ](?<hour>\d{1,2}):(?<minute>\d{2})(?::\d{2}(?:\.\d+)?)?(?<zone>Z|[+-]\d{2}(?::?\d{2})?)?)?)?)?$")]
    private static partial Regex FullPattern();

    [GeneratedRegex(@"^(?:(?<month>\d{1,2})-)?(?<day>\d{1,2})$")]
    private static partial Regex AbbreviatedPattern();

    [GeneratedRegex(@"^(?<hour>\d{1,2}):(?<minute>\d{2})(?::\d{2}(?:\.\d+)?)?$")]
    private static partial Regex TimePattern();
}
