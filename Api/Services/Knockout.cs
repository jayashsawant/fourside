using Api.Data;

namespace Api.Services;

internal static class Knockout
{
    internal static string Stage(int size) => size switch
    {
        2 => Stages.Final,
        4 => Stages.SemiFinal,
        8 => "QuarterFinal",
        _ => $"RoundOf{size}"
    };

    internal static int Size(string stage) => stage switch
    {
        Stages.League => int.MaxValue,
        Stages.Final => 2,
        Stages.SemiFinal => 4,
        "QuarterFinal" => 8,
        _ => int.Parse(stage["RoundOf".Length..])
    };

    internal static TableView Calculate(FixtureList schedule, string version)
    {
        var games = schedule.Matches.OrderByDescending(m => Size(m.Stage)).ThenBy(m => m.Round).ToList();
        var teams = schedule.Teams.ToDictionary(t => t.Id);
        var byes = (games[0].KnockoutByes ?? []).Select(id => teams[id]).ToList();
        var last = games[^1].Stage;
        var winners = games.Where(m => m.Stage == last).Select(StandingsService.Winner).ToList();
        var slots = new List<List<FixtureTeam>>();
        string? next = null;
        if (last != Stages.Final && winners.All(t => t != null))
        {
            next = Stage(Size(last) / 2);
            if (last == games[0].Stage)
                foreach (var team in byes) slots.Add([team]);
            foreach (var winner in winners) slots.Add([winner!]);
        }

        var entrants = 2 * games.Count(m => m.Stage == games[0].Stage) + byes.Count;
        return new([], entrants - 1, games.Count, games.Count(m => m.Completed), 0, games,
            last == Stages.Final ? winners.Single() : null, next, slots, games.Max(m => m.EndsAt), version, byes);
    }
}
