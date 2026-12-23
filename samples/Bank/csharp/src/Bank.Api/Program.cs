using Bank.Api;
using Bank.Api.Components;
using Bank.Application;
using Bank.Contracts;
using Bank.Infrastructure;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddBankApplication().AddBankInfrastructure();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, BankJsonContext.Default));
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

WebApplication app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapCustomers();
app.MapAccounts();
app.MapTransfers();
app.MapLoans();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(typeof(Bank.Operations.OperationsPage).Assembly);
if (app.Environment.IsDevelopment())
{
    await DemoData.SeedAsync(app.Services);
}

await app.RunAsync();
