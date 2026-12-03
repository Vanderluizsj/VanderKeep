namespace VKeeper.Aplicacao.Notas.Colaboradores;

public sealed record AddCollaboratorRequest(Guid NoteId, string Email);
