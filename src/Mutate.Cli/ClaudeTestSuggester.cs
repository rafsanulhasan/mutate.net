using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace MutateNet.Cli;

/// <summary>Asks a model for a test that kills one surviving mutant.</summary>
internal interface ITestSuggester : IDisposable
{
    /// <summary>The model that answers, as shown in the output.</summary>
    string Model { get; }

    /// <summary>Sends <paramref name="prompt"/> and returns the model's reply text.</summary>
    Task<string> SuggestAsync(TestSuggestionPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="ITestSuggester"/> over the Claude API, through the official Anthropic SDK. Credentials come from the
/// environment the way the SDK reads them: <c>ANTHROPIC_API_KEY</c>, <c>ANTHROPIC_AUTH_TOKEN</c>, or a profile
/// written by <c>ant auth login</c>.
/// </summary>
internal sealed class ClaudeTestSuggester(string model, AnthropicClient? client = null) : ITestSuggester
{
    /// <summary>The model used when <c>--model</c> is not given.</summary>
    public const string DefaultModel = "claude-opus-5-6";

    private readonly AnthropicClient _client = client ?? new AnthropicClient();

    public string Model { get; } = model;

    public void Dispose() => _client.Dispose();

    public async Task<string> SuggestAsync(TestSuggestionPrompt prompt, CancellationToken cancellationToken)
    {
        var request = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16000,
            System = prompt.System,
            Messages = [new BetaUserMessageParam { Content = prompt.User }],
            OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
            // A refusal in a category with a recommended fallback model is answered by that model in the same call.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        };

        BetaMessage response = await _client.Beta.Messages.Create(request, cancellationToken).ConfigureAwait(false);
        if (response.StopReason?.Raw() == "refusal")
        {
            throw new TestSuggestionException("the model declined to answer");
        }

        return string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
    }

    /// <summary>A one-line reason for a failed request, with what to do about it.</summary>
    public static string Explain(Exception exception) => exception switch
    {
        TestSuggestionException e => e.Message,
        AnthropicUnauthorizedException => "the Claude API refused the credentials. Set ANTHROPIC_API_KEY, or sign in with 'ant auth login'.",
        AnthropicNotFoundException => "the Claude API does not know that model. Pass a model id with --model.",
        AnthropicRateLimitException => "the Claude API is rate limiting the requests; try again later or lower --max-suggestions.",
        AnthropicServiceException e => $"the Claude API returned an error: {e.Message}",
        AnthropicException e => $"the request failed: {e.Message}",
        HttpRequestException e => $"the Claude API could not be reached: {e.Message}",
        _ => exception.Message,
    };
}

/// <summary>A request that did not give a usable answer.</summary>
internal sealed class TestSuggestionException(string message) : Exception(message);
