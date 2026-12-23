using System.ComponentModel.DataAnnotations;
using Api.Data;

namespace Api;

public record Totals(int Registered, int Pending, int Approved, int Rejected, decimal Fees);
public record Overview(Totals Players, Totals Owners);
public record AuctionRules(
    [Range(1, 100000000)] int TeamBudget,
    [Range(1, 100000000)] int BasePrice,
    [Range(1, 100000000)] int BidIncrement);
public record Member(Guid RegistrationId, Guid UserId, string Name, string Email, string Phone,
    RegistrationStatus Status, decimal Fee, int? AuctionNumber, string? Position, string? JerseySize,
    Guid? FranchiseId, string? Franchise, bool HasImage, bool IsDemo);
public record MemberPage(int Total, List<Member> Members);
public record MemberEdit([Required, MaxLength(150)] string Name, [Required, Phone, MaxLength(30)] string Phone,
    [MaxLength(60)] string? Position, [MaxLength(20)] string? JerseySize);
public record SquadPlayer(Guid UserId, string Name, string Position, int? AuctionNumber,
    bool IsStarter, bool IsCaptain, int? SalePrice, bool IsOwner);
public record Squad(Guid Id, Guid OwnerId, string Name, string Owner, bool HasLogo, string? LogoUrl,
    List<SquadPlayer> Players, Guid LineupVersion, int Capacity, int PlayingTeamSize, int? Budget)
{
    public int Spent => Players.Sum(p => p.SalePrice ?? 0);
    public int? Balance => Budget - Spent;
}
public record LineupEdit(Guid Version, [Required, MaxLength(100)] List<Guid> Starters, Guid? CaptainId);
public record TeamList(int Capacity, List<Squad> Squads, int Withdrawn = 0);
public record Assignment(Guid? FranchiseId);
public record MyEntry(int? AuctionNumber, bool HasImage, Squad? Team);
