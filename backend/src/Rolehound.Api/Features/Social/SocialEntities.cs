using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rolehound.Api.Features.Accounts;
using Rolehound.Api.Features.Jobs;

namespace Rolehound.Api.Features.Social;

/// <summary>
/// What a person shows to other Rolehound users who are not their friends. Everything starts
/// hidden. Seen only inside the app, by signed-in users; never on the open internet.
/// </summary>
public sealed class PublicProfile
{
    public Guid UserId { get; init; }

    public bool ShowName { get; set; }

    public bool ShowHeadline { get; set; }

    public bool ShowLocation { get; set; }

    public bool ShowSkills { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A friendship: asked by one person, accepted by the other. Pending until <see cref="AcceptedAt"/>.
/// Declining, cancelling and unfriending delete the row. One row per pair, whoever asked.
/// </summary>
public sealed class Friendship
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid RequesterId { get; init; }

    public Guid AddresseeId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? AcceptedAt { get; set; }
}

/// <summary>A message between two friends: text, a job, or both.</summary>
public sealed class DirectMessage
{
    public const int MaxBody = 2_000;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid SenderId { get; init; }

    public Guid RecipientId { get; init; }

    public string Body { get; init; } = string.Empty;

    /// <summary>A job shared in the message. The recipient can open it while the message exists.</summary>
    public Guid? JobId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ReadAt { get; set; }
}

internal sealed class PublicProfileConfiguration : IEntityTypeConfiguration<PublicProfile>
{
    public void Configure(EntityTypeBuilder<PublicProfile> builder)
    {
        builder.ToTable("public_profiles");
        builder.HasKey(p => p.UserId);
        builder.HasOne<User>().WithOne().HasForeignKey<PublicProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class FriendshipConfiguration : IEntityTypeConfiguration<Friendship>
{
    public void Configure(EntityTypeBuilder<Friendship> builder)
    {
        builder.ToTable("friendships", t => t.HasCheckConstraint("ck_friendships_not_self", "requester_id <> addressee_id"));
        builder.HasKey(f => f.Id);
        builder.HasIndex(f => new { f.RequesterId, f.AddresseeId }).IsUnique();
        builder.HasIndex(f => f.AddresseeId);
        builder.HasOne<User>().WithMany().HasForeignKey(f => f.RequesterId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(f => f.AddresseeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DirectMessageConfiguration : IEntityTypeConfiguration<DirectMessage>
{
    public void Configure(EntityTypeBuilder<DirectMessage> builder)
    {
        builder.ToTable("direct_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Body).HasMaxLength(DirectMessage.MaxBody);
        builder.HasIndex(m => new { m.SenderId, m.RecipientId, m.CreatedAt });
        builder.HasIndex(m => new { m.RecipientId, m.ReadAt });
        builder.HasIndex(m => m.JobId);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.RecipientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Job>().WithMany().HasForeignKey(m => m.JobId).OnDelete(DeleteBehavior.SetNull);
    }
}
