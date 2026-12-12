using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using Zeeq.Telemetry;

namespace Zeeq.Mcp;

/// <summary>Operational instrumentation registered by the web and worker hosts.</summary>
[TelemetryManifest]
public static partial class McpTelemetryManifest;

[TelemetryRoot("zeeq.mcp")]
internal static partial class McpCallTelemetry
{
    [Metric(Name = "call.started", Unit = "{call}")]
    internal static partial Counter<long> Started { get; }

    [Metric(Name = "call.active", Unit = "{call}")]
    internal static partial UpDownCounter<long> Active { get; }

    [Metric(Name = "call.duration", Unit = "s")]
    internal static partial Histogram<double> Duration { get; }

    [Metric(Name = "search.results", Unit = "{result}")]
    internal static partial Histogram<long> Results { get; }

    // The SDK can return ordinary text for domain failures. Keep that decision local
    // to this invocation, independent of trace sampling and of the review source sink.
    private static readonly AsyncLocal<Call?> Current = new();

    private sealed class Call
    {
        public string? Outcome;
        public int? Results;
        public bool Degraded;
    }

    internal static void Search(int count, bool degraded = false)
    {
        if (Current.Value is not { } call)
        {
            return;
        }
        call.Results = count;
        call.Degraded = degraded;
        call.Outcome = count == 0 ? "empty" : "success";
    }

    internal static void Report(string result)
    {
        if (Current.Value is not { } call)
        {
            return;
        }
        call.Outcome ??= result switch
        {
            "success" or "success_degraded" => "success",
            "no_active_org" or "missing_org" or "denied" or "forbidden" => "denied",
            "not_found"
            or "library_error"
            or "repository_not_found"
            or "review_not_found"
            or "cart_not_found" => "not_found",
            "missing_findings_artifact" or "invalid_findings_artifact" or "error" => "tool_error",
            "invalid" or "ambiguous_target" => "invalid",
            _ when result.StartsWith("missing_", StringComparison.Ordinal)
                    || result.StartsWith("invalid_", StringComparison.Ordinal) => "invalid",
            _ => "unclassified",
        };
    }

    internal static void Failure(Exception error, CancellationToken token)
    {
        if (Current.Value is { } call)
        {
            call.Outcome = error switch
            {
                OperationCanceledException when token.IsCancellationRequested => "cancelled",
                TimeoutException or OperationCanceledException => "timeout",
                UnauthorizedAccessException => "denied",
                _ => "exception",
            };
        }
    }

    private static string Tool(string? name) =>
        name switch
        {
            "list_libraries"
            or "list_documents"
            or "read_document_by_path"
            or "search_documents"
            or "search_sections"
            or "search_code_snippets"
            or "update_document_by_diff"
            or "create_document"
            or "get_cart_findings"
            or "get_review_findings"
            or "expert_code_review"
            or "triage_review_finding"
            or "get_quip" => name,
            _ => "unknown",
        };

    internal static async ValueTask<CallToolResult> MeasureAsync(
        CallToolRequestParams? request,
        CancellationToken token,
        Func<ValueTask<CallToolResult>> invoke
    )
    {
        var tool = Tool(request?.Name);
        var tags = new TagList { { "tool", BoundedValue.From(tool).Value } };
        if (tool == "expert_code_review")
        {
            var action =
                request?.Arguments?.TryGetValue("action", out var value) == true
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString()?.Trim()
                    : null;
            tags.Add(
                "action",
                BoundedValue
                    .From(action is "run_review" or "create_upload_url" ? action : "unknown")
                    .Value
            );
        }
        using var span = ActivitySource.StartActivity(
            "zeeq.mcp.call",
            ActivityKind.Internal,
            Activity.Current?.Context ?? default,
            tags
        );
        var timer = Duration.StartTimer();
        Started.Add(1, tags);
        Active.Add(1, tags);
        var previous = Current.Value;
        var call = new Call();
        Current.Value = call;
        try
        {
            var result = await invoke();
            // A normal protocol response may contain a domain rejection as plain text.
            // Leave missing business classifications visible to the operator.
            if (
                result.IsError == true
                && call.Outcome is null or "success" or "empty" or "unclassified"
            )
            {
                call.Outcome = "tool_error";
            }
            return result;
        }
        catch (Exception error)
        {
            Failure(error, token);
            throw;
        }
        finally
        {
            Current.Value = previous;
            Active.Add(-1, tags);
            var outcome = call.Outcome ?? "unclassified";
            span?.SetTag("outcome", outcome);
            if (outcome is "exception" or "timeout" or "tool_error")
            {
                span?.SetStatus(ActivityStatusCode.Error);
            }
            if (call.Results is int count && outcome is "success" or "empty")
            {
                tags.Add("degraded", call.Degraded);
                span?.SetTag("degraded", call.Degraded);
                Results.Record(count, tags);
            }
            tags.Add("outcome", BoundedValue.From(outcome).Value);
            timer.Stop(new CallTags(tags));
        }
    }

    private readonly record struct CallTags(TagList Tags) : IMetricTagWriter
    {
        public void WriteMetricTags(ref TagList tags) => tags = Tags;
    }
}
