using Microsoft.EntityFrameworkCore;
using TixHub.Identity.Contracts;

namespace TixHub.Identity.Data;

internal sealed class UserDirectory(IdentityDb db) : IUserDirectory
{
    public async Task<UserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToUpperInvariant();
        return await Project(db.Users.Where(u => u.NormalizedEmail == normalized)).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserInfo>> FindByIdsAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await Project(db.Users.Where(u => ids.Contains(u.Id))).ToListAsync(cancellationToken);

    private IQueryable<UserInfo> Project(IQueryable<User> users) =>
        users.AsNoTracking().Select(u => new UserInfo(
            u.Id,
            u.Email!,
            u.FullName,
            db.UserRoles
                .Where(ur => ur.UserId == u.Id)
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!)
                .ToList()));
}
