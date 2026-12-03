namespace VKeeper.Aplicacao.Notas.Colaboradores;

public sealed record NoteCollaboratorDto(
    Guid Id,
    Guid? UserId,
    string Email,
    string? DisplayName,
    bool IsPending,
    DateTime CreatedAtUtc);
