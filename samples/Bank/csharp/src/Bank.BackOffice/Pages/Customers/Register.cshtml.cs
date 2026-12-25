using System.ComponentModel.DataAnnotations;
using Bank.Application.Customers;
using Bank.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bank.BackOffice.Pages.Customers;

/// <summary>The form for a new customer. The bank's own rules come back as messages on the form.</summary>
public sealed class RegisterModel(CustomerService service) : PageModel
{
    public sealed class Form
    {
        [Required]
        public string Name { get; set; } = "";

        [Display(Name = "Date of birth")]
        public DateOnly DateOfBirth { get; set; } = new(1990, 1, 1);

        [Required]
        public string Country { get; set; } = "NL";

        public Segment Segment { get; set; }

        [Display(Name = "Monthly income")]
        public decimal MonthlyIncome { get; set; }
    }

    [BindProperty]
    public Form Input { get; set; } = new();

    [TempData]
    public string? Message { get; set; }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        Result<Customer> registered = await service.RegisterAsync(
            new RegisterCustomer(Input.Name, Input.DateOfBirth, Input.Country, Input.Segment, Input.MonthlyIncome), cancellationToken);
        if (!registered.IsSuccess)
        {
            foreach (Error error in registered.Errors)
            {
                ModelState.AddModelError("", error.Message);
            }

            return Page();
        }

        Message = $"{registered.Value!.Name} is registered.";
        return RedirectToPage("Details", new { id = registered.Value.Id });
    }
}
