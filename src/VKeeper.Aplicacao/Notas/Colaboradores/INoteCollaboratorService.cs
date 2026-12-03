using VKeeper.Aplicacao.Comum;

namespace VKeeper.Aplicacao.Notas.Colaboradores;

public interface INoteCollaboratorService
{
    Task<Result<AddCollaboratorResponse>> AddCollaboratorAsync(
        AddCollaboratorRequest request,
        Func<string, string?> buildInviteUrl,
        CancellationToken cancellationToken = default);

    Task<Result> RemoveCollaboratorAsync(
        Guid noteId,
        Guid collaboratorId,
        CancellationToken cancellationToken = default);

    Task<Result> LeaveSharedNoteAsync(
        Guid noteId,
        CancellationToken cancellationToken = default);

    Task<int> LinkPendingInvitationsAsync(
        Guid userId,
        string email,
        CancellationToken cancellationToken = default);

    Task<Result<ResolveInvitationDto>> ResolveInvitationAsync(
        string token,
        CancellationToken cancellationToken = default);
}
