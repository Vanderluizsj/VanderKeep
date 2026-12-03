using System.ComponentModel.DataAnnotations;
using VKeeper.Aplicacao.Categorias.ListarCategorias;
using VKeeper.Dominio.Entidades;
using VKeeper.Dominio.Enums;

namespace VKeeper.Web.ViewModels.Notes;

public sealed class ChecklistItemFormViewModel
{
    [StringLength(NoteChecklistItem.MaxTextLength, ErrorMessage = "Cada item da lista deve ter no máximo {1} caracteres.")]
    public string? Text { get; set; }

    public bool IsChecked { get; set; }
}

public sealed class CreateNoteViewModel
{
    [Required(ErrorMessage = "O título da nota é obrigatório.")]
    [StringLength(Note.MaxTitleLength, ErrorMessage = "O título da nota deve ter no máximo {1} caracteres.")]
    [Display(Name = "Título")]
    public string Title { get; set; } = string.Empty;

    [EnumDataType(typeof(NoteType), ErrorMessage = "Selecione um tipo de nota válido.")]
    [Display(Name = "Tipo de nota")]
    public NoteType Type { get; set; } = NoteType.Text;

    [StringLength(Note.MaxDescriptionLength, ErrorMessage = "A descrição da nota deve ter no máximo {1} caracteres.")]
    [Display(Name = "Descrição")]
    public string? Description { get; set; }

    public List<ChecklistItemFormViewModel> ChecklistItems { get; set; } = [];

    [Required(ErrorMessage = "A prioridade é obrigatória.")]
    [EnumDataType(typeof(NotePriority), ErrorMessage = "Selecione uma prioridade válida.")]
    [Display(Name = "Prioridade")]
    public NotePriority Priority { get; set; } = NotePriority.Medium;

    [EnumDataType(typeof(NoteColor), ErrorMessage = "Selecione uma cor válida.")]
    [Display(Name = "Cor do cartão")]
    public NoteColor Color { get; set; } = NoteColor.Default;

    [EnumDataType(typeof(NoteBackgroundPattern), ErrorMessage = "Selecione um padrão de fundo válido.")]
    [Display(Name = "Padrão de fundo")]
    public NoteBackgroundPattern BackgroundPattern { get; set; } = NoteBackgroundPattern.None;

    [Display(Name = "Categorias")]
    public List<Guid> SelectedCategoryIds { get; set; } = [];

    public IReadOnlyList<CategoryListItemDto> AvailableCategories { get; set; } =
        Array.Empty<CategoryListItemDto>();
}

public sealed class EditNoteViewModel
{
    public Guid Id { get; set; }

    public bool IsOwner { get; set; } = true;

    public string? OwnerDisplayName { get; set; }

    [Required(ErrorMessage = "O título da nota é obrigatório.")]
    [StringLength(Note.MaxTitleLength, ErrorMessage = "O título da nota deve ter no máximo {1} caracteres.")]
    [Display(Name = "Título")]
    public string Title { get; set; } = string.Empty;

    [EnumDataType(typeof(NoteType), ErrorMessage = "Selecione um tipo de nota válido.")]
    [Display(Name = "Tipo de nota")]
    public NoteType Type { get; set; } = NoteType.Text;

    [StringLength(Note.MaxDescriptionLength, ErrorMessage = "A descrição da nota deve ter no máximo {1} caracteres.")]
    [Display(Name = "Descrição")]
    public string? Description { get; set; }

    public List<ChecklistItemFormViewModel> ChecklistItems { get; set; } = [];

    [Required(ErrorMessage = "A prioridade é obrigatória.")]
    [EnumDataType(typeof(NotePriority), ErrorMessage = "Selecione uma prioridade válida.")]
    [Display(Name = "Prioridade")]
    public NotePriority Priority { get; set; } = NotePriority.Medium;

    [EnumDataType(typeof(NoteColor), ErrorMessage = "Selecione uma cor válida.")]
    [Display(Name = "Cor do cartão")]
    public NoteColor Color { get; set; } = NoteColor.Default;

    [EnumDataType(typeof(NoteBackgroundPattern), ErrorMessage = "Selecione um padrão de fundo válido.")]
    [Display(Name = "Padrão de fundo")]
    public NoteBackgroundPattern BackgroundPattern { get; set; } = NoteBackgroundPattern.None;

    [Display(Name = "Categorias")]
    public List<Guid> SelectedCategoryIds { get; set; } = [];

    public IReadOnlyList<CategoryListItemDto> AvailableCategories { get; set; } =
        Array.Empty<CategoryListItemDto>();
}

public sealed class ToggleChecklistItemViewModel
{
    [Required]
    public Guid NoteId { get; set; }

    [Required]
    public Guid ItemId { get; set; }

    public bool IsChecked { get; set; }
}

public sealed class AddCollaboratorViewModel
{
    [Required(ErrorMessage = "Informe o e-mail do colaborador.")]
    [EmailAddress(ErrorMessage = "Informe um endereço de e-mail válido.")]
    [StringLength(NoteCollaborator.MaxEmailLength, ErrorMessage = "O e-mail não pode ultrapassar {1} caracteres.")]
    [Display(Name = "E-mail do colaborador")]
    public string Email { get; set; } = string.Empty;
}
