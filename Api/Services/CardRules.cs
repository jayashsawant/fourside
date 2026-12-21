using Api.Data;

namespace Api.Services;

internal static class CardRules
{
    private const long DurationMs = 120_000;

    // Count only valid cards for a single player in a single fixture.
    public static int RedCount(int yellows, int straightReds) => straightReds + yellows / 2;

    // Replay the effective events in playing-time order. A correction can move
    // a second yellow to another player or undo it without leaving a stray red.
    public static Dictionary<Guid, long> Exclusions(IEnumerable<MatchEvent> events, bool validate = false)
    {
        var booked = new HashSet<Guid>();
        var unavailable = new Dictionary<Guid, long>();
        var deadlines = new Dictionary<Guid, long>();
        foreach (var e in events.Where(e => e.VoidedAt == null && e.PlayerId.HasValue)
                     .OrderBy(e => e.ElapsedMs).ThenBy(e => e.RecordedAt).ThenBy(e => e.Id))
        {
            var id = e.PlayerId!.Value;
            if (validate && (unavailable.GetValueOrDefault(id) > e.ElapsedMs ||
                e.AssistId is Guid helper && unavailable.GetValueOrDefault(helper) > e.ElapsedMs))
                throw new RequestError("This player is out for two minutes of play. Check the card and event times.");

            if (e.Action == MatchAction.YellowCard)
            {
                if (booked.Add(id)) continue;
                booked.Remove(id);
            }
            else if (e.Action != MatchAction.RedCard) continue;
            deadlines[e.Id] = unavailable[id] = e.ElapsedMs + DurationMs;
        }
        return deadlines;
    }
}
