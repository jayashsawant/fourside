using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

internal static class LateFinish
{
    // Called under the scoring transaction's settings lock. A calendar conflict
    // should leave the result intact and the schedule unchanged.
    public static async Task Adjust(AppDbContext db, Fixture match, DateTime now)
    {
        if (now <= match.EndsAt || match.WalkoverWinner.HasValue) return;
        var settings = await db.Settings.SingleAsync();
        if (!settings.AutoDelay) return;
        var season = await db.Tournaments.SingleAsync(t => t.Id == match.TournamentId);
        var plan = season.Calendar;
        var games = await db.Fixtures.OrderBy(f => f.Kickoff).ToListAsync();
        var day = FixtureCalendar.Midnight(match.Kickoff);
        bool Today(DateTime time) => FixtureCalendar.Midnight(time) == day;
        var pending = games.Where(f => f.Kickoff > match.Kickoff && Today(f.Kickoff)).ToList();
        var slots = plan?.Kickoffs.Skip(games.Count).ToArray() ?? [];
        var next = pending.Select(f => f.Kickoff).Concat(slots.Where(Today)).Order().Cast<DateTime?>().FirstOrDefault();
        if (next == null) return;
        var gap = plan?.BreakMinutes ?? 0;
        var minutes = (int)Math.Ceiling((now.AddMinutes(gap) - next.Value).TotalMinutes);
        if (minutes <= 0) return;
        const string warning = "Late finish. Check remaining kickoffs manually before starting the next match.";
        if (minutes > 240 || pending.Any(f => f.StartedAt != null || f.Completed) ||
            games.Any(g => Today(g.Kickoff) && !g.Venue.Trim().Equals(match.Venue.Trim(),StringComparison.OrdinalIgnoreCase)) ||
            pending.Any(f => f.EndsAt.AddMinutes(minutes) > day.AddDays(1)) ||
            slots.Any(t => Today(t) && t.AddMinutes(minutes + plan!.MatchMinutes) > day.AddDays(1)))
        {
            settings.DelayWarning = warning;
            return;
        }
        foreach (var game in pending)
        {
            game.Kickoff = game.Kickoff.AddMinutes(minutes);
            game.EndsAt = game.EndsAt.AddMinutes(minutes);
            game.Version = Guid.NewGuid();
        }
        if (plan != null)
            season.Calendar = plan with { Kickoffs = games.Select(g => DateTime.SpecifyKind(g.Kickoff,DateTimeKind.Utc))
                .Concat(slots.Select(t => Today(t) ? t.AddMinutes(minutes) : t)).ToArray() };
    }
}
