using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Shop.Pages.Pages;

public sealed class IndexModel(Catalog catalog) : PageModel
{
    public IReadOnlyList<Product> Products { get; } = [.. catalog.All.Where(p => !p.Hidden)];

    [TempData]
    public string? Message { get; set; }
}
