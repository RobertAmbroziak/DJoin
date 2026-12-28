using Microsoft.EntityFrameworkCore;

namespace DJoin.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<PartySession> Sessions => Set<PartySession>();
    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<QueueItem> QueueItems => Set<QueueItem>();
    public DbSet<Vote> Votes => Set<Vote>();
    public DbSet<PushSub> PushSubs => Set<PushSub>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PartySession>().HasIndex(x => x.Code).IsUnique();

        b.Entity<Participant>().HasIndex(x => x.Token).IsUnique();
        b.Entity<Participant>()
            .HasOne(x => x.Session).WithMany(x => x.Participants)
            .HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<QueueItem>()
            .HasOne(x => x.Session).WithMany(x => x.Items)
            .HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<QueueItem>()
            .HasOne(x => x.AddedBy).WithMany()
            .HasForeignKey(x => x.AddedById).OnDelete(DeleteBehavior.NoAction);
        b.Entity<QueueItem>().HasIndex(x => new { x.SessionId, x.Status });

        b.Entity<Vote>()
            .HasOne(x => x.QueueItem).WithMany(x => x.Votes)
            .HasForeignKey(x => x.QueueItemId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Vote>()
            .HasOne(x => x.Participant).WithMany()
            .HasForeignKey(x => x.ParticipantId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Vote>().HasIndex(x => new { x.QueueItemId, x.ParticipantId }).IsUnique();

        b.Entity<PushSub>()
            .HasOne(x => x.Participant).WithMany()
            .HasForeignKey(x => x.ParticipantId).OnDelete(DeleteBehavior.Cascade);
    }
}

