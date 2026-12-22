using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components;

namespace Shop.Components;

public partial class CheckoutForm : ComponentBase
{
    private bool _sent;

    [Parameter] public decimal Total { get; set; }

    [Parameter] public string Currency { get; set; } = "EUR";

    [Parameter] public EventCallback<string> OnPaid { get; set; }

    [Inject] public NavigationManager Navigation { get; set; } = default!;

    public CheckoutModel Model { get; } = new();

    private async Task Submit()
    {
        _sent = true;
        await OnPaid.InvokeAsync(Model.Email);
        Navigation.NavigateTo("/orders", forceLoad: false, replace: true);
    }

    public sealed class CheckoutModel
    {
        [Required, EmailAddress] public string? Email { get; set; }
    }
}
