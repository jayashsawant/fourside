namespace Api.Data;

public enum MatchAction { Start, Pause, Resume, Finish, Reopen, Goal, YellowCard, RedCard }

public class MatchEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FixtureId { get; set; }
    public MatchAction Action { get; set; }
    public DateTime RecordedAt { get; set; }
    public Guid RecordedBy { get; set; }
    public long ElapsedMs { get; set; }
    public Guid? TeamId { get; set; }
    public Guid? PlayerId { get; set; }
    // Preserve the original match sheet if a player's profile changes later.
    public Guid? AssistId { get; set; }
    public string? AssistName { get; set; }
    public string? PlayerName { get; set; }
    public int? PlayerNumber { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public Guid? ReplacesId { get; set; }
}
