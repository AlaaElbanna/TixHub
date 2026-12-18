using System.Diagnostics;

namespace TixHub.BuildingBlocks.Diagnostics;

/// <summary>
/// One trace id follows a customer action through every request, job and message it causes (NFR-12).
/// It is the W3C trace id that ASP.NET Core and HttpClient already carry, so log lines and
/// ProblemDetails show it with no extra code. Work that runs later saves the id and continues it here.
/// </summary>
public static class Tracing
{
    public static string? CurrentTraceId => Activity.Current?.TraceId.ToString();

    /// <summary>Starts work that belongs to an earlier trace. Dispose it when the work ends.</summary>
    public static Activity Continue(string? traceId, string name)
    {
        var activity = new Activity(name);
        if (traceId is { Length: 32 })
        {
            activity.SetParentId(ActivityTraceId.CreateFromString(traceId), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
        }

        return activity.Start();
    }
}
