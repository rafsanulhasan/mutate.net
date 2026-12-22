using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration.Json;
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

    private static readonly string s_version =
        (typeof(DashboardApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0")
            .Replace(".0.0.0-", ".0.0-", StringComparison.Ordinal);

    /// <summary>A builder with the dashboard's services; tests change it (test server, settings) before <see cref="BuildAsync"/>.</summary>
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? settings = SettingsFile(args);
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            // A service starts in a folder of the system's choosing, so appsettings.json is taken from beside the program.
            ContentRootPath = settings is null ? null : AppContext.BaseDirectory,
        });
        if (settings is not null)
        {
            AddSettingsFile(builder.Configuration, settings);
        }

        // Each does nothing unless that service manager started the process.
        builder.Services.AddWindowsService(o => o.ServiceName = ServiceCommand.ServiceName);
        builder.Services.AddSystemd();
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, DashboardJsonContext.Default));
        return builder;
    }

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
        int last = sources.Count;
        while (last > 0 && sources[last - 1] is not JsonConfigurationSource)
        {
            last--;
        }

        sources.Insert(last, source);
    }

    /// <summary>Registers the services that depend on configuration, builds the app, creates the database and maps the endpoints.</summary>
    public static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        DashboardOptions options = DashboardOptions.From(builder.Configuration);
        var keys = new ApiKeyValidator(options);
        string database = Path.Combine(builder.Environment.ContentRootPath, options.Database);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(keys);
        builder.Services.AddSingleton<IReportStore>(new SqliteReportStore(database));
        builder.Services.AddSingleton<ReportQueries>();

        WebApplication app = builder.Build();
        await app.Services.GetRequiredService<IReportStore>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
        if (!keys.HasKeys)
        {
            LogNoKeys(app.Logger);
        }

        LogDatabase(app.Logger, database);
        Map(app);
        return app;
    }

    private static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Json(new HealthResult("ok", s_version), DashboardJsonContext.Default.HealthResult));

        app.MapPut("/api/reports/{**path}", UploadAsync);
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

        app.MapGet("/api/badges/{**path}", async (HttpContext context, ReportQueries queries, DashboardOptions options, CancellationToken cancellationToken) =>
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

        app.MapGet("/", async (IReportStore store, DashboardOptions options, CancellationToken cancellationToken) =>
            Html(Pages.Home(await store.ListProjectsAsync(cancellationToken).ConfigureAwait(false), options)));

        app.MapGet("/projects/{**path}", async (HttpContext context, IReportStore store, DashboardOptions options, CancellationToken cancellationToken) =>
        {
            if (!ReportPath.TryParseProject(RawRest(context, "/projects/"), out string project))
            {
                return Html(Pages.NotFound("Give a project."), StatusCodes.Status404NotFound);
            }

            IReadOnlyList<VersionSummary> versions = await store.ListVersionsAsync(project, cancellationToken).ConfigureAwait(false);
            if (versions.Count == 0)
            {
                return Html(Pages.NotFound($"No reports for {project}."), StatusCodes.Status404NotFound);
            }

            string? requested = NullIfEmpty(context.Request.Query["version"]);
            string selected = requested is not null && versions.Any(v => v.Version == requested) ? requested : versions[0].Version;
            IReadOnlyList<ScorePoint> history = await store.GetHistoryAsync(project, selected, null, HistoryLimit, cancellationToken).ConfigureAwait(false);
            string origin = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}";
            return Html(Pages.Project(project, versions, selected, history, options, origin));
        });

        app.MapGet("/reports/{**path}", async (HttpContext context, ReportQueries queries, CancellationToken cancellationToken) =>
        {
            if (!TryReportPath(context, "/reports/", out ReportPath path, out string? module, out _))
            {
                return Html(Pages.NotFound("Give a project and a version: /reports/<project>/<version>."), StatusCodes.Status404NotFound);
            }

            LatestReport? latest = await queries.LatestAsync(path.Project, path.Version, module, cancellationToken).ConfigureAwait(false);
            return latest is null
                ? Html(Pages.NotFound($"No report for {path.Project} {path.Version}."), StatusCodes.Status404NotFound)
                : Html(Pages.Report(path.Project, path.Version, module, latest));
        });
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

        byte[] body;
        try
        {
            body = await ReadBodyAsync(context.Request.Body, options.MaxReportBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            return Error(StatusCodes.Status413PayloadTooLarge, $"A report may be at most {options.MaxReportBytes} bytes.");
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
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

        string href = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}{Pages.ReportHref(path.Project, path.Version, module)}";
        return Results.Json(new UploadResult(href, path.Project, path.Version, module, report.Score.Score), DashboardJsonContext.Default.UploadResult);
    }

    private static async Task<byte[]> ReadBodyAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new InvalidDataException("The body is too large.");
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

        int query = raw.IndexOf('?', StringComparison.Ordinal);
        if (query >= 0)
        {
            raw = raw[..query];
        }

        int at = raw.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? "" : raw[(at + prefix.Length)..];
    }

    private static IResult Error(int status, string message) =>
        Results.Json(new ApiError(message), DashboardJsonContext.Default.ApiError, statusCode: status);

    private static IResult Html(string html, int status = StatusCodes.Status200OK) =>
        Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8, status);

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    [LoggerMessage(Level = LogLevel.Warning, Message = "No API keys are configured (Dashboard:ApiKeys or Dashboard:ProjectApiKeys): uploads are refused until one is.")]
    private static partial void LogNoKeys(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reports are stored in {Database}")]
    private static partial void LogDatabase(ILogger logger, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored a report for {Project} {Version} {Module}: score {Score}")]
    private static partial void LogStored(ILogger logger, string project, string version, string module, double? score);
}
