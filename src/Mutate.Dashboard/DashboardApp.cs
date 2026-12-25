using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Builds the dashboard web app: the report API, badges and the pages.</summary>
internal static partial class DashboardApp
{
    /// <summary>The header that carries the upload key.</summary>
    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>Names a settings file to read on top of <c>appsettings.json</c>.</summary>
    public const string SettingsOption = "--settings";

    private const int HistoryLimit = 200;

    /// <summary>The dashboard's version.</summary>
    public static string Version { get; } =
        PackageVersion(typeof(DashboardApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    /// <summary>A builder with the dashboard's services; tests change it (test server, settings) before <see cref="BuildAsync"/>.</summary>
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? settings = SettingsFile(args);
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            // Its web files are listed under this name, also when another program (the tests) starts it.
            ApplicationName = typeof(DashboardApp).Assembly.GetName().Name,
            // A service starts in a folder of the system's choosing, so appsettings.json is taken from beside the program.
            ContentRootPath = settings is null ? null : AppContext.BaseDirectory,
            // The style sheet and Blazor's files are always there, wherever the dashboard is started from.
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot") is { } files && Directory.Exists(files) ? files : null,
        });
        // For 'dotnet run', where those files are still in the projects.
        builder.WebHost.UseStaticWebAssets();
        if (settings is not null)
        {
            AddSettingsFile(builder.Configuration, settings);
        }

        // Each does nothing unless that service manager started the process.
        builder.Services.AddWindowsService(o => o.ServiceName = ServiceCommand.ServiceName);
        builder.Services.AddSystemd();
        return builder;
    }

    /// <summary>An assembly's version as its package has it: without the commit, and 1.0.0-preview1 for 1.0.0.0-preview1.</summary>
    internal static string PackageVersion(string informationalVersion) =>
        informationalVersion.Split('+')[0].Replace(".0.0.0-", ".0.0-", StringComparison.Ordinal);

    /// <summary>The value of <c>--settings &lt;file&gt;</c>: a settings file kept outside the program's folder.</summary>
    private static string? SettingsFile(string[] args)
    {
        int at = Array.IndexOf(args, SettingsOption);
        return at < 0 ? null
            : at + 1 < args.Length ? Path.GetFullPath(args[at + 1])
            : throw new ArgumentException($"{SettingsOption} needs a file.");
    }

    // After appsettings.json, so it wins over the defaults; before environment variables and the command line.
    private static void AddSettingsFile(ConfigurationManager configuration, string file)
    {
        var source = new JsonConfigurationSource { Path = file, Optional = false };
        source.ResolveFileProvider();
        IList<IConfigurationSource> sources = configuration.Sources;
        sources.Insert(sources.ToList().FindLastIndex(s => s is JsonConfigurationSource) + 1, source);
    }

    /// <summary>Registers the services that depend on configuration, builds the app, creates the database and maps the endpoints.</summary>
    public static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        DashboardOptions options = DashboardOptions.From(builder.Configuration);
        var keys = new ApiKeyValidator(options);
        string database = Path.Combine(builder.Environment.ContentRootPath, options.Database);
        string data = Path.GetDirectoryName(Path.GetFullPath(database))!;
        options = options with { ProjectData = Path.Combine(builder.Environment.ContentRootPath, options.ProjectData.Length > 0 ? options.ProjectData : Path.Combine(data, "projects")) };
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(keys);
        builder.Services.AddReadAccess(keys);
        builder.Services.AddSingleton(new ProjectStore(database));
        builder.Services.AddSingleton<ReportQueries>();
        builder.Services.AddSingleton<ReportImporter>();
        builder.Services.AddSingleton<MutationRunner>();
        builder.Services.AddSingleton<LiveRuns>();
        builder.Services.AddSingleton<ProjectWorker>();
        builder.Services.AddHostedService(services => services.GetRequiredService<ProjectWorker>());
        builder.Services.AddHostedService<LiveBroadcast>();
        builder.Services.AddSingleton<ServerDashboardData>();
        builder.Services.AddSingleton<IDashboardData>(services => services.GetRequiredService<ServerDashboardData>());
        builder.Services.AddSingleton<ILiveFeed, ServerLiveFeed>();
        builder.Services.AddScoped<AdminKey>();
        // Tests bring their own.
        builder.Services.TryAddSingleton<IReportStore>(new SqliteReportStore(database));
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(new GitClient(options.GitCredentials));

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSignalR(o => o.MaximumReceiveMessageSize = 1024 * 1024);
        builder.Services.AddRazorComponents().AddInteractiveServerComponents().AddInteractiveWebAssemblyComponents();
        // Pages that are open stay connected over a restart, and a container's own file system may be read-only.
        builder.Services.AddDataProtection().SetApplicationName("mutate-dashboard").AddKeyManagementOptions(o => o.XmlRepository = new KeyFolder(Path.Combine(data, "keys")));

        WebApplication app = builder.Build();
        await app.Services.GetRequiredService<IReportStore>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
        await app.Services.GetRequiredService<ProjectStore>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
        if (!keys.HasKeys)
        {
            LogNoKeys(app.Logger);
        }

        LogDatabase(app.Logger, database);
        if (!keys.ReadingNeedsKey)
        {
            LogOpen(app.Logger);
        }

        Map(app);
        return app;
    }

    private static void Map(WebApplication app)
    {
        // Everything needs read access, also what is added later, unless it says that it does not.
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapSignIn();

        app.MapGet("/health", () => Results.Json(new HealthResult("ok", Version), DashboardJsonContext.Default.HealthResult)).AllowAnonymous();

        // Checks its own key, which may be one that cannot read.
        app.MapPut("/api/reports/{**path}", UploadAsync).AllowAnonymous();
        app.MapGet("/api/reports/{**path}", async (HttpContext context, ReportQueries queries, CancellationToken cancellationToken) =>
        {
            if (!TryReportPath(context, "/api/reports/", out ReportPath path, out string? module, out IResult? problem))
            {
                return problem;
            }

            LatestReport? latest = await queries.LatestAsync(path.Project, path.Version, module, cancellationToken).ConfigureAwait(false);
            return latest is null
                ? Error(StatusCodes.Status404NotFound, $"No report for {path.Project} {path.Version}{(module is null ? "" : " module " + module)}.")
                : Results.Text(latest.Json, "application/json", Encoding.UTF8);
        });

        app.MapGet("/api/history/{**path}", async (HttpContext context, IReportStore store, CancellationToken cancellationToken) =>
        {
            if (!TryReportPath(context, "/api/history/", out ReportPath path, out string? module, out IResult? problem))
            {
                return problem;
            }

            int limit = int.TryParse(context.Request.Query["limit"], out int l) && l > 0 ? Math.Min(l, 1000) : HistoryLimit;
            IReadOnlyList<ScorePoint> history = await store.GetHistoryAsync(path.Project, path.Version, module, limit, cancellationToken).ConfigureAwait(false);
            return Results.Json(history, DashboardJsonContext.Default.IReadOnlyListScorePoint);
        });

        app.MapGet("/api/projects", async (IReportStore store, CancellationToken cancellationToken) =>
            Results.Json(await store.ListProjectsAsync(cancellationToken).ConfigureAwait(false), DashboardJsonContext.Default.IReadOnlyListProjectSummary));

        app.MapGet("/api/versions/{**path}", async (HttpContext context, IReportStore store, CancellationToken cancellationToken) =>
            ReportPath.TryParseProject(RawRest(context, "/api/versions/"), out string project)
                ? Results.Json(await store.ListVersionsAsync(project, cancellationToken).ConfigureAwait(false), DashboardJsonContext.Default.IReadOnlyListVersionSummary)
                : Error(StatusCodes.Status400BadRequest, "Give a project: /api/versions/<project>."));

        RouteHandlerBuilder badges = app.MapGet("/api/badges/{**path}", async (HttpContext context, ReportQueries queries, DashboardOptions options, CancellationToken cancellationToken) =>
        {
            double? score = null;
            if (ReportPath.TryParse(RawRest(context, "/api/badges/"), out ReportPath path))
            {
                string? module = NullIfEmpty(context.Request.Query["module"]);
                MutationScore? found = await queries.ScoreAsync(path.Project, path.Version, module, cancellationToken).ConfigureAwait(false);
                score = found?.Score;
            }

            // Badges are embedded in READMEs through caching proxies (GitHub's camo): ask them not to keep it.
            context.Response.Headers.CacheControl = "no-cache, max-age=0";
            return Results.Text(Badge.Svg(score, options.HighThreshold, options.LowThreshold), "image/svg+xml", Encoding.UTF8);
        });
        if (app.Services.GetRequiredService<DashboardOptions>().PublicBadges)
        {
            badges.AllowAnonymous();
        }

        // The report itself, as the tool writes it; its page shows it in a frame.
        app.MapGet("/report-html/{**path}", async (HttpContext context, ReportQueries queries, CancellationToken cancellationToken) =>
        {
            if (!TryReportPath(context, "/report-html/", out ReportPath path, out string? module, out IResult? problem))
            {
                return problem;
            }

            LatestReport? latest = await queries.LatestAsync(path.Project, path.Version, module, cancellationToken).ConfigureAwait(false);
            return latest is null
                ? Error(StatusCodes.Status404NotFound, $"No report for {path.Project} {path.Version}.")
                : Results.Content(ReportHtml(latest), "text/html; charset=utf-8", Encoding.UTF8);
        });

        MapProjects(app);
        MapPages(app);
    }

    // Adding projects, and what the pages read when they run in the browser.
    private static void MapProjects(WebApplication app)
    {
        app.MapGet("/api/sources", async (ServerDashboardData data) =>
            Results.Json((await data.HomeAsync().ConfigureAwait(false)).Added, DashboardJsonContext.Default.IReadOnlyListAddedProject));

        app.MapPost("/api/sources", async (HttpContext context, ServerDashboardData data) =>
        {
            NewProject? project;
            try
            {
                project = await JsonSerializer.DeserializeAsync(context.Request.Body, PagesJsonContext.Default.NewProject, context.RequestAborted).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                return Answer(new ActionResult(StatusCodes.Status400BadRequest, null, "The body is not a project: " + ex.Message));
            }

            return Answer(await data.AddAsync(Key(context), project ?? new NewProject(null, null, null, null, null, null)).ConfigureAwait(false));
        });

        app.MapDelete("/api/sources/{**path}", (HttpContext context, ServerDashboardData data) =>
            ActAsync(context, data, "/api/sources/", context.Request.Query["reports"] == "true" ? ProjectAction.RemoveWithReports : ProjectAction.Remove));
        app.MapPost("/api/checks/{**path}", (HttpContext context, ServerDashboardData data) => ActAsync(context, data, "/api/checks/", ProjectAction.Check));
        app.MapPost("/api/runs/{**path}", (HttpContext context, ServerDashboardData data) => ActAsync(context, data, "/api/runs/", ProjectAction.Run));

        app.MapGet("/api/live", async (ServerDashboardData data) =>
            Results.Json(await data.LiveRunsAsync().ConfigureAwait(false), PagesJsonContext.Default.IReadOnlyListLiveRunView));
        app.MapGet("/api/live/{id}", async (string id, ServerDashboardData data) =>
            await data.LiveRunAsync(id).ConfigureAwait(false) is { } run ? Results.Json(run, PagesJsonContext.Default.LiveRunDetails) : Error(StatusCodes.Status404NotFound, $"No live run {id}."));

        RouteGroupBuilder pages = app.MapGroup("/" + HttpDashboardData.Root);
        pages.MapGet("/home", async (ServerDashboardData data) => Results.Json(await data.HomeAsync().ConfigureAwait(false), PagesJsonContext.Default.HomeData));
        pages.MapGet("/project", async (string project, string? version, ServerDashboardData data) =>
            Results.Json(await data.ProjectAsync(project, version).ConfigureAwait(false), PagesJsonContext.Default.ProjectData));
        pages.MapGet("/report", async (string project, string version, string? module, ServerDashboardData data) =>
            Results.Json(await data.ReportAsync(project, version, module).ConfigureAwait(false), PagesJsonContext.Default.ReportData!));
        app.MapHub<LiveHub>("/" + LiveRun.HubPath, o => o.CloseOnAuthenticationExpiration = true).RequireAuthorization(ReadAccess.HubPolicy);
    }

    private static void MapPages(WebApplication app)
    {
        app.UseStatusCodePagesWithReExecute("/not-found");
        app.UseAntiforgery();
        app.MapStaticAssets().AllowAnonymous();
        app.MapRazorComponents<Components.App>()
            .AddInteractiveServerRenderMode()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(Routes).Assembly);
    }

    private static async Task<IResult> ActAsync(HttpContext context, ServerDashboardData data, string prefix, ProjectAction action) =>
        ReportPath.TryParseProject(RawRest(context, prefix), out string project)
            ? Answer(await data.ActAsync(Key(context), project, action).ConfigureAwait(false))
            : Answer(new ActionResult(StatusCodes.Status400BadRequest, null, $"Give a project: {prefix}<project>."));

    private static string Key(HttpContext context) => context.Request.Headers[ApiKeyHeader].ToString();

    private static IResult Answer(ActionResult result) => Results.Json(result, PagesJsonContext.Default.ActionResult, statusCode: result.Status);

    /// <summary>The same HTML report the tool writes (mutate-report.html).</summary>
    private static string ReportHtml(LatestReport latest)
    {
        (MutationReport report, Dictionary<string, Dictionary<string, string>> sources) = ReportUploadDocument.Read(Encoding.UTF8.GetBytes(latest.Json));
        return ReportFormats.Html(report, (p, file) =>
            sources.TryGetValue(p.Path, out Dictionary<string, string>? files) && files.TryGetValue(file, out string? text) ? text : null);
    }

    private static async Task<IResult> UploadAsync(HttpContext context, ApiKeyValidator keys, IReportStore store, DashboardOptions options, ILogger<ReportQueries> logger, CancellationToken cancellationToken)
    {
        if (!TryReportPath(context, "/api/reports/", out ReportPath path, out string? module, out IResult? problem))
        {
            return problem;
        }

        if (!keys.HasKeys)
        {
            return Error(StatusCodes.Status401Unauthorized, "This dashboard has no API keys configured, so it accepts no uploads. Set Dashboard:ApiKeys.");
        }

        if (!keys.IsValid(path.Project, context.Request.Headers[ApiKeyHeader]))
        {
            return Error(StatusCodes.Status401Unauthorized, $"Missing or invalid {ApiKeyHeader} header for {path.Project}.");
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = options.MaxReportBytes;
        }

        if (context.Request.ContentLength > options.MaxReportBytes)
        {
            return Error(StatusCodes.Status413PayloadTooLarge, $"A report may be at most {options.MaxReportBytes} bytes.");
        }

        byte[]? body;
        try
        {
            body = await ReadBodyAsync(context.Request.Body, options.MaxReportBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            body = null;
        }

        if (body is null)
        {
            return Error(StatusCodes.Status413PayloadTooLarge, $"A report may be at most {options.MaxReportBytes} bytes.");
        }

        MutationReport report;
        try
        {
            report = ReportUploadDocument.Read(body).Report;
        }
        catch (JsonException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "The body is not a mutate.net report: " + ex.Message);
        }

        string json = Encoding.UTF8.GetString(body);
        await store.SaveAsync(new ReportUpload(path.Project, path.Version, module ?? "", DateTimeOffset.UtcNow, report.Score, report.ToolVersion, json), cancellationToken).ConfigureAwait(false);
        LogStored(logger, path.Project, path.Version, module ?? "", report.Score.Score);

        string href = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}/{Links.Report(path.Project, path.Version, module)}";
        return Results.Json(new UploadResult(href, path.Project, path.Version, module, report.Score.Score), DashboardJsonContext.Default.UploadResult);
    }

    /// <summary>The whole body, or null when it is larger than <paramref name="maxBytes"/>.</summary>
    private static async Task<byte[]?> ReadBodyAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static bool TryReportPath(HttpContext context, string prefix, out ReportPath path, out string? module, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out IResult? problem)
    {
        module = NullIfEmpty(context.Request.Query["module"]);
        problem = null;
        if (!ReportPath.TryParse(RawRest(context, prefix), out path))
        {
            problem = Error(StatusCodes.Status400BadRequest, $"Give a project and a version: {prefix}<project>/<version>, each URL-encoded as one segment, or {prefix}github.com/<owner>/<repo>/<version>.");
            return false;
        }

        if (module is not null && !ReportPath.IsValidName(module))
        {
            problem = Error(StatusCodes.Status400BadRequest, "The module name is too long or has control characters.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// The part of the request target after <paramref name="prefix"/>, still URL-encoded, so a %2F inside a project
    /// or version is not taken for a separator.
    /// </summary>
    private static string RawRest(HttpContext context, string prefix)
    {
        string? raw = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(raw) || raw[0] != '/')
        {
            raw = context.Request.PathBase.ToUriComponent() + context.Request.Path.ToUriComponent();
        }

        raw = raw.Split('?')[0];
        int at = raw.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? "" : raw[(at + prefix.Length)..];
    }

    internal static IResult Error(int status, string message) =>
        Results.Json(new ApiError(message), DashboardJsonContext.Default.ApiError, statusCode: status);

    private static string? NullIfEmpty(string? value) => value == "" ? null : value;

    [LoggerMessage(Level = LogLevel.Warning, Message = "No API keys are configured (Dashboard:ApiKeys or Dashboard:ProjectApiKeys): uploads are refused until one is.")]
    private static partial void LogNoKeys(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reports are stored in {Database}")]
    private static partial void LogDatabase(ILogger logger, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reading needs no key: whoever can reach this dashboard can read all of it. Set Dashboard:ReadKeys to ask for one.")]
    private static partial void LogOpen(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored a report for {Project} {Version} {Module}: score {Score}")]
    private static partial void LogStored(ILogger logger, string project, string version, string module, double? score);
}
