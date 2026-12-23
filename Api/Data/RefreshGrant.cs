namespace Api.Data;

// Each login starts a separate chain. Keep consumed hashes until expiry to detect reuse.
public class RefreshGrant
{
    public string Id { get; set; } = "";
    public Guid SessionId { get; set; }
    public string? Device { get; set; }
    public DateTime? LastActiveAt { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "";
    public string StampVersion { get; set; } = "";
    public Guid? ScoringSession { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool Consumed { get; set; }
}
