using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Shop.Pages.Pages;

public sealed class EditModel(Catalog catalog) : PageModel
{
    [BindProperty]
    public Product Input { get; set; } = new();

    [TempData]
    public string? Message { get; set; }

    public IActionResult OnGet(int id)
    {
        Product? product = catalog.Find(id);
        if (product is null || product.Hidden)
        {
            return NotFound();
        }

        Input = product;
        return Page();
    }

    public IActionResult OnPost(int id)
    {
        Product? product = catalog.Find(id);
        if (product is null)
        {
            return NotFound();
        }

        if (Input.Name == "Secret")
        {
            ModelState.AddModelError("", "That name is taken.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        product.Name = Input.Name;
        product.Price = Input.Price;
        Message = $"Saved {product.Name}";
        return RedirectToPage("Index", new { saved = id });
    }
}
