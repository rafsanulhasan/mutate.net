using Shop.Pages;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddSingleton<Catalog>();

WebApplication app = builder.Build();
app.MapRazorPages();
await app.RunAsync();
