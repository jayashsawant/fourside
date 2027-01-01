using System.ComponentModel.DataAnnotations;
using Api.Data;

namespace Api;

public record LoginRequest([Required, EmailAddress, MaxLength(256)] string Email, [Required, MaxLength(256)] string Password, [MaxLength(16)] string? Code = null);
public record TokenResponse(string Token, DateTime ExpiresAt, string Role, Guid SessionId);
public record ImageUpload([Required] IFormFile Image);
public record ImageData(byte[] Bytes, string ContentType);

public class RegistrationForm
{
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [Required, Phone, MaxLength(30)] public string Phone { get; set; } = "";
    [Required, EmailAddress, MaxLength(256)] public string Email { get; set; } = "";
    [MaxLength(256)] public string? Password { get; set; }
    [MaxLength(2048)] public string? Challenge { get; set; }
    public bool Join { get; set; }
    [MaxLength(60)] public string? Position { get; set; }
    [MaxLength(20)] public string? JerseySize { get; set; }
    [Required, MaxLength(100)] public string TransactionId { get; set; } = "";
    [Required] public IFormFile Screenshot { get; set; } = null!;
}

public record RegistrationReceipt(Guid Id, RegistrationStatus Status);
public record RejectRequest([Required, MaxLength(1000)] string Reason);
public record ProfileDto(string FullName, string Phone, string? Position = null, string? JerseySize = null);
public record FranchiseDto(Guid Id, string Name, string OwnerName, string OwnerContactNumber,
    string? LogoUrl, Guid OwnerUserId);
public record MeDto(Guid UserId, string Email, string Role, RegistrationStatus? Status,
    string? RejectionReason, ProfileDto? Profile, FranchiseDto? Franchise);
public record ReviewDto(Guid Id, Guid UserId, string Email, RegistrationType Type,
    RegistrationStatus Status, string TransactionId, decimal AmountDeclared, DateTime SubmittedAt,
    DateTime? ReviewedAt, Guid? ReviewedByUserId, string? RejectionReason, bool IsDemo, bool EmailConfirmed, bool HasProof);
public record ReviewDetails(ReviewDto Registration, ProfileDto Profile, Guid? FranchiseId, string ScreenshotUrl);

public record OwnerEdit([Required, MaxLength(100)] string Name, [Required, MaxLength(100)] string OwnerName, [Required, Phone, MaxLength(24)] string OwnerContactNumber);
public record AdminEdit([Required, MaxLength(100)] string Name, [Required, MaxLength(100)] string OwnerName, [Required, Phone, MaxLength(24)] string OwnerContactNumber,
    [Url, MaxLength(1024)] string? LogoUrl, Guid OwnerUserId);
public record PageEdit([Required] string Title, [Required] string Body);
public record PageDto(string Slug, string Title, string Body);
public record SettingsEdit(
    [Range(typeof(decimal), "0", "99999999")] decimal PlayerRegistrationFee,
    [Range(typeof(decimal), "0", "99999999")] decimal OwnerFranchiseFee,
    [Range(1, 100)] int SquadSize, [Range(1, 100)] int PlayingTeamSize,
    [Range(1, 1000)] int MaxTeams, string? PaymentUpiId, bool RegistrationOpen);
public record SettingsDto(decimal PlayerRegistrationFee, decimal OwnerFranchiseFee,
    int SquadSize, int PlayingTeamSize, int MaxTeams, string PaymentUpiId,
    bool RegistrationOpen, string? PaymentQrImageUrl, bool Demo = false);
