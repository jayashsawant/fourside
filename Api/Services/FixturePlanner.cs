using Api.Data;

namespace Api.Services;

internal static class FixturePlanner
{
    // Count all matches, including later rounds whose opponents are still unknown.
    internal static int Total(List<FixtureRow> games)
    {
        var league = games.Where(m => m.Stage == Stages.League).ToList();
        if (league.Count == 0)
        {
            var first = games.OrderByDescending(m => Knockout.Size(m.Stage)).ThenBy(m => m.Round).First();
            return 2 * games.Count(m => m.Stage == first.Stage) + (first.KnockoutByes?.Length ?? 0) - 1;
        }
        if (league[0].GroupNumber != null)
            return league.Count + league.Select(m => m.GroupNumber).Distinct().Count() * league[0].QualifiersPerGroup!.Value - 1;
        int teams = league.SelectMany(m => new[] { m.Home.Id, m.Away.Id }).Distinct().Count();
        return league.Count + (teams >= 4 ? 3 : 1);
    }

    internal static FixtureCalendar Build(ScheduleRequest input, int total, FixtureList? existing = null)
    {
        int days = input.TournamentDays ?? throw new RequestError("Choose one or two tournament days.");
        if (input.BreakMinutes is not (5 or 10) && existing?.Calendar?.BreakMinutes != input.BreakMinutes)
            throw new RequestError("Choose a 5 or 10 minute break between matches.");
        if (existing?.Calendar is { } plan && input.BreakMinutes != plan.BreakMinutes)
            throw new RequestError("Use Reschedule all fixtures to change the tournament break.", 409);
        var first = input.FirstKickoff.UtcDateTime;
        var interval = input.MatchMinutes + input.BreakMinutes;
        var prior = existing?.Matches ?? [];
        var start = existing?.Calendar?.Kickoffs[0] ?? prior.FirstOrDefault()?.Kickoff ?? first;
        if (prior.Count > 0 && (first < prior.Max(m => m.EndsAt).AddMinutes(input.BreakMinutes) ||
            existing?.Calendar is { } saved && days != saved.Days))
            throw new RequestError("Keep the tournament duration and allow the full break after the last published match.", 409);
        int perDay = (total + days - 1) / days;
        var dates = new DateTime[total];
        for (int i = 0; i < prior.Count; i++) dates[i] = prior[i].Kickoff;
        var calendar = new FixtureCalendar(days, input.MatchMinutes, input.BreakMinutes,
            FixtureService.Clean(input.Venue), dates);
        var kickoff = first;
        for (int i = prior.Count; i < total; i++)
        {
            if (days == 2 && i >= perDay && kickoff < start.AddDays(1)) kickoff = start.AddDays(1);
            dates[i] = kickoff;
            if (!calendar.Contains(kickoff, kickoff.AddMinutes(input.MatchMinutes)))
                throw new RequestError($"The {total} matches do not fit in {days} day(s) before midnight IST. " +
                    "Start earlier, shorten matches or breaks" + (days == 1 ? ", or select two days." : "."));
            kickoff = kickoff.AddMinutes(interval);
        }
        return calendar;
    }

    // An individual edit can delay a round. Respect its actual end and the overnight break.
    internal static DateTime[] NextTimes(FixtureList schedule, TableView table)
    {
        if (schedule.Calendar is not { } plan || table.NextStage == null) return [];
        var count = (table.Slots.Count - table.OpeningByes) / 2;
        var next = schedule.Matches.Max(m => m.EndsAt).AddMinutes(plan.BreakMinutes);
        var times = new List<DateTime>();
        foreach (var slot in plan.Kickoffs.Skip(schedule.Matches.Count).Take(count))
        {
            if (next < slot) next = slot;
            if (!plan.Contains(next, next.AddMinutes(plan.MatchMinutes))) return [];
            times.Add(next);
            next = next.AddMinutes(plan.MatchMinutes + plan.BreakMinutes);
        }
        return times.Count == count ? times.ToArray() : [];
    }
}
