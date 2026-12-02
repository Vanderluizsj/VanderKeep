using FluentValidation;
using VKeeper.Dominio.Entidades;

namespace VKeeper.Aplicacao.Notas.AtualizarNota;

public sealed class UpdateNoteValidator : AbstractValidator<UpdateNoteRequest>
{
    public UpdateNoteValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty()
            .WithMessage("A nota informada é inválida.");

        RuleFor(x => x.Title)
            .Must(title => !string.IsNullOrWhiteSpace(title))
            .WithMessage("O título da nota é obrigatório.")
            .Must(title => string.IsNullOrWhiteSpace(title) || title.Trim().Length <= Note.MaxTitleLength)
            .WithMessage($"O título da nota deve ter no máximo {Note.MaxTitleLength} caracteres.");

        RuleFor(x => x.Description)
            .Must(description => string.IsNullOrWhiteSpace(description) || description.Trim().Length <= Note.MaxDescriptionLength)
            .WithMessage($"A descrição da nota deve ter no máximo {Note.MaxDescriptionLength} caracteres.")
            .When(x => x.Type == Dominio.Enums.NoteType.Text);

        RuleFor(x => x.Priority)
            .IsInEnum()
            .WithMessage("Selecione uma prioridade válida.");

        RuleFor(x => x.Color)
            .IsInEnum()
            .WithMessage("Selecione uma cor válida.");

        RuleFor(x => x.BackgroundPattern)
            .IsInEnum()
            .WithMessage("Selecione um padrão de fundo válido.");

        RuleFor(x => x.Type)
            .IsInEnum()
            .WithMessage("Selecione um tipo de nota válido.");

        RuleFor(x => x.ChecklistItems)
            .Must(items => items is null || items.Count(i => i is not null && !string.IsNullOrWhiteSpace(i.Text)) <= Note.MaxChecklistItems)
            .WithMessage($"A lista pode ter no máximo {Note.MaxChecklistItems} itens.")
            .Must(items => items is null || items.All(i => i is null || string.IsNullOrWhiteSpace(i.Text) || i.Text.Trim().Length <= NoteChecklistItem.MaxTextLength))
            .WithMessage($"Cada item da lista deve ter no máximo {NoteChecklistItem.MaxTextLength} caracteres.")
            .When(x => x.Type == Dominio.Enums.NoteType.Checklist);

        RuleFor(x => x.CategoryIds)
            .Must(ids => ids is null || ids.All(id => id != Guid.Empty))
            .WithMessage("Uma ou mais categorias selecionadas são inválidas.");
    }
}
