using System.Globalization;
using System.Text.RegularExpressions;

namespace ExPlane.Modules.Reminders;

/// <param name="Length">Timers only: how long it runs.</param>
public sealed record ParsedReminder(DateTime DueUtc, string Text, bool IsTimer, TimeSpan Length);

/// <summary>Reads entries like "25m tea", "1h30m", "in 45 sec" (timers) and "3:00 PM call", "at 15:30" (reminders).</summary>
public static class ReminderParser
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan MaxLength = TimeSpan.FromDays(7);

    private static readonly Regex Lead = new(@"^(?<remind>remind me\s+)?(?:(?:in|at)\s+)?", Options);

    // "1h30" means 1 h 30 min. Units must end the word, so "5 milk" isn't 5 minutes.
    private static readonly Regex Duration = new(
        @"^(?:(?<h>[0-9]+(?:\.[0-9]+)?)\s*(?:hours?|hrs?|h)(?:(?<m>[0-9]{1,2})(?![0-9a-z:.])|(?![a-z])))?"
        + @"\s*(?:(?<m>[0-9]+(?:\.[0-9]+)?)\s*(?:minutes?|mins?|m)(?![a-z]))?"
        + @"\s*(?:(?<s>[0-9]+)\s*(?:seconds?|secs?|s)(?![a-z]))?"
        + @"(?=$|[\s,;:-])", Options);

    // Needs minutes or AM/PM, so a plain number is never taken for a time.
    private static readonly Regex Clock = new(
        @"^(?<h>[0-9]{1,2})(?::(?<m>[0-9]{2}))?\s*(?<ap>am|pm)?(?=$|[\s,;-])", Options);

    private static readonly Regex LeadingTo = new(@"^to\s+", Options);

    /// <param name="use24Hour">Without AM/PM, "3:00" means 03:00; otherwise it's the next 3:00, morning or afternoon.</param>
    public static bool TryParse(string input, DateTime utcNow, TimeZoneInfo zone, bool use24Hour, out ParsedReminder? result)
    {
        result = null;
        input = input.Trim();
        var lead = Lead.Match(input);
        var rest = input[lead.Length..];

        var match = Duration.Match(rest);
        if (match.Success && ReadDuration(match) is { } length)
        {
            result = new ParsedReminder(utcNow + length, TextAfter("Timer"), true, length);
            return true;
        }

        match = Clock.Match(rest);
        if (match.Success && ReadClock(match, use24Hour) is { } times)
        {
            var due = times.SelectMany(time => Occurrences(time, utcNow, zone)).Where(t => t > utcNow).Min();
            result = new ParsedReminder(due, TextAfter("Reminder"), false, TimeSpan.Zero);
            return true;
        }
        return false;

        string TextAfter(string fallback)
        {
            var text = rest[match.Length..].Trim(' ', '\t', ',', ';', ':', '-');
            if (lead.Groups["remind"].Success) text = LeadingTo.Replace(text, "");
            return text.Length == 0 ? fallback : text;
        }
    }

    private static TimeSpan? ReadDuration(Match match)
    {
        var seconds = Sum("h") * 3600 + Sum("m") * 60 + Sum("s");
        return seconds > 0 && seconds <= MaxLength.TotalSeconds ? TimeSpan.FromSeconds(seconds) : null;

        double Sum(string group) => match.Groups[group].Captures.Sum(c => double.Parse(c.Value, CultureInfo.InvariantCulture));
    }

    /// <summary>The times of day it could mean, or null if it isn't a valid time.</summary>
    private static List<TimeSpan>? ReadClock(Match match, bool use24Hour)
    {
        var hourText = match.Groups["h"].Value;
        var hour = int.Parse(hourText, CultureInfo.InvariantCulture);
        var hasMinutes = match.Groups["m"].Success;
        var minute = hasMinutes ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        var half = match.Groups["ap"].Value.ToLowerInvariant();
        if (minute > 59 || (half.Length == 0 && !hasMinutes)) return null;

        var hours = new List<int>();
        if (half.Length > 0)
        {
            if (hour is < 1 or > 12) return null;
            hours.Add(hour % 12 + (half == "pm" ? 12 : 0));
        }
        else if (hour > 23)
        {
            return null;
        }
        else if (use24Hour || hour is 0 or > 12 || hourText[0] == '0')
        {
            hours.Add(hour);
        }
        else
        {
            hours.Add(hour % 12);
            hours.Add(hour % 12 + 12);
        }
        return hours.Select(h => new TimeSpan(h, minute, 0)).ToList();
    }

    /// <summary>When this time of day happens today and in the next two days (UTC), allowing for clock changes.</summary>
    private static IEnumerable<DateTime> Occurrences(TimeSpan time, DateTime utcNow, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone).Date;
        for (var day = 0; day <= 2; day++)
        {
            var local = DateTime.SpecifyKind(today.AddDays(day) + time, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local)) local = local.AddHours(1); // skipped when clocks go forward
            if (zone.IsAmbiguousTime(local))
            {
                // Happens twice when clocks go back; the caller takes the first one still to come.
                foreach (var offset in zone.GetAmbiguousTimeOffsets(local))
                    yield return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
            }
            else
            {
                yield return TimeZoneInfo.ConvertTimeToUtc(local, zone);
            }
        }
    }
}
