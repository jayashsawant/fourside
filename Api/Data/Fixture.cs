namespace Api.Data;

public static class Stages
{
    public const string League = "League";
    public const string SemiFinal = "SemiFinal";
    public const string Final = "Final";
}

public class Fixture : ICupRow
{
    public Guid CupId { get; set; }
    public Guid? WalkoverWinner { get; set; }
    public DateTime? FinishedAt { get; set; }
    public Guid? AwardId { get; set; }
    public string? Sheet { get; set; }
    public bool Archived { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TournamentId { get; set; }
    public Tournament Tournament { get; set; } = null!;
    public string Stage { get; set; } = Stages.League;
    // The first fixture holds the ordered byes, freezing the draw at publication.
    public Guid[]? KnockoutByes { get; set; }
    public int? GroupNumber { get; set; }
    public int? QualifiersPerGroup { get; set; }
    public int Round { get; set; }
    public int? HomePenalties { get; set; }
    public int? AwayPenalties { get; set; }
    public Guid HomeId { get; set; }
    public Franchise Home { get; set; } = null!;
    public Guid AwayId { get; set; }
    public Franchise Away { get; set; } = null!;
    public DateTime Kickoff { get; set; }
    public DateTime EndsAt { get; set; }
    public string Venue { get; set; } = "";
    public DateTime? StartedAt { get; set; }
    public DateTime? RunningSince { get; set; }
    public long ElapsedMs { get; set; }
    public List<MatchEvent> Events { get; set; } = [];
    public bool Completed { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
}
