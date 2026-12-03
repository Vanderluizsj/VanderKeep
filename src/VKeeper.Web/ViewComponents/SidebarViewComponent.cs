using Microsoft.AspNetCore.Mvc;
using VKeeper.Aplicacao.Categorias;
using VKeeper.Aplicacao.Categorias.ListarCategorias;
using VKeeper.Aplicacao.Notas;

namespace VKeeper.Web.ViewComponents;

public sealed class SidebarViewModel
{
    public string CurrentController { get; init; } = string.Empty;

    public string CurrentAction { get; init; } = string.Empty;

    public Guid? ActiveCategoryId { get; init; }

    public int SharedNotesCount { get; init; }

    public IReadOnlyList<CategoryListItemDto> Categories { get; init; } =
        Array.Empty<CategoryListItemDto>();
}

public sealed class SidebarViewComponent : ViewComponent
{
    private readonly ICategoryService _categoryService;
    private readonly INoteService _noteService;

    public SidebarViewComponent(ICategoryService categoryService, INoteService noteService)
    {
        _categoryService = categoryService;
        _noteService = noteService;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var cancellationToken = HttpContext.RequestAborted;
        var categoriesResult = await _categoryService.ListAsync(cancellationToken);
        var categories = categoriesResult.IsSuccess
            ? categoriesResult.Value
            : Array.Empty<CategoryListItemDto>();

        var sharedCountResult = await _noteService.CountSharedAsync(cancellationToken);
        var sharedCount = sharedCountResult.IsSuccess ? sharedCountResult.Value : 0;

        Guid? activeCategoryId = null;
        if (Guid.TryParse(Request.Query["categoryId"], out var parsedCategoryId) && parsedCategoryId != Guid.Empty)
        {
            activeCategoryId = parsedCategoryId;
        }

        var model = new SidebarViewModel
        {
            CurrentController = ViewContext.RouteData.Values["controller"]?.ToString() ?? string.Empty,
            CurrentAction = ViewContext.RouteData.Values["action"]?.ToString() ?? string.Empty,
            ActiveCategoryId = activeCategoryId,
            SharedNotesCount = sharedCount,
            Categories = categories
        };

        return View(model);
    }
}
