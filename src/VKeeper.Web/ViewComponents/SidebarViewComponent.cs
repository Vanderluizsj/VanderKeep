using Microsoft.AspNetCore.Mvc;
using VKeeper.Aplicacao.Categorias;
using VKeeper.Aplicacao.Categorias.ListarCategorias;

namespace VKeeper.Web.ViewComponents;

public sealed class SidebarViewModel
{
    public string CurrentController { get; init; } = string.Empty;

    public string CurrentAction { get; init; } = string.Empty;

    public Guid? ActiveCategoryId { get; init; }

    public IReadOnlyList<CategoryListItemDto> Categories { get; init; } =
        Array.Empty<CategoryListItemDto>();
}

public sealed class SidebarViewComponent : ViewComponent
{
    private readonly ICategoryService _categoryService;

    public SidebarViewComponent(ICategoryService categoryService)
    {
        _categoryService = categoryService;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var categoriesResult = await _categoryService.ListAsync(HttpContext.RequestAborted);
        var categories = categoriesResult.IsSuccess
            ? categoriesResult.Value
            : Array.Empty<CategoryListItemDto>();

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
            Categories = categories
        };

        return View(model);
    }
}
