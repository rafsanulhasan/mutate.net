using Bank.Application;
using Bank.Application.Accounts;
using Bank.Application.Customers;
using Bank.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bank.BackOffice.Pages.Customers;

/// <summary>One customer with the open accounts, and a review of the risk rating.</summary>
public sealed class DetailsModel(ICustomerRepository customers, AccountService accounts, CustomerService service) : PageModel
{
    public Customer Customer { get; private set; } = null!;

    public IReadOnlyList<AccountSummary> Accounts { get; private set; } = [];

    [TempData]
    public string? Message { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken cancellationToken)
    {
        Customer? customer = await customers.GetAsync(id, cancellationToken);
        if (customer is null)
        {
            return NotFound();
        }

        Customer = customer;
        Accounts = await accounts.SummariesAsync(id, cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostReviewAsync(Guid id, CancellationToken cancellationToken)
    {
        Result<Customer> reviewed = await service.ReviewRiskAsync(id, cancellationToken);
        if (!reviewed.IsSuccess)
        {
            return NotFound();
        }

        Message = $"The risk is {reviewed.Value!.Risk}.";
        return RedirectToPage(new { id });
    }
}
