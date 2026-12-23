using Bank.Contracts;
using Bank.Domain;

namespace Bank.Api;

/// <summary>Turns outcomes of the application into HTTP responses.</summary>
internal static class ResultExtensions
{
    public static IResult ToHttp<T, TBody>(this Result<T> result, Func<T, TBody> map)
    {
        if (result.IsSuccess)
        {
            return Results.Ok(map(result.Value!));
        }

        IReadOnlyList<Problem> problems = [.. result.Errors.Select(e => new Problem(e.Code, e.Message))];
        bool notFound = result.Errors.Any(e => e.Code.EndsWith(".notFound", StringComparison.Ordinal));
        return Results.Json(problems, statusCode: notFound ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity);
    }
}
