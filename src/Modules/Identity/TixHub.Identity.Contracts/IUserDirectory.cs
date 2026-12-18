namespace TixHub.Identity.Contracts;

/// <summary>What other modules may ask Identity about users.</summary>
public interface IUserDirectory
{
    Task<UserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserInfo>> FindByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

public sealed record UserInfo(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles);
