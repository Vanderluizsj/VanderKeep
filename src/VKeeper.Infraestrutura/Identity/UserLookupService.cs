using Microsoft.EntityFrameworkCore;
using VKeeper.Aplicacao.Comum;
using VKeeper.Dominio.Entidades;
using VKeeper.Infraestrutura.Persistencia;

namespace VKeeper.Infraestrutura.Identity;

public sealed class UserLookupService : IUserLookupService
{
    private readonly VKeeperDbContext _dbContext;

    public UserLookupService(VKeeperDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<UserSummaryDto?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NoteCollaborator.NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return null;
        }

        return await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.NormalizedEmail == normalizedEmail)
            .Select(u => new UserSummaryDto(
                u.Id,
                u.Email ?? string.Empty,
                string.IsNullOrWhiteSpace(u.DisplayName) ? (u.Email ?? "Usuário") : u.DisplayName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UserSummaryDto?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        return await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserSummaryDto(
                u.Id,
                u.Email ?? string.Empty,
                string.IsNullOrWhiteSpace(u.DisplayName) ? (u.Email ?? "Usuário") : u.DisplayName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetByIdsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds is null || userIds.Count == 0)
        {
            return new Dictionary<Guid, UserSummaryDto>();
        }

        var distinctIds = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, UserSummaryDto>();
        }

        var users = await _dbContext.Users
            .AsNoTracking()
            .Where(u => distinctIds.Contains(u.Id))
            .Select(u => new UserSummaryDto(
                u.Id,
                u.Email ?? string.Empty,
                string.IsNullOrWhiteSpace(u.DisplayName) ? (u.Email ?? "Usuário") : u.DisplayName))
            .ToListAsync(cancellationToken);

        return users.ToDictionary(u => u.Id);
    }
}
