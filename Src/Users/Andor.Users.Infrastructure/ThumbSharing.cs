using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Application;
using Andor.Users.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Users.Infrastructure;

/// <summary>Whether the user's thumbnail is public. No row means it is not.</summary>
public sealed class AvatarSharing
{
    public Guid UserId { get; set; }

    public bool PublicThumb { get; set; }
}

/// <summary>How many searches by e-mail the user has used.</summary>
public sealed class ThumbSearchCount
{
    public Guid UserId { get; set; }

    public int Used { get; set; }
}

public sealed class AvatarSharingConfig : IEntityTypeConfiguration<AvatarSharing>
{
    public void Configure(EntityTypeBuilder<AvatarSharing> entity)
    {
        _ = entity.ToTable(nameof(AvatarSharing), "Users");
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.UserId).ValueGeneratedNever();
    }
}

public sealed class ThumbSearchCountConfig : IEntityTypeConfiguration<ThumbSearchCount>
{
    public void Configure(EntityTypeBuilder<ThumbSearchCount> entity)
    {
        _ = entity.ToTable(nameof(ThumbSearchCount), "Users");
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.UserId).ValueGeneratedNever();
        // parallel searches cannot both take the same one
        _ = entity.Property(x => x.Used).IsConcurrencyToken();
    }
}

public sealed class ThumbSharingStore(UserContext context) : IThumbSharingStore
{
    public Task<bool> IsPublicAsync(Guid userId, CancellationToken cancellationToken)
        => context.Set<AvatarSharing>().AnyAsync(x => x.UserId == userId && x.PublicThumb, cancellationToken);

    public async Task SetPublicAsync(Guid userId, bool publicThumb, CancellationToken cancellationToken)
    {
        var sharing = await context.Set<AvatarSharing>().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (sharing is null)
        {
            sharing = new AvatarSharing { UserId = userId };
            _ = context.Add(sharing);
        }

        sharing.PublicThumb = publicThumb;
        _ = await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid?> FindUserByEmailAsync(string email, CancellationToken cancellationToken)
    {
        Email wanted = email;
        var user = await context.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Email == wanted, cancellationToken);
        return user is null ? null : user.Id.Value;
    }

    public async Task<bool> TrySpendSearchAsync(Guid userId, int limit, CancellationToken cancellationToken)
    {
        var count = await context.Set<ThumbSearchCount>().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (count is null)
        {
            count = new ThumbSearchCount { UserId = userId };
            _ = context.Add(count);
        }

        if (count.Used >= limit)
        {
            return false;
        }

        count.Used++;
        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // another search got there first: this one is refused rather than given for free
            context.Entry(count).State = EntityState.Detached;
            return false;
        }
    }
}
