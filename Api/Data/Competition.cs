namespace Api.Data;

public interface ICupRow { Guid CupId { get; set; } }

public abstract class ScopedRecord : ICupRow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CupId { get; set; }
}

public sealed class LedgerLine : ScopedRecord
{
    public Guid RequestId { get; set; }
    public Guid? RegistrationId { get; set; }
    public string Kind { get; set; } = "";
    public string Memo { get; set; } = "";
    public decimal Amount { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public sealed class Bulletin : ScopedRecord
{
    public Guid SeasonId { get; set; }
    public Guid? Home { get; set; }
    public Guid? Away { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public byte[]? Image { get; set; }
    public string? Mime { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public sealed class FanVote : ScopedRecord
{
    public Guid SeasonId { get; set; }
    public Guid UserId { get; set; }
    public Guid PlayerId { get; set; }
}

public sealed class InboxRead : ScopedRecord
{
    public Guid UserId { get; set; }
    public DateTime Through { get; set; }
}
