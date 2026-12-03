namespace VKeeper.Aplicacao.Notas.Colaboradores;

public enum InvitationResolutionStatus
{
    NotFound = 0,
    ReadyToOpen = 1,
    RequiresLogin = 2,
    RequiresRegistration = 3,
    WrongAccount = 4
}

public sealed record ResolveInvitationDto(
    InvitationResolutionStatus Status,
    Guid? NoteId = null,
    string? InvitedEmail = null,
    string? CurrentUserEmail = null);
