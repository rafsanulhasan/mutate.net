using Bank.Application;
using Bank.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bank.BackOffice.Pages.Customers;

/// <summary>The customers, all of them or those whose name holds the search text.</summary>
public sealed class IndexModel(ICustomerRepository customers) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    public IReadOnlyList<Customer> Customers { get; private set; } = [];

    public int Total { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Customer> all = await customers.AllAsync(cancellationToken);
        Total = all.Count;
        Customers = [.. all
            .Where(c => string.IsNullOrWhiteSpace(Search) || c.Name.Contains(Search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Name, StringComparer.Ordinal)];
    }
}
