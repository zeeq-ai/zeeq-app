using System.Diagnostics;
using System.Diagnostics.Metrics;
using Zeeq.Core.Models;
using Zeeq.Telemetry;

namespace Zeeq.Platform.CodeReviews;

/// <summary>Review instrumentation registered by the runtime.</summary>
[TelemetryManifest]
public static partial class ReviewTelemetryManifest;

[TelemetryRoot("zeeq.review")]
internal static partial class ReviewOperations
{
    [Metric(Name = "accepted", Unit = "{review}")]
    internal static partial Counter<long> Accepted { get; }

    [Metric(Name = "dispatch", Unit = "{message}")]
    internal static partial Counter<long> Dispatch { get; }

    [Metric(Name = "wait.duration", Unit = "s")]
    internal static partial Histogram<double> Wait { get; }

    [Metric(Name = "execution.duration", Unit = "s")]
    internal static partial Histogram<double> Execution { get; }

    [Metric(Name = "production.duration", Unit = "s")]
    internal static partial Histogram<double> Production { get; }

    [Metric(Name = "capacity.deferred", Unit = "{attempt}")]
    internal static partial Counter<long> Deferred { get; }

    [Metric(Name = "capacity.exhausted", Unit = "{review}")]
    internal static partial Counter<long> Exhausted { get; }

    [Metric(Name = "lease.lost", Unit = "{lease}")]
    internal static partial Counter<long> LeaseLost { get; }

    [Metric(Name = "delivery", Unit = "{attempt}")]
    internal static partial Counter<long> Delivery { get; }

    internal static TagList Tags(CodeReviewRecord review) =>
        new()
        {
            {
                "origin",
                review.RequestOrigin switch
                {
                    CodeReviewRequestOrigin.RepositoryWebhook => "webhook",
                    CodeReviewRequestOrigin.Manual => "manual",
                    CodeReviewRequestOrigin.Agent => "agent",
                    _ => "unknown",
                }
            },
        };

    internal static void RecordDuration(
        Histogram<double> histogram,
        CodeReviewRecord review,
        TimeSpan elapsed,
        string outcome
    )
    {
        var tags = Tags(review);
        tags.Add("outcome", BoundedValue.From(outcome).Value);
        histogram.Record(Math.Max(0, elapsed.TotalSeconds), tags);
    }

    internal static async Task PublishAsync(
        CodeReviewRecord review,
        string stage,
        Func<Task> publish
    )
    {
        var tags = Tags(review);
        tags.Add("stage", BoundedValue.From(stage).Value);
        try
        {
            await publish();
            tags.Add("outcome", "published");
        }
        catch
        {
            tags.Add("outcome", "failed");
            throw;
        }
        finally
        {
            Dispatch.Add(1, tags);
        }
    }

    internal static void RecordDelivery(string kind, string outcome)
    {
        var tags = new TagList
        {
            {
                "kind",
                kind switch
                {
                    GitHubCommentKinds.ReviewCompleted => "completed",
                    GitHubCommentKinds.ReviewFailed => "failed",
                    GitHubCommentKinds.Queued => "queued",
                    _ => "other",
                }
            },
            { "outcome", BoundedValue.From(outcome).Value },
        };
        Delivery.Add(1, tags);
    }
}
