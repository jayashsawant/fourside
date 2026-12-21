using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class PlayerStats(Guid id, string name, string team, string position, int? number)
{
    public Guid Id => id;
    public string Name => name;
    public string Team => team;
    public string Position => position;
    public int? Number => number;
    public int Appearances { get; set; }
    public int Goals { get; set; }
    public int Assists { get; set; }
    public int Yellow { get; set; }
    public int Red { get; set; }
    public int GoalkeeperMatches { get; set; }
    public int GoalsConceded { get; set; }
    public bool GoldenGloveLeader { get; set; }
    public int CleanSheets { get; set; }
    public int Awards { get; set; }
}

public class StatisticsService(AppDbContext db)
{
    public async Task<List<PlayerStats>> Leaders()
    {
        var games = await db.Fixtures.AsNoTracking().Where(f => f.Completed && f.StartedAt != null && f.WalkoverWinner == null)
            .Select(f => new { f.Sheet, f.AwardId, Home = f.Home.Name, Away = f.Away.Name, f.HomeId,
                Events = f.Events.Where(e => e.VoidedAt == null && e.TeamId != null)
                    .Select(e => new { e.Action, e.TeamId, e.PlayerId, e.AssistId, e.PlayerName, e.PlayerNumber }).ToList() })
            .ToListAsync();
        var stats = new Dictionary<Guid, PlayerStats>();
        foreach (var game in games)
        {
            var sheet = MatchDayService.Saved(new Fixture { Sheet = game.Sheet });
            // Older match records have named events but no lineup snapshot.
            if (game.Sheet == null)
                sheet.AddRange(game.Events.Where(e => e.PlayerId.HasValue).DistinctBy(e => e.PlayerId)
                    .Select(e => new Selection(e.PlayerId!.Value, e.PlayerName!, e.PlayerNumber, e.TeamId!.Value,
                        "Player", false, false, false)));
            foreach (var p in sheet.Where(p => !p.Suspended))
            {
                var events = game.Events.Where(e => e.PlayerId == p.Id).ToList();
                int assists = game.Events.Count(e => e.AssistId == p.Id);
                if (!p.Starter && events.Count == 0 && assists == 0 && p.Id != game.AwardId) continue;
                if (!stats.TryGetValue(p.Id, out var row))
                    stats[p.Id] = row = new(p.Id, p.Name, p.TeamId == game.HomeId ? game.Home : game.Away, p.Position, p.Number);
                row.Appearances++;
                row.Goals += events.Count(e => e.Action == MatchAction.Goal);
                int yellows = events.Count(e => e.Action == MatchAction.YellowCard);
                row.Yellow += yellows;
                int reds = CardRules.RedCount(yellows, events.Count(e => e.Action == MatchAction.RedCard));
                row.Red += reds;
                row.Assists += assists;
                if (p.Id == game.AwardId && reds == 0) row.Awards++;
                if (p.Keeper)
                {
                    // Count opposition goals even if no scorer was named. Shootouts are separate.
                    var conceded = game.Events.Count(e => e.Action == MatchAction.Goal && e.TeamId != p.TeamId);
                    row.GoalkeeperMatches++;
                    row.GoalsConceded += conceded;
                    if (conceded == 0) row.CleanSheets++;
                }
            }
        }
        var keepers = stats.Values.Where(p => p.GoalkeeperMatches > 0).ToList();
        if (keepers.Count > 0)
        {
            int fewest = keepers.Min(p => p.GoalsConceded);
            foreach (var keeper in keepers)
                keeper.GoldenGloveLeader = keeper.GoalsConceded == fewest;
        }
        return stats.Values.OrderByDescending(p => p.Goals).ThenByDescending(p => p.Assists).ThenBy(p => p.Name).ToList();
    }
}
