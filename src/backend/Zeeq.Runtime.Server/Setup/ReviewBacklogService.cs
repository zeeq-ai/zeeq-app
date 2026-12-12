using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Zeeq.Data.Postgres;

namespace Zeeq.Runtime.Server.Setup;

/// <summary>Observe durable work even if a dispatch was lost and no handler ever ran.</summary>
internal sealed class ReviewBacklogService : BackgroundService
{
    internal const string MeterName = "Zeeq.Review.Backlog";
    private readonly IServiceScopeFactory scopes;
    private readonly ILogger<ReviewBacklogService> logger;
    private readonly Counter<long> failures;
    private volatile Snapshot? latest;

    // Join the complete partition key. Counting only active locks would hide stranded work.
    internal const string Query = """
        SELECT extract(epoch FROM now())::bigint AS "Observed",
            count(*) FILTER (WHERE r.status = 'Pending') AS "Pending",
            count(*) FILTER (WHERE r.status = 'Running') AS "Running",
            coalesce(extract(epoch FROM now() - min(r.created_at_utc) FILTER (WHERE r.status = 'Pending')),0)::float8 AS "PendingAge",
            coalesce(extract(epoch FROM now() - min(r.created_at_utc) FILTER (WHERE r.status = 'Running')),0)::float8 AS "RunningAge",
            count(*) FILTER (WHERE r.status = 'Pending' AND r.created_at_utc <= now() - interval '30 minutes') AS "Stalled",
            count(*) FILTER (WHERE l.code_review_record_id IS NULL) AS "Missing",
            count(*) FILTER (WHERE l.expires_at_utc <= now()) AS "Expired"
        FROM zeeq.code_review_records r
        LEFT JOIN zeeq.code_review_active_locks l
          ON l.organization_id = r.organization_id AND l.pull_request_record_id = r.pull_request_record_id
         AND l.code_review_record_id = r.id AND l.code_review_created_at_utc = r.created_at_utc
        WHERE r.status IN ('Pending','Running') AND r.pull_request_record_id IS NOT NULL
          AND r.disabled_at_utc IS NULL
        """;

    // Pin the projection to the quoted SQL aliases despite the global snake_case convention.
    private sealed class Snapshot
    {
        [Column(nameof(Observed))]
        public long Observed { get; init; }

        [Column(nameof(Pending))]
        public long Pending { get; init; }

        [Column(nameof(Running))]
        public long Running { get; init; }

        [Column(nameof(PendingAge))]
        public double PendingAge { get; init; }

        [Column(nameof(RunningAge))]
        public double RunningAge { get; init; }

        [Column(nameof(Stalled))]
        public long Stalled { get; init; }

        [Column(nameof(Missing))]
        public long Missing { get; init; }

        [Column(nameof(Expired))]
        public long Expired { get; init; }
    }

    public ReviewBacklogService(
        IServiceScopeFactory scopes,
        ILogger<ReviewBacklogService> logger,
        IMeterFactory meters
    )
    {
        this.scopes = scopes;
        this.logger = logger;
        var meter = meters.Create(MeterName);
        failures = meter.CreateCounter<long>("zeeq.review.snapshot.failures");
        meter.CreateObservableGauge<long>(
            "zeeq.review.snapshot.timestamp",
            () => latest?.Observed ?? 0,
            "s"
        );
        meter.CreateObservableGauge<long>(
            "zeeq.review.backlog",
            () => latest is { } s ? Pair("state", "pending", s.Pending, "running", s.Running) : [],
            "{review}"
        );
        meter.CreateObservableGauge<double>(
            "zeeq.review.oldest.age",
            () =>
                latest is { } s
                    ? Pair(
                        "state",
                        "pending",
                        Math.Max(0, s.PendingAge),
                        "running",
                        Math.Max(0, s.RunningAge)
                    )
                    : [],
            "s"
        );
        meter.CreateObservableGauge<long>(
            "zeeq.review.stalled",
            () => latest is { } s ? new Measurement<long>[] { new(s.Stalled) } : [],
            "{review}"
        );
        meter.CreateObservableGauge<long>(
            "zeeq.review.lock.anomaly",
            () => latest is { } s ? Pair("reason", "expired", s.Expired, "missing", s.Missing) : [],
            "{review}"
        );
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
                db.Database.SetCommandTimeout(2);
                latest = await db.Database.SqlQueryRaw<Snapshot>(Query).SingleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                failures.Add(1);
                logger.LogWarning(
                    ex,
                    "Review backlog observation failed ({ExceptionType})",
                    ex.GetType().Name
                );
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private static Measurement<T>[] Pair<T>(string key, string first, T a, string second, T b)
        where T : struct =>
        [
            new(a, new KeyValuePair<string, object?>(key, first)),
            new(b, new KeyValuePair<string, object?>(key, second)),
        ];
}
