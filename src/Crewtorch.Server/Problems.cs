using System.Collections.Immutable;
using Crewtorch.Core;
using Crewtorch.Protocol;
using MongoDB.Driver;

namespace Crewtorch.Server;

/// <summary>Codes of the server itself. The codes of the world rules are in <see cref="RefusalCode"/>.</summary>
static class Codes
{
    public const string NotFound = nameof(NotFound);
    public const string InvalidRequest = nameof(InvalidRequest);
    public const string NotAdmin = nameof(NotAdmin);
    public const string NameTaken = nameof(NameTaken);
    public const string WorldExists = nameof(WorldExists);
    public const string LastAdmin = nameof(LastAdmin);
    public const string InviteInvalid = nameof(InviteInvalid);
    public const string InviteExpired = nameof(InviteExpired);
    public const string DataMissing = nameof(DataMissing);
    public const string DataDamaged = nameof(DataDamaged);
    public const string VersionTooLarge = nameof(VersionTooLarge);
    public const string GroupFull = nameof(GroupFull);
    public const string AppTooOld = nameof(AppTooOld);
    public const string SignInFailed = nameof(SignInFailed);
    public const string TooManyRequests = nameof(TooManyRequests);
    public const string TryAgain = nameof(TryAgain);
    public const string ServerError = nameof(ServerError);
}

/// <summary>Ends a request with a problem the app understands.</summary>
sealed class ProblemException(Problem problem) : Exception(problem.Title)
{
    public ProblemException(int status, string code, string title, ImmutableList<string>? missing = null)
        : this(new Problem(title, status, code, Missing: missing)) { }

    public Problem Problem => problem;

    public static ProblemException NotFound() => new(404, Codes.NotFound, "Not found.");
    public static ProblemException Invalid(string title) => new(400, Codes.InvalidRequest, title);
    public static ProblemException NotAdmin() => new(403, Codes.NotAdmin, "Only an admin can do this.");
}

/// <summary>Marks an address that people open in a browser, so that a problem there becomes a page.</summary>
sealed class OpenedInBrowser;

static class ProblemResults
{
    public static Task Write(HttpContext context, Problem problem)
    {
        if (!IsPage(context)) return problem.ToResult().ExecuteAsync(context);
        var page = context.RequestServices.GetRequiredService<Pages>().SignInFailed(Pages.LanguageOf(context), problem);
        return Pages.Show(page, problem.Status).ExecuteAsync(context);
    }

    static bool IsPage(HttpContext context) => context.GetEndpoint()?.Metadata.GetMetadata<OpenedInBrowser>() is not null;

    public static IResult ToResult(this Problem problem) =>
        Results.Json(problem, ProtocolJson.Default.Problem, "application/problem+json", problem.Status);

    public static async Task Handle(HttpContext context, RequestDelegate next, ILogger log)
    {
        Problem problem;
        try
        {
            await next(context);
            // Outside of development, a wrong address is refused without an exception and without any content.
            if (context.Response is not { StatusCode: 400, HasStarted: false } || !IsPage(context)) return;
            problem = new("The request is not valid.", 400, Codes.InvalidRequest);
        }
        catch (ProblemException e)
        {
            problem = e.Problem;
        }
        catch (BadHttpRequestException e)
        {
            problem = new("The request is not valid.", e.StatusCode, Codes.InvalidRequest);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is MongoException or TimeoutException)
        {
            log.LogError(e, "The database did not answer as expected.");
            problem = new("The server cannot do this right now. Try again.", 503, Codes.TryAgain);
        }
        catch (Exception e)
        {
            log.LogError(e, "Unexpected error.");
            problem = new("Unexpected error.", 500, Codes.ServerError);
        }
        if (!context.Response.HasStarted) await Write(context, problem);
    }
}
