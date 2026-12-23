using Bank.Application;
using Bank.Application.Customers;
using Bank.Contracts;
using Bank.Domain;

namespace Bank.Api;

internal static class CustomerEndpoints
{
    public static void MapCustomers(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/customers", async (ICustomerRepository customers, CancellationToken token) =>
        {
            IReadOnlyList<CustomerDetails> all = [.. (await customers.AllAsync(token)).OrderBy(c => c.Name, StringComparer.Ordinal).Select(Details)];
            return Results.Ok(all);
        });
        app.MapPost("/api/customers", async (NewCustomer request, CustomerService service, CancellationToken token) =>
        {
            if (!Enum.TryParse(request.Segment, ignoreCase: true, out Segment segment) || !Enum.IsDefined(segment))
            {
                return Result<Customer>.Fail(new Error("segment.unknown", $"{request.Segment} is not a segment.")).ToHttp(Details);
            }

            var registration = new RegisterCustomer(request.Name, request.DateOfBirth, request.Country, segment, request.MonthlyIncome);
            return (await service.RegisterAsync(registration, token)).ToHttp(Details);
        });
    }

    private static CustomerDetails Details(Customer c) => new(c.Id, c.DisplayName, c.Country, c.Risk.ToString(), c.Segment.ToString(), c.MonthlyIncome);
}
