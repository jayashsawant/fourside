namespace Api.Data;

// Saved separately from the draw so reserved playoff times do not need placeholder teams.
public sealed record FixtureCalendar(int Days, int MatchMinutes, int BreakMinutes, string Venue,
    DateTime[] Kickoffs)
{
    private static readonly TimeSpan India = TimeSpan.FromMinutes(330);

    public static DateTime Midnight(DateTime utc) => (utc + India).Date - India;

    public bool Contains(DateTime start, DateTime end) =>
        start >= Midnight(Kickoffs[0]) && end <= Midnight(Kickoffs[0]).AddDays(Days)
        && end <= Midnight(start).AddDays(1);
}
