using Api.Data;

namespace Api.Services;

public record GroupTable(int Number, List<Standing> Rows, int Total, int Played);

internal static class GroupStage
{
    internal static TableView Calculate(FixtureList schedule, List<FixtureRow> league, string version)
    {
        int places = league[0].QualifiersPerGroup!.Value;
        var groups = new List<GroupTable>();
        foreach (var pool in league.GroupBy(m => m.GroupNumber!.Value).OrderBy(g => g.Key))
        {
            var teams = pool.SelectMany(m => new[] { m.Home, m.Away }).DistinctBy(t => t.Id).ToList();
            var results = StandingsService.League(teams, pool.ToList(), [], version);
            groups.Add(new(pool.Key, results.Rows, results.Total, results.Played));
        }

        var playoffs = schedule.Matches.Where(m => m.Stage != Stages.League).ToList();
        if (playoffs.Count != 0)
        {
            var bracket = Knockout.Calculate(new(schedule.Teams, playoffs), version);
            var opening = bracket.Playoffs.TakeWhile(m => m.Stage == bracket.Playoffs[0].Stage).ToList();
            var seeds = bracket.KnockoutByes!.Concat(opening.Select(m => m.Home))
                .Concat(opening.AsEnumerable().Reverse().Select(m => m.Away))
                .Select((team, i) => (team.Id, Seed: i + 1)).ToDictionary(t => t.Id, t => t.Seed);
            foreach (var row in groups.SelectMany(g => g.Rows))
                if (seeds.TryGetValue(row.Team.Id, out int seed)) row.Seed = seed;
            return bracket with { Groups = groups, QualifiersPerGroup = places };
        }

        var slots = new List<List<FixtureTeam>>();
        int entrants = groups.Count * places;
        int size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)entrants);
        int byes = size - entrants;
        string? next = null;
        if (groups.All(g => g.Played == g.Total))
        {
            next = Knockout.Stage(size);
            // Preserve all tied options for an explicit decision by the admin.
            static List<FixtureTeam> Options(GroupTable group, int index) =>
                group.Rows.Where(r => r.Rank == group.Rows[index].Rank).Select(r => r.Team).ToList();

            slots.AddRange(groups.Select(g => Options(g, 0)));
            if (places == 2)
            {
                // Winners receive byes first. Pair each remaining winner with the
                // following group's runner-up, then pair any remaining runners-up.
                var opponents = Enumerable.Range(0, groups.Count)
                    .Select(i => groups[(byes + i + 1) % groups.Count]);
                slots.AddRange(opponents.Reverse().Select(g => Options(g, 1)));
            }
        }
        return new([], groups.Sum(g => g.Total), league.Count, groups.Sum(g => g.Played),
            league.Count(m => m.Completed && !m.Started), [], null, next, slots, league.Max(m => m.EndsAt),
            version, Groups: groups, QualifiersPerGroup: places, OpeningByes: byes);
    }
}
