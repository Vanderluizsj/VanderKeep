using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using VKeeper.Aplicacao.Categorias;
using VKeeper.Aplicacao.Categorias.ListarCategorias;
using VKeeper.Aplicacao.Comum;
using VKeeper.Aplicacao.Notas;
using VKeeper.Aplicacao.Notas.AtualizarNota;
using VKeeper.Aplicacao.Notas.Colaboradores;
using VKeeper.Aplicacao.Notas.CriarNota;
using VKeeper.Aplicacao.Notas.ListarNotas;
using VKeeper.Aplicacao.Notas.ReordenarNotas;
using VKeeper.Dominio.Enums;
using VKeeper.Infraestrutura.Servicos;
using VKeeper.Web.Servicos;
using VKeeper.Web.ViewModels.Notes;

namespace VKeeper.Web.Controllers;

[Authorize]
public sealed class NotesController : Controller
{
    private const int DefaultPageSize = 12;

    private readonly INoteService _noteService;
    private readonly INoteCollaboratorService _collaboratorService;
    private readonly ICategoryService _categoryService;
    private readonly EmailSettings _emailSettings;
    private readonly ILogger<NotesController> _logger;

    public NotesController(
        INoteService noteService,
        INoteCollaboratorService collaboratorService,
        ICategoryService categoryService,
        IOptions<EmailSettings> emailSettings,
        ILogger<NotesController> logger)
    {
        _noteService = noteService;
        _collaboratorService = collaboratorService;
        _categoryService = categoryService;
        _emailSettings = emailSettings.Value;
        _logger = logger;
    }

    [HttpGet]
    public Task<IActionResult> Index(
        string? searchTerm,
        Guid? categoryId,
        NotePriority? priority,
        NoteSortBy sortBy = NoteSortBy.ManualOrder,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        return BuildNotesListViewAsync(
            isArchived: false,
            searchTerm,
            categoryId,
            priority,
            sortBy,
            page,
            cancellationToken);
    }

    [HttpGet]
    public Task<IActionResult> Archived(
        string? searchTerm,
        Guid? categoryId,
        NotePriority? priority,
        NoteSortBy sortBy = NoteSortBy.ManualOrder,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        return BuildNotesListViewAsync(
            isArchived: true,
            searchTerm,
            categoryId,
            priority,
            sortBy,
            page,
            cancellationToken);
    }

    [HttpGet]
    public async Task<IActionResult> Shared(
        string? searchTerm,
        NotePriority? priority,
        NoteSortBy sortBy = NoteSortBy.UpdatedAtDesc,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        var safePage = Math.Max(1, page);
        var effectiveSort = sortBy == NoteSortBy.ManualOrder ? NoteSortBy.UpdatedAtDesc : sortBy;

        var sharedResult = await _noteService.ListSharedAsync(
            new ListSharedNotesQuery(
                SearchTerm: searchTerm,
                Priority: priority,
                SortBy: effectiveSort,
                PageNumber: safePage,
                PageSize: DefaultPageSize),
            cancellationToken);

        if (sharedResult.IsFailure)
        {
            return MapFailure(sharedResult);
        }

        var viewModel = new NoteListViewModel
        {
            IsArchivedView = false,
            IsSharedView = true,
            Filter = new NoteFilterViewModel
            {
                SearchTerm = searchTerm?.Trim(),
                Priority = priority,
                SortBy = effectiveSort,
                DefaultSortBy = NoteSortBy.UpdatedAtDesc,
                Page = sharedResult.Value.PageNumber
            },
            Notes = sharedResult.Value
        };

        return View(nameof(Shared), viewModel);
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var result = await _noteService.GetByIdAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        var note = result.Value;
        return View(new NoteDetailsViewModel
        {
            Id = note.Id,
            Title = note.Title,
            Description = note.Description,
            Type = note.Type,
            Priority = note.Priority,
            Color = note.Color,
            BackgroundPattern = note.BackgroundPattern,
            IsPinned = note.IsPinned,
            IsArchived = note.IsArchived,
            IsOwner = note.IsOwner,
            OwnerDisplayName = note.OwnerDisplayName,
            CreatedAtUtc = note.CreatedAtUtc,
            UpdatedAtUtc = note.UpdatedAtUtc,
            Categories = note.Categories,
            ChecklistItems = note.ChecklistItems ?? Array.Empty<NoteChecklistItemDto>(),
            Collaborators = note.Collaborators ?? Array.Empty<NoteCollaboratorDto>()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(
        Guid? categoryId = null,
        NoteType type = NoteType.Text,
        CancellationToken cancellationToken = default)
    {
        var safeType = Enum.IsDefined(type) ? type : NoteType.Text;
        var categories = await LoadAvailableCategoriesAsync(cancellationToken);
        var preselectedCategories = categoryId.HasValue && categories.Any(c => c.Id == categoryId.Value)
            ? new List<Guid> { categoryId.Value }
            : new List<Guid>();

        return View(new CreateNoteViewModel
        {
            Type = safeType,
            Priority = NotePriority.Medium,
            Color = NoteColor.Default,
            BackgroundPattern = NoteBackgroundPattern.None,
            SelectedCategoryIds = preselectedCategories,
            ChecklistItems = [new ChecklistItemFormViewModel()],
            AvailableCategories = categories
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateNoteViewModel model, CancellationToken cancellationToken)
    {
        ClearInactiveNoteTypeModelState(model.Type);

        if (!ModelState.IsValid)
        {
            EnsureAtLeastOneChecklistRow(model.ChecklistItems);
            model.AvailableCategories = await LoadAvailableCategoriesAsync(cancellationToken);
            return View(model);
        }

        var checklistInputs = model.Type == NoteType.Checklist
            ? MapChecklistInputs(model.ChecklistItems)
            : Array.Empty<ChecklistItemInput>();

        var result = await _noteService.CreateAsync(
            new CreateNoteRequest(
                model.Title,
                model.Type == NoteType.Checklist ? null : model.Description,
                model.Priority,
                model.SelectedCategoryIds,
                model.Color,
                model.BackgroundPattern,
                model.Type,
                checklistInputs),
            cancellationToken);

        if (result.IsFailure)
        {
            if (result.ErrorType is ErrorType.Validation or ErrorType.Conflict)
            {
                AddErrorsToModelState(result);
                EnsureAtLeastOneChecklistRow(model.ChecklistItems);
                model.AvailableCategories = await LoadAvailableCategoriesAsync(cancellationToken);
                return View(model);
            }

            return MapFailure(result);
        }

        _logger.LogInformation("Note created. NoteId: {NoteId}", result.Value);
        TempData["SuccessMessage"] = model.Type == NoteType.Checklist
            ? "Lista criada com sucesso."
            : "Nota criada com sucesso.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var result = await _noteService.GetByIdAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        var note = result.Value;
        var categories = note.IsOwner
            ? await LoadAvailableCategoriesAsync(cancellationToken)
            : Array.Empty<CategoryListItemDto>();
        var checklistItems = (note.ChecklistItems ?? Array.Empty<NoteChecklistItemDto>())
            .OrderBy(i => i.SortOrder)
            .Select(i => new ChecklistItemFormViewModel
            {
                Text = i.Text,
                IsChecked = i.IsChecked
            })
            .ToList();
        EnsureAtLeastOneChecklistRow(checklistItems);

        return View(new EditNoteViewModel
        {
            Id = note.Id,
            IsOwner = note.IsOwner,
            OwnerDisplayName = note.OwnerDisplayName,
            Title = note.Title,
            Type = note.Type,
            Description = note.Description,
            Priority = note.Priority,
            Color = note.Color,
            BackgroundPattern = note.BackgroundPattern,
            ChecklistItems = checklistItems,
            SelectedCategoryIds = note.IsOwner ? note.Categories.Select(c => c.Id).ToList() : [],
            AvailableCategories = categories
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, EditNoteViewModel model, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            return NotFound();
        }

        if (id != model.Id)
        {
            return BadRequest();
        }

        ClearInactiveNoteTypeModelState(model.Type);

        if (!ModelState.IsValid)
        {
            var ownershipError = await PopulateEditOwnershipAndCategoriesAsync(id, model, cancellationToken);
            if (ownershipError is not null)
            {
                return ownershipError;
            }

            EnsureAtLeastOneChecklistRow(model.ChecklistItems);
            return View(model);
        }

        var checklistInputs = model.Type == NoteType.Checklist
            ? MapChecklistInputs(model.ChecklistItems)
            : Array.Empty<ChecklistItemInput>();

        var result = await _noteService.UpdateAsync(
            new UpdateNoteRequest(
                id,
                model.Title,
                model.Type == NoteType.Checklist ? null : model.Description,
                model.Priority,
                model.SelectedCategoryIds,
                model.Color,
                model.BackgroundPattern,
                model.Type,
                checklistInputs),
            cancellationToken);

        if (result.IsFailure)
        {
            if (result.ErrorType is ErrorType.Validation or ErrorType.Conflict)
            {
                var ownershipError = await PopulateEditOwnershipAndCategoriesAsync(id, model, cancellationToken);
                if (ownershipError is not null)
                {
                    return ownershipError;
                }

                AddErrorsToModelState(result);
                EnsureAtLeastOneChecklistRow(model.ChecklistItems);
                return View(model);
            }

            return MapFailure(result);
        }

        _logger.LogInformation("Note updated. NoteId: {NoteId}", id);
        TempData["SuccessMessage"] = "Nota atualizada com sucesso.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> UpdateAppearance(
        Guid id,
        NoteColor? color,
        NoteBackgroundPattern? backgroundPattern,
        string? returnUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || !color.HasValue || !backgroundPattern.HasValue)
        {
            TempData["WarningMessage"] = "Aparência informada é inválida.";
            return RedirectToLocalOrNotes(returnUrl);
        }

        var result = await _noteService.UpdateAppearanceAsync(id, color.Value, backgroundPattern.Value, cancellationToken);
        if (result.IsFailure)
        {
            if (result.ErrorType == ErrorType.Validation)
            {
                TempData["WarningMessage"] = result.Error;
                return RedirectToLocalOrNotes(returnUrl);
            }

            return MapFailure(result);
        }

        TempData["SuccessMessage"] = "Aparência da nota atualizada.";
        return RedirectToLocalOrNotes(returnUrl);
    }

    [HttpPost]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Reorder(
        [FromBody] ReorderNotesViewModel? model,
        CancellationToken cancellationToken = default)
    {
        if (model is null || !ModelState.IsValid)
        {
            return BadRequest(new { error = "Dados de reordenação inválidos." });
        }

        var result = await _noteService.ReorderAsync(
            new ReorderNotesRequest(model.OrderedNoteIds, model.IsPinnedGroup, model.IsArchivedView),
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ErrorType switch
            {
                ErrorType.NotFound => NotFound(new { error = result.Error }),
                ErrorType.Forbidden => Forbid(),
                _ => BadRequest(new { error = result.Error })
            };
        }

        return Ok(new { message = "Ordem das notas salva." });
    }

    [HttpPost]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> ToggleChecklistItem(
        [FromBody] ToggleChecklistItemViewModel? model,
        CancellationToken cancellationToken = default)
    {
        if (model is null || !ModelState.IsValid)
        {
            return BadRequest(new { error = "Dados do item da lista inválidos." });
        }

        var result = await _noteService.ToggleChecklistItemAsync(
            model.NoteId,
            model.ItemId,
            model.IsChecked,
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ErrorType switch
            {
                ErrorType.NotFound => NotFound(new { error = result.Error }),
                ErrorType.Forbidden => Forbid(),
                _ => BadRequest(new { error = result.Error })
            };
        }

        return Ok(new { isChecked = result.Value });
    }

    [HttpPost]
    public async Task<IActionResult> Pin(Guid id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var result = await _noteService.PinAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            if (result.ErrorType == ErrorType.Validation)
            {
                TempData["WarningMessage"] = result.Error;
                return RedirectToLocalOrNotes(returnUrl);
            }

            return MapFailure(result);
        }

        TempData["SuccessMessage"] = "Nota fixada no topo.";
        return RedirectToLocalOrNotes(returnUrl);
    }

    [HttpPost]
    public async Task<IActionResult> Unpin(Guid id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var result = await _noteService.UnpinAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        TempData["InfoMessage"] = "Nota desafixada.";
        return RedirectToLocalOrNotes(returnUrl);
    }

    [HttpPost]
    public async Task<IActionResult> Archive(Guid id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var result = await _noteService.ArchiveAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        _logger.LogInformation("Note archived. NoteId: {NoteId}", id);
        TempData["SuccessMessage"] = "Nota arquivada com sucesso.";
        return RedirectToLocalOrNotes(returnUrl);
    }

    [HttpPost]
    public async Task<IActionResult> Unarchive(Guid id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var result = await _noteService.UnarchiveAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        _logger.LogInformation("Note unarchived. NoteId: {NoteId}", id);
        TempData["SuccessMessage"] = "Nota restaurada para suas notas ativas.";
        return RedirectToLocalOrNotes(returnUrl, defaultAction: nameof(Archived));
    }

    [HttpPost]
    public async Task<IActionResult> MoveToTrash(Guid id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var result = await _noteService.MoveToTrashAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        _logger.LogInformation("Note moved to trash. NoteId: {NoteId}", id);
        TempData["InfoMessage"] = "Nota movida para a lixeira.";
        return RedirectToLocalOrNotes(returnUrl);
    }

    [HttpPost]
    [EnableRateLimiting("CollaboratorInvitePolicy")]
    public async Task<IActionResult> AddCollaborator(
        Guid id,
        AddCollaboratorViewModel model,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            var firstError = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .FirstOrDefault() ?? "Informe um endereço de e-mail válido.";

            TempData["ErrorMessage"] = firstError;
            return RedirectToAction(nameof(Details), new { id });
        }

        var result = await _collaboratorService.AddCollaboratorAsync(
            new AddCollaboratorRequest(id, model.Email),
            token =>
            {
                var url = PublicUrlBuilder.BuildAbsoluteUrl(
                    Url,
                    Request,
                    _emailSettings,
                    nameof(InvitesController.Open),
                    "Invites",
                    new { token });

                if (string.IsNullOrWhiteSpace(url))
                {
                    _logger.LogError("Could not generate absolute invitation URL for NoteId: {NoteId}", id);
                }

                return url;
            },
            cancellationToken);

        if (result.IsFailure)
        {
            if (result.ErrorType is ErrorType.Validation or ErrorType.Conflict)
            {
                TempData["WarningMessage"] = result.Error;
                return RedirectToAction(nameof(Details), new { id });
            }

            return MapFailure(result);
        }

        var response = result.Value;
        if (response.EmailSent)
        {
            _logger.LogInformation(
                "Collaborator added and notified. NoteId: {NoteId}, CollaboratorId: {CollaboratorId}",
                id,
                response.CollaboratorId);
            TempData["SuccessMessage"] = response.RecipientHasAccount
                ? "Colaborador adicionado e notificado por e-mail. A nota já aparece na conta dele."
                : "Convite enviado por e-mail! Quando a pessoa criar a conta, a nota aparecerá automaticamente para ela.";
        }
        else
        {
            _logger.LogWarning(
                "Collaborator added, but email notification could not be sent. NoteId: {NoteId}, CollaboratorId: {CollaboratorId}",
                id,
                response.CollaboratorId);
            TempData["WarningMessage"] =
                "Colaborador adicionado à nota, mas não foi possível enviar o e-mail de notificação no momento.";
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> RemoveCollaborator(
        Guid id,
        Guid collaboratorId,
        CancellationToken cancellationToken = default)
    {
        var result = await _collaboratorService.RemoveCollaboratorAsync(id, collaboratorId, cancellationToken);
        if (result.IsFailure)
        {
            return MapFailure(result);
        }

        _logger.LogInformation(
            "Collaborator removed from note. NoteId: {NoteId}, CollaboratorId: {CollaboratorId}",
            id,
            collaboratorId);
        TempData["InfoMessage"] = "Colaborador removido da nota.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> LeaveShared(
        Guid id,
        string? returnUrl = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _collaboratorService.LeaveSharedNoteAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            if (result.ErrorType == ErrorType.Validation)
            {
                TempData["WarningMessage"] = result.Error;
                return RedirectToAction(nameof(Details), new { id });
            }

            return MapFailure(result);
        }

        _logger.LogInformation("Collaborator left shared note. NoteId: {NoteId}", id);
        TempData["InfoMessage"] = "Você saiu da nota compartilhada.";

        var detailsPath = Url.Action(nameof(Details), "Notes", new { id });
        if (!string.IsNullOrWhiteSpace(returnUrl) &&
            !string.IsNullOrWhiteSpace(detailsPath) &&
            returnUrl.StartsWith(detailsPath, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(nameof(Shared));
        }

        return RedirectToLocalOrNotes(returnUrl, defaultAction: nameof(Shared));
    }

    private async Task<IActionResult> BuildNotesListViewAsync(
        bool isArchived,
        string? searchTerm,
        Guid? categoryId,
        NotePriority? priority,
        NoteSortBy sortBy,
        int page,
        CancellationToken cancellationToken)
    {
        var safePage = Math.Max(1, page);
        var query = new ListNotesQuery(
            IsArchived: isArchived,
            SearchTerm: searchTerm,
            CategoryId: categoryId,
            Priority: priority,
            SortBy: sortBy,
            PageNumber: safePage,
            PageSize: DefaultPageSize);

        var notesResult = await _noteService.ListAsync(query, cancellationToken);
        if (notesResult.IsFailure)
        {
            return MapFailure(notesResult);
        }

        var categories = await LoadAvailableCategoriesAsync(cancellationToken);

        IReadOnlyList<NoteListItemDto> sharedNotes = Array.Empty<NoteListItemDto>();
        var sharedTotalCount = 0;
        if (!isArchived && !categoryId.HasValue)
        {
            var sharedResult = await _noteService.ListSharedAsync(
                new ListSharedNotesQuery(
                    SearchTerm: searchTerm,
                    Priority: priority,
                    SortBy: sortBy == NoteSortBy.ManualOrder ? NoteSortBy.UpdatedAtDesc : sortBy,
                    PageNumber: 1,
                    PageSize: DefaultPageSize),
                cancellationToken);

            if (sharedResult.IsSuccess)
            {
                sharedNotes = sharedResult.Value.Items;
                sharedTotalCount = sharedResult.Value.TotalCount;
            }
        }

        var viewModel = new NoteListViewModel
        {
            IsArchivedView = isArchived,
            IsSharedView = false,
            Filter = new NoteFilterViewModel
            {
                SearchTerm = searchTerm?.Trim(),
                CategoryId = categoryId,
                Priority = priority,
                SortBy = sortBy,
                DefaultSortBy = NoteSortBy.ManualOrder,
                Page = notesResult.Value.PageNumber
            },
            Notes = notesResult.Value,
            SharedNotes = sharedNotes,
            SharedNotesTotalCount = sharedTotalCount,
            AvailableCategories = categories
        };

        return View(isArchived ? nameof(Archived) : nameof(Index), viewModel);
    }

    private async Task<IActionResult?> PopulateEditOwnershipAndCategoriesAsync(
        Guid noteId,
        EditNoteViewModel model,
        CancellationToken cancellationToken)
    {
        var currentNote = await _noteService.GetByIdAsync(noteId, cancellationToken);
        if (currentNote.IsFailure)
        {
            return MapFailure(currentNote);
        }

        model.IsOwner = currentNote.Value.IsOwner;
        model.OwnerDisplayName = currentNote.Value.OwnerDisplayName;
        model.AvailableCategories = model.IsOwner
            ? await LoadAvailableCategoriesAsync(cancellationToken)
            : Array.Empty<CategoryListItemDto>();

        return null;
    }

    private async Task<IReadOnlyList<CategoryListItemDto>> LoadAvailableCategoriesAsync(
        CancellationToken cancellationToken)
    {
        var categoriesResult = await _categoryService.ListAsync(cancellationToken);
        return categoriesResult.IsSuccess
            ? categoriesResult.Value
            : Array.Empty<CategoryListItemDto>();
    }

    private IActionResult RedirectToLocalOrNotes(string? returnUrl, string defaultAction = nameof(Index))
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(defaultAction);
    }

    private void AddErrorsToModelState(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error);
        }
    }

    private void ClearInactiveNoteTypeModelState(NoteType type)
    {
        if (type == NoteType.Text)
        {
            var checklistKeys = ModelState.Keys
                .Where(k => k.StartsWith(nameof(CreateNoteViewModel.ChecklistItems), StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var key in checklistKeys)
            {
                ModelState.Remove(key);
            }
        }
        else if (type == NoteType.Checklist)
        {
            ModelState.Remove(nameof(CreateNoteViewModel.Description));
        }
    }

    private static IReadOnlyList<ChecklistItemInput> MapChecklistInputs(
        IEnumerable<ChecklistItemFormViewModel>? items)
    {
        if (items is null)
        {
            return Array.Empty<ChecklistItemInput>();
        }

        return items
            .Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Text))
            .Select(i => new ChecklistItemInput(i.Text!.Trim(), i.IsChecked))
            .ToArray();
    }

    private static void EnsureAtLeastOneChecklistRow(List<ChecklistItemFormViewModel> items)
    {
        if (items.Count == 0)
        {
            items.Add(new ChecklistItemFormViewModel());
        }
    }

    private IActionResult MapFailure(Result result)
    {
        return result.ErrorType switch
        {
            ErrorType.NotFound => NotFound(),
            ErrorType.Forbidden => Forbid(),
            _ => BadRequest()
        };
    }
}
