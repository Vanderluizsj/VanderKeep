using System.Net.Mail;
using FluentValidation;
using VKeeper.Dominio.Entidades;

namespace VKeeper.Aplicacao.Notas.Colaboradores;

public sealed class AddCollaboratorValidator : AbstractValidator<AddCollaboratorRequest>
{
    public AddCollaboratorValidator()
    {
        RuleFor(x => x.NoteId)
            .NotEmpty()
            .WithMessage("Identificador da nota inválido.");

        RuleFor(x => x.Email)
            .NotEmpty()
            .WithMessage("Informe o e-mail do colaborador.")
            .Must(email => !string.IsNullOrWhiteSpace(email))
            .WithMessage("Informe o e-mail do colaborador.")
            .Must(email => email is null || email.Trim().Length <= NoteCollaborator.MaxEmailLength)
            .WithMessage($"O e-mail não pode ultrapassar {NoteCollaborator.MaxEmailLength} caracteres.")
            .Must(email => email is null || (!email.Contains('\r') && !email.Contains('\n') && !email.Trim().Any(char.IsWhiteSpace)))
            .WithMessage("Informe um e-mail válido.")
            .Must(IsValidEmailFormat)
            .WithMessage("Informe um endereço de e-mail válido.");
    }

    private static bool IsValidEmailFormat(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        if (trimmed.IndexOfAny([',', ';', '<', '>', '"', '(', ')']) >= 0)
        {
            return false;
        }

        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex >= trimmed.Length - 1)
        {
            return false;
        }

        var domain = trimmed[(atIndex + 1)..];
        var dotIndex = domain.IndexOf('.');
        if (dotIndex <= 0 || dotIndex >= domain.Length - 1 || domain.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var parsed) &&
               string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
    }
}
