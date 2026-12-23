namespace Api.Data;

public enum RegistrationType { Player, Owner }
public enum RegistrationStatus { Pending, Approved, Rejected }

public class Tournament : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public FixtureCalendar? Calendar { get; set; }
    public DateOnly? StartDate { get; set; }
    public string Venue { get; set; } = "";
    public string? Archive { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class TournamentSettings : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TournamentId { get; set; }
    public decimal PlayerRegistrationFee { get; set; }
    public decimal OwnerFranchiseFee { get; set; }
    public bool Demo { get; set; }
    public bool AutoDelay { get; set; }
    public string? DelayWarning { get; set; }
    public DateTime? AuctionAt { get; set; }
    public int SquadSize { get; set; } = 6;
    // Every franchise reserves one place for its playing owner, at no auction cost.
    public int PlayerSlots => SquadSize - 1;
    public int PlayingTeamSize { get; set; } = 4;
    public int MaxTeams { get; set; } = 8;
    public string PaymentUpiId { get; set; } = "";
    public byte[]? PaymentQrImage { get; set; }
    public string? PaymentQrContentType { get; set; }
    public int? TeamBudget { get; set; }
    public int? BasePrice { get; set; }
    public int? BidIncrement { get; set; }
    public bool RegistrationOpen { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class PlayerProfile : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public bool IsStarter { get; set; }
    public bool IsCaptain { get; set; }
    public bool Withdrawn { get; set; }
    public Guid? ReplacementFor { get; set; }
    public int AuctionNumber { get; set; }
    public Guid? FranchiseId { get; set; }
    public byte[]? Photo { get; set; }
    public string? PhotoType { get; set; }
    public string Position { get; set; } = "";
    public string? JerseySize { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class OwnerProfile : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Registration : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public RegistrationType Type { get; set; }
    public bool IsDemo { get; set; }
    public bool PublishImage { get; set; }
    public DateTime? CheckedIn { get; set; }
    public RegistrationStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public string TransactionId { get; set; } = "";
    public byte[] ScreenshotBytes { get; set; } = [];
    public string ScreenshotContentType { get; set; } = "";
    public decimal AmountDeclared { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
}

public class Franchise : ICupRow
{
    public Guid CupId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string OwnerContactNumber { get; set; } = "";
    public string Shirt { get; set; } = "#14573f";
    public string Trim { get; set; } = "#d8fc72";
    public string Pattern { get; set; } = "Solid";
    public byte[]? Logo { get; set; }
    public string? LogoType { get; set; }
    public string? LogoUrl { get; set; }
    public Guid LineupVersion { get; set; }
    public Guid OwnerUserId { get; set; }
    public bool OwnerIsStarter { get; set; }
    public bool OwnerIsCaptain { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ContentPage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
