using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

public class AppUser : IdentityUser<Guid>
{
    // Rotated when a scoring account is reset or disabled, invalidating older sessions.
    public Guid? ScoringSession { get; set; }
}

public class AuditEntry
{
    public long Id { get; set; }
    public Guid Actor { get; set; }
    public string Action { get; set; } = "";
    public DateTime At { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options, IHttpContextAccessor? accessor = null)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Commit the log with the change. Never log bodies, credentials or query strings.
        var ctx = accessor?.HttpContext;
        if (ctx != null && ctx.User.IsInRole("Admin") && !HttpMethods.IsGet(ctx.Request.Method)
            && ctx.Items["audit"] == null && Guid.TryParse(ctx.User.FindFirst("sub")?.Value, out var actor))
        {
            ctx.Items["audit"] = true;
            Audit.Add(new AuditEntry { Actor = actor, At = DateTime.UtcNow,
                Action = ctx.Request.Method + " " + ctx.Request.Path });
        }
        return base.SaveChangesAsync(cancellationToken);
    }

    public DbSet<Fixture> Fixtures => Set<Fixture>();
    public DbSet<RefreshGrant> RefreshGrants => Set<RefreshGrant>();
    public DbSet<AuctionLot> Lots => Set<AuctionLot>();
    public DbSet<Tournament> Tournaments => Set<Tournament>();
    public DbSet<TournamentSettings> Settings => Set<TournamentSettings>();
    public DbSet<PlayerProfile> Players => Set<PlayerProfile>();
    public DbSet<OwnerProfile> Owners => Set<OwnerProfile>();
    public DbSet<Registration> Registrations => Set<Registration>();
    public DbSet<Franchise> Franchises => Set<Franchise>();
    public DbSet<ContentPage> Pages => Set<ContentPage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var grants = builder.Entity<RefreshGrant>();
        grants.HasOne<AppUser>().WithMany().HasForeignKey(g => g.UserId);
        grants.HasIndex(g => g.SessionId);
        grants.HasIndex(g => g.ExpiresAt);
        builder.Entity<AppUser>().HasIndex(u => u.NormalizedEmail).IsUnique();
        builder.Entity<PlayerProfile>().HasOne<AppUser>().WithOne().HasForeignKey<PlayerProfile>(p => p.UserId);
        builder.Entity<OwnerProfile>().HasOne<AppUser>().WithOne().HasForeignKey<OwnerProfile>(p => p.UserId);
        builder.Entity<Franchise>().HasOne<AppUser>().WithOne().HasForeignKey<Franchise>(f => f.OwnerUserId);
        builder.Entity<Tournament>().Property(t => t.Calendar).HasConversion(
            value => System.Text.Json.JsonSerializer.Serialize(value, (System.Text.Json.JsonSerializerOptions?)null),
            json => System.Text.Json.JsonSerializer.Deserialize<FixtureCalendar>(json, (System.Text.Json.JsonSerializerOptions?)null));
        builder.Entity<TournamentSettings>().HasOne<Tournament>().WithOne()
            .HasForeignKey<TournamentSettings>(s => s.TournamentId);
        builder.Entity<ContentPage>().HasIndex(p => p.Slug).IsUnique();

        builder.Entity<AuctionLot>().HasIndex(l => l.ClosedAt);
        builder.Entity<AuctionBid>().HasIndex(b => new { b.AuctionLotId, b.Amount }).IsUnique();
        builder.Entity<MatchEvent>().Property(e => e.Action).HasConversion<string>();
        builder.Entity<MatchEvent>().HasIndex(e => new { e.FixtureId, e.RecordedAt });
        var fixtures = builder.Entity<Fixture>();
        fixtures.HasQueryFilter(f => !f.Archived);
        builder.Entity<AuctionLot>().HasQueryFilter(l => !l.Archived);
        fixtures.HasOne(f => f.Home).WithMany().HasForeignKey(f => f.HomeId).OnDelete(DeleteBehavior.Restrict);
        fixtures.HasOne(f => f.Away).WithMany().HasForeignKey(f => f.AwayId).OnDelete(DeleteBehavior.Restrict);
        // A league pairing can meet again in the knockout rounds.
        fixtures.Property(f => f.Stage).HasMaxLength(16).HasDefaultValue(Stages.League);
        fixtures.HasIndex(f => new { f.TournamentId, f.Stage, f.HomeId, f.AwayId }).IsUnique();
        fixtures.HasIndex(f => f.Kickoff);
        var players = builder.Entity<PlayerProfile>();
        players.HasIndex(p => p.AuctionNumber).IsUnique();
        players.HasOne<Franchise>().WithMany().HasForeignKey(p => p.FranchiseId);
        players.Property(p => p.FranchiseId).IsConcurrencyToken();
        // PostgreSQL fills numbers for existing players and assigns future numbers atomically.
        if (Database.IsNpgsql())
            players.Property(p => p.AuctionNumber).UseIdentityByDefaultColumn();

        var registration = builder.Entity<Registration>();
        registration.HasOne<AppUser>().WithOne().HasForeignKey<Registration>(r => r.UserId);
        registration.HasOne<AppUser>().WithMany().HasForeignKey(r => r.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        registration.HasIndex(r => r.TransactionId).IsUnique();
        registration.Property(r => r.Type).HasConversion<string>();
        // Two admins cannot both finalize the same pending payment.
        registration.Property(r => r.Status).HasConversion<string>().IsConcurrencyToken();

        // One tournament for this site. The admin supplies payment details before opening.
        var created = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
        var tournamentId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        builder.Entity<Tournament>().HasData(new Tournament
        {
            Id = tournamentId, Name = "4v4 Football", IsActive = true,
            CreatedAt = created, UpdatedAt = created
        });
        builder.Entity<TournamentSettings>().HasData(new TournamentSettings
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), TournamentId = tournamentId,
            CreatedAt = created, UpdatedAt = created
        });
        foreach (var (id, slug, title) in new[] {
            (3, "about", "About"), (4, "tournament-details", "Tournament Details"), (5, "rules", "Rules") })
        {
            builder.Entity<ContentPage>().HasData(new ContentPage
            {
                Id = Guid.Parse($"00000000-0000-0000-0000-{id:D12}"), Slug = slug, Title = title,
                CreatedAt = created, UpdatedAt = created
            });
        }
    }
}
