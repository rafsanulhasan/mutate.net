using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MutateNet.Dashboard;

/// <summary>What the pages read and ask for. On the server it is the database; in the browser, the dashboard's API.</summary>
public interface IDashboardData
{
    /// <summary>Every project and live run.</summary>
    Task<HomeData> HomeAsync();

    /// <summary>One project, with the history of <paramref name="version"/>, or of its newest version.</summary>
    Task<ProjectData> ProjectAsync(string project, string? version);

    /// <summary>What the page around a report shows; null when there is no such report.</summary>
    Task<ReportData?> ReportAsync(string project, string version, string? module);

    /// <summary>The runs that go on, and those that ended a while ago, newest first.</summary>
    Task<IReadOnlyList<LiveRunView>> LiveRunsAsync();

    /// <summary>One of those runs with its results, or null.</summary>
    Task<LiveRunDetails?> LiveRunAsync(string id);

    /// <summary>Adds a project.</summary>
    Task<ActionResult> AddAsync(string key, NewProject project);

    /// <summary>Does something with an added project.</summary>
    Task<ActionResult> ActAsync(string key, string project, ProjectAction action);
}

/// <summary>JSON metadata for what the pages and the server say to each other, which trimming needs.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(HomeData))]
[JsonSerializable(typeof(ProjectData))]
[JsonSerializable(typeof(ReportData))]
[JsonSerializable(typeof(IReadOnlyList<LiveRunView>))]
[JsonSerializable(typeof(LiveRunDetails))]
[JsonSerializable(typeof(NewProject))]
[JsonSerializable(typeof(ActionResult))]
public sealed partial class PagesJsonContext : JsonSerializerContext;

/// <summary>The dashboard's API, for pages that run in the browser.</summary>
internal sealed class HttpDashboardData(HttpClient http) : IDashboardData
{
    /// <summary>Where the server has the pages' data.</summary>
    public const string Root = "api/pages";

    public async Task<HomeData> HomeAsync() => (await http.GetFromJsonAsync($"{Root}/home", PagesJsonContext.Default.HomeData).ConfigureAwait(false))!;

    public async Task<ProjectData> ProjectAsync(string project, string? version) =>
        (await http.GetFromJsonAsync(Address("project", ("project", project), ("version", version)), PagesJsonContext.Default.ProjectData).ConfigureAwait(false))!;

    public Task<ReportData?> ReportAsync(string project, string version, string? module) =>
        http.GetFromJsonAsync(Address("report", ("project", project), ("version", version), ("module", module)), PagesJsonContext.Default.ReportData);

    public async Task<IReadOnlyList<LiveRunView>> LiveRunsAsync() =>
        (await http.GetFromJsonAsync("api/live", PagesJsonContext.Default.IReadOnlyListLiveRunView).ConfigureAwait(false))!;

    public async Task<LiveRunDetails?> LiveRunAsync(string id)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri("api/live/" + Uri.EscapeDataString(id), UriKind.Relative)).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? Read(response, PagesJsonContext.Default.LiveRunDetails) : null;
    }

    public Task<ActionResult> AddAsync(string key, NewProject project) =>
        SendAsync(key, HttpMethod.Post, "api/sources", JsonContent.Create(project, PagesJsonContext.Default.NewProject));

    public Task<ActionResult> ActAsync(string key, string project, ProjectAction action)
    {
        string name = Uri.EscapeDataString(project);
        return action switch
        {
            ProjectAction.Check => SendAsync(key, HttpMethod.Post, "api/checks/" + name),
            ProjectAction.Run => SendAsync(key, HttpMethod.Post, "api/runs/" + name),
            ProjectAction.Remove => SendAsync(key, HttpMethod.Delete, "api/sources/" + name),
            _ => SendAsync(key, HttpMethod.Delete, $"api/sources/{name}?reports=true"),
        };
    }

    private async Task<ActionResult> SendAsync(string key, HttpMethod method, string address, HttpContent? content = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(address, UriKind.Relative)) { Content = content };
            request.Headers.TryAddWithoutValidation("X-Api-Key", key);
            using HttpResponseMessage response = await http.SendAsync(request).ConfigureAwait(false);
            return Read(response, PagesJsonContext.Default.ActionResult)!;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return new ActionResult(0, null, "The dashboard did not answer: " + ex.Message);
        }
    }

    // The client has read all of the answer by then.
    private static T? Read<T>(HttpResponseMessage response, JsonTypeInfo<T> type) => JsonSerializer.Deserialize(response.Content.ReadAsStream(), type);

    private static string Address(string page, params (string Name, string? Value)[] query) =>
        $"{Root}/{page}?" + string.Join('&', query.Where(q => q.Value is not null).Select(q => $"{q.Name}={Uri.EscapeDataString(q.Value!)}"));
}
