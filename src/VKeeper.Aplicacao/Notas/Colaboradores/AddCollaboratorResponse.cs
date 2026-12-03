namespace VKeeper.Aplicacao.Notas.Colaboradores;

public sealed record AddCollaboratorResponse(
    Guid CollaboratorId,
    bool EmailSent,
    bool RecipientHasAccount);
