using FluentValidation;

namespace VKeeper.Aplicacao.Notas.ReordenarNotas;

public sealed class ReorderNotesValidator : AbstractValidator<ReorderNotesRequest>
{
    public const int MaxBatchSize = 100;

    public ReorderNotesValidator()
    {
        RuleFor(x => x.OrderedNoteIds)
            .NotNull()
            .WithMessage("Informe a lista de notas para reordenar.")
            .Must(ids => ids is not null && ids.Count > 0)
            .WithMessage("Informe ao menos uma nota para reordenar.")
            .Must(ids => ids is null || ids.Count <= MaxBatchSize)
            .WithMessage($"É possível reordenar no máximo {MaxBatchSize} notas por vez.")
            .Must(ids => ids is null || ids.All(id => id != Guid.Empty))
            .WithMessage("Uma ou mais notas informadas são inválidas.")
            .Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
            .WithMessage("A lista de ordenação não pode conter notas duplicadas.");

        RuleFor(x => x)
            .Must(x => !(x.IsArchivedView && x.IsPinnedGroup))
            .WithMessage("Notas arquivadas não pertencem ao grupo de notas fixadas.");
    }
}
