# Zeeq runtime telemetry

Use the service `zeeq` and select one environment. Compare `service.version` and
`zeeq.role` within the same region. The runtime exports via OTLP. Incoming agent
session telemetry and organization reports have separate storage and attribution.

## Investigate locally

Open the Aspire dashboard on localhost port 15010. In Metrics, select the runtime
resource and the instruments below. Use Traces to open a slow `zeeq.mcp.call`.
For a known trace, run the following command with its hexadecimal ID.

```sh
aspire otel spans --dashboard-url http://localhost:15010 --trace-id "$trace_id" --format Json
```

Inspect child SQL and HTTP spans. Section and code searches include
`documents.snippets.embed` and `documents.snippets.retrieve`. Ranking runs in the
retrieval query. A search can return useful results with `degraded=true` after
falling back to text search. Trace sampling can omit a request. Metrics are independent of trace sampling.

## Honeycomb query recipes

Use the metrics dataset. Check the actual OTLP field names, temporality and
histogram representation in staging before saving boards or activating triggers.
For cumulative counters and histogram counts, compute reset-aware increases per
instance before summing. For delta data, sum the reported increments.
Use one-minute intervals for rates. Merge histogram buckets across instances
before calculating p50, p95 and p99. Never average percentiles. If the backend
does not retain the buckets, leave those panels unavailable until ingestion is fixed.

### Service health

Compare increases of `zeeq.mcp.call.started` and the count of
`zeeq.mcp.call.duration`. Sum the latest `zeeq.mcp.call.active` across live
instances. Compare HTTP duration, runtime CPU and thread-pool queue length during
the same interval. A high active count with falling completions suggests a wait.

### MCP performance

Group duration counts and percentiles by `tool` and `action`. Split by `outcome`.
Use all completed observations as the denominator for call rates. Successful
calls include success and empty. Useful search throughput counts success only.
For searches, divide empty or degraded calls by success plus empty calls.
Use `zeeq.mcp.search.results` for returned row counts. Separate caller cancellation,
invalid requests and access failures from exceptions, timeouts and tool errors.
A tool error can include a rejected domain operation. Inspect the trace before
attributing it to a service outage.

### PR review throughput

Compare increases of `zeeq.review.accepted`, `zeeq.review.dispatch` filtered
to stage run and outcome published, and the histogram count of
`zeeq.review.production.duration` filtered to success. Compare wait, execution
and production duration histograms separately. Wait ends on first start.
Execution counts attempts. Production ends at the persisted result, before
comment delivery. Compare `zeeq.review.delivery` by kind and outcome. Inspect
`code_review.id` on traces to investigate an individual review. Reconcile final
status from Postgres using the composite key (id, created_at_utc). Retry and
crash boundaries make telemetry counts approximate.

For `zeeq.review.backlog`, `oldest.age`, `stalled` and `lock.anomaly` under
the same prefix, take the latest observation per instance. Exclude snapshots
whose `zeeq.review.snapshot.timestamp` is older than 180 seconds, then take the
maximum per state or reason. These gauges describe the same shared database.
Check missing observations separately. An expired four-minute lock can occur
during a valid thirty-minute capacity wait. Check capacity deferrals and lease
loss before treating an expired lock as a confirmed failure.

### Measurement health

Compare `zeeq.pipeline.captured`, `published`, `dropped` and `failed` under
the same prefix. Publication counts samples handed to messaging. Inspect
consumer logs for database write failures. Compare across several flush intervals.
Keep instance identity for freshness and reset handling. Check series counts by
tool, action, outcome and degradation before promoting resource labels.

## Initial warnings

- Warn on any dispatch failure in five minutes, capacity exhaustion, stalled
  pending review (30 minutes), or dropped or failed sample.
- Warn when no reporter has a successful snapshot in three minutes.
- With at least 100 calls, warn above 1% unclassified in 15 minutes or above
  5% combined exception, timeout and tool error outcomes in 10 minutes.
- With at least 50 executed searches, warn above 10% degraded in 15 minutes.

Treat these as starting thresholds. Validate volume and cost before enabling
notifications.

## GenAI content capture

Development captures chat and agent inputs and outputs by default. Other environments
default to metadata only. Set `ZEEQ_LLM_CONTENT=1` to enable content or
`ZEEQ_LLM_CONTENT=0` to disable it on each web and worker host, then restart.
Development also honors the older `ZEEQ_LOCAL_LLM_CONTENT` when the new setting
is absent. Frozen evaluations disable content on both the agent and chat client.

Enabling content can send system instructions, customer code, tool results and
model replies to the configured telemetry destinations. Check the destinations
before enabling it. For multiple backends, filter per destination in the collector.
The application preserves GenAI message attributes supplied by instrumentation.
This switch does not configure a new exporter or sanitize arbitrary logs.

## Diagnose an upstream failure

In structured logs, start with the affected service version and time window.
Look up a review or run ID, then follow the trace ID to HTTP, database and
messaging spans. Compare their durations and status codes. Inspect the original
exception, inner exceptions and stack in the structured log.

Serilog sends the same event to OTLP and production JSON stdout. Keep credentials,
payloads, prompts and document content out of log arguments and exception text
at the source. The trace processor removes selected raw payload attributes.
It does not rewrite messages or drop spans containing exception events.

## Investigate a slow search

Find the MCP span by tool and outcome. Open documents.search or
documents.snippets.search. Compare search.mode, search.length, search.limit
and results.count. Snippet spans also show scope, excluded path count and
identifier count. A degraded lookup can still return results.

On the SQL child span inspect db.operation.name, zeeq.db.parameter_count,
zeeq.db.query_template and the code call site. Only reviewed parameterized
document and snippet searches can expose a template. A missing template can
mean the SQL changed. After an EF upgrade or search change, inspect the
parameterized command locally. Verify that every caller value remains bound
before updating the SHA-256 in AddSearchTemplate. Hash the trimmed statement
without leading EF tag comments, using UTF-8 and LF line endings. Parameter values, vectors and
search text are excluded. Reproduce a plan with representative inputs on a
local database. A SQL template describes the statement, not the PostgreSQL
execution plan or the original search terms.
