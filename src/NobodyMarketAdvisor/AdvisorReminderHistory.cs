using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NobodyMarketAdvisor;

internal sealed class AdvisorReminderHistory
{
    private const string DateFormat = "yyyy-MM-dd";
    private readonly SortedSet<DateTime> _dates = new();

    internal AdvisorReminderHistory(string? saved)
    {
        foreach (string value in (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (DateTime.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                _dates.Add(date);
        }
    }

    internal bool WasShown(DateTime date) => _dates.Contains(date.Date);

    internal bool MarkShown(DateTime date) => _dates.Add(date.Date);

    internal string Serialize() => string.Join(",", _dates.Select(date =>
        date.ToString(DateFormat, CultureInfo.InvariantCulture)));
}
