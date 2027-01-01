using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

public class AppUser : IdentityUser<Guid>
{
    public Guid CounterCupId { get; set; }
    // Rotated when a scoring account is reset or disabled, invalidating older sessions.
    public Guid? ScoringSession { get; set; }
}

public class AuditEntry
{
    public Guid CupId { get; set; }
    public long Id { get; set; }
    public Guid Actor { get; set; }
    public string Action { get; set; } = "";
    public DateTime At { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options, IHttpContextAccessor? accessor = null)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public Guid CupId { get; set; }
    public DbSet<LedgerLine> Ledger => Set<LedgerLine>();
    public DbSet<Bulletin> Bulletins => Set<Bulletin>();
    public DbSet<FanVote> Votes => Set<FanVote>();
    public DbSet<InboxRead> Reads => Set<InboxRead>();
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Commit the log with the change. Never log bodies, credentials or query strings.
        foreach (var entry in ChangeTracker.Entries<Fixture>().Where(e => e.State == EntityState.Modified &&
            e.Entity.StartedAt == null && (e.Property(f => f.Kickoff).IsModified || e.Property(f => f.Venue).IsModified)).ToArray())
        {
            var f = entry.Entity;
            Bulletins.Add(new Bulletin { Kind = "Schedule", SeasonId = f.TournamentId, Home = f.HomeId, Away = f.AwayId,
                Text = $"Fixture changed to {f.Kickoff.AddMinutes(330):dd MMM yyyy, h:mm tt} IST at {f.Venue}." });
        }
        foreach (var entry in ChangeTracker.Entries<ICupRow>())
        {
            if (entry.State == EntityState.Added) entry.Entity.CupId = CupId;
            else if (entry.Entity.CupId != CupId && entry.State != EntityState.Unchanged)
                throw new InvalidOperationException("Tournament mismatch.");
        }
        var ctx = accessor?.HttpContext;
        if (ctx != null && ctx.User.IsInRole("Admin") && !HttpMethods.IsGet(ctx.Request.Method)
            && ctx.Items["audit"] == null && Guid.TryParse(ctx.User.FindFirst("sub")?.Value, out var actor))
        {
            ctx.Items["audit"] = true;
            Audit.Add(new AuditEntry { CupId = CupId, Actor = actor, At = DateTime.UtcNow,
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
        builder.Entity<PlayerProfile>().HasIndex(x => new { x.CupId, x.UserId }).IsUnique();
        builder.Entity<PlayerProfile>().HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId);
        builder.Entity<OwnerProfile>().HasIndex(x => new { x.CupId, x.UserId }).IsUnique();
        builder.Entity<OwnerProfile>().HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId);
        builder.Entity<Franchise>().HasIndex(x => new { x.CupId, x.OwnerUserId }).IsUnique();
        builder.Entity<Franchise>().HasOne<AppUser>().WithMany().HasForeignKey(f => f.OwnerUserId);
        builder.Entity<Tournament>().Property(t => t.Calendar).HasConversion(
            value => System.Text.Json.JsonSerializer.Serialize(value, (System.Text.Json.JsonSerializerOptions?)null),
            json => System.Text.Json.JsonSerializer.Deserialize<FixtureCalendar>(json, (System.Text.Json.JsonSerializerOptions?)null));
        builder.Entity<TournamentSettings>().HasOne<Tournament>().WithOne()
            .HasForeignKey<TournamentSettings>(s => s.TournamentId);
        builder.Entity<ContentPage>().HasIndex(p => p.Slug).IsUnique();

        builder.Entity<AuctionLot>().HasIndex(l => l.ClosedAt);
        builder.Entity<AuctionBid>().HasQueryFilter(b => b.Franchise.CupId == CupId);
        builder.Entity<AuctionBid>().HasIndex(b => new { b.AuctionLotId, b.Amount }).IsUnique();
        builder.Entity<MatchEvent>().Property(e => e.Action).HasConversion<string>();
        builder.Entity<MatchEvent>().HasIndex(e => new { e.FixtureId, e.RecordedAt });
        var fixtures = builder.Entity<Fixture>();
        builder.Entity<Tournament>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<TournamentSettings>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<PlayerProfile>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<OwnerProfile>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<Registration>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<Franchise>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<Fixture>().HasQueryFilter(x => x.CupId == CupId && !x.Archived);
        builder.Entity<AuctionLot>().HasQueryFilter(x => x.CupId == CupId && !x.Archived);
        builder.Entity<LedgerLine>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<Bulletin>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<FanVote>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<InboxRead>().HasQueryFilter(x => x.CupId == CupId);
        builder.Entity<LedgerLine>().HasIndex(x => new { x.CupId, x.RequestId }).IsUnique();
        builder.Entity<Bulletin>().HasIndex(x => new { x.CupId, x.SeasonId, x.Created });
        builder.Entity<FanVote>().HasIndex(x => new { x.SeasonId, x.PlayerId });
        builder.Entity<FanVote>().HasIndex(x => new { x.SeasonId, x.UserId }).IsUnique();
        builder.Entity<InboxRead>().HasIndex(x => new { x.CupId, x.UserId }).IsUnique();
        builder.Entity<Tournament>().HasIndex(x => x.CupId);
        builder.Entity<TournamentSettings>().HasIndex(x => x.CupId).IsUnique();
        fixtures.HasOne(f => f.Home).WithMany().HasForeignKey(f => f.HomeId).OnDelete(DeleteBehavior.Restrict);
        fixtures.HasOne(f => f.Away).WithMany().HasForeignKey(f => f.AwayId).OnDelete(DeleteBehavior.Restrict);
        // A league pairing can meet again in the knockout rounds.
        fixtures.Property(f => f.Stage).HasMaxLength(16).HasDefaultValue(Stages.League);
        fixtures.HasIndex(f => new { f.TournamentId, f.Stage, f.HomeId, f.AwayId }).IsUnique();
        fixtures.HasIndex(f => f.Kickoff);
        var players = builder.Entity<PlayerProfile>();
        players.HasIndex(p => new { p.CupId, p.AuctionNumber }).IsUnique();
        players.HasOne<Franchise>().WithMany().HasForeignKey(p => p.FranchiseId);
        players.Property(p => p.FranchiseId).IsConcurrencyToken();
        // PostgreSQL fills numbers for existing players and assigns future numbers atomically.
        if (Database.IsNpgsql())
            players.Property(p => p.AuctionNumber).UseIdentityByDefaultColumn();

        var registration = builder.Entity<Registration>();
        registration.HasIndex(x => new { x.CupId, x.UserId }).IsUnique();
        registration.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId);
        registration.HasOne<AppUser>().WithMany().HasForeignKey(r => r.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        registration.HasIndex(r => new { r.CupId, r.TransactionId }).IsUnique();
        registration.Property(r => r.Type).HasConversion<string>();
        // Two admins cannot both finalize the same pending payment.
        registration.Property(r => r.Status).HasConversion<string>().IsConcurrencyToken();

        // Existing rows use the original competition at the root URL.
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
