namespace VKeeper.Aplicacao.Comum;

public sealed record UserSummaryDto(Guid Id, string Email, string DisplayName);

public interface IUserLookupService
{
    Task<UserSummaryDto?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<UserSummaryDto?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetByIdsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default);
}
