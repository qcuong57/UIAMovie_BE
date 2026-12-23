# RabbitMQ ViewTracking: analytics and production operations

Research date: 2026-12-22

## Current UIAMovie baseline

- PostgreSQL `MovieViewSessions` and `TvShowViewSessions` are the source of truth. `ViewStatsRepository` aggregates these tables for daily, top-content, and genre statistics. Trending queries also read counted view sessions.
- `PlaybackTelemetryEvents` already holds playback QoE events and powers a playback telemetry dashboard. `SystemMetricsService` captures API/DB measurements in process memory, while OpenTelemetry is configured to export when an OTLP endpoint exists.
- The RabbitMQ view consumer writes one `ProcessedViewEvents` row per counted-view event. This is an idempotent event ledger/projection, not yet a replacement for the existing view-stat queries or a materialized daily aggregate.
- Outbox publisher and view consumer currently run as hosted services in the API process when `RabbitMq:Uri` is configured.

## What production operations should cover

### Delivery correctness

1. Keep the PostgreSQL Outbox transaction as the source-to-broker handoff. RabbitMQ publisher confirms show broker acceptance; they do not alone prove that a message was routed. With `mandatory=true`, unroutable messages are returned, and the .NET client requires a `BasicReturn` handler to observe those returns. The current publisher enables confirmation tracking and `mandatory`, but should verify returned messages are surfaced as a publish failure before setting `PublishedAtUtc` ([RabbitMQ confirms](https://www.rabbitmq.com/docs/confirms), [.NET client guide](https://www.rabbitmq.com/client-libraries/dotnet-api-guide), [RabbitMQ publishers](https://www.rabbitmq.com/docs/publishers)).
2. Consumers should ACK after the PostgreSQL transaction commits. The existing `ProcessedViewEvents` primary key provides deduplication for redelivery after commit-before-ACK. RabbitMQ explicitly requires consumers to handle redelivery and recommends idempotence ([consumer acknowledgements](https://www.rabbitmq.com/docs/confirms), [reliability guide](https://www.rabbitmq.com/docs/reliability)).
3. Do not use immediate `Nack(requeue=true)` indefinitely for a persistent database failure: RabbitMQ warns that requeue loops can consume bandwidth and CPU. Use delayed retry (retry queue with TTL/dead-letter routing, or an application retry schedule) and a poison-message terminal route. For quorum queues, `basic.reject` increments delivery count; `basic.nack` does not, which matters if relying on a quorum delivery limit ([negative acknowledgements](https://www.rabbitmq.com/docs/nack), [dead lettering](https://www.rabbitmq.com/docs/dlx)).
4. The current consumer manually republishes invalid payloads to a DLX with publisher confirms before ACKing the source delivery. Preserve that ordering; it avoids ACKing the original before the dead-letter copy is accepted.

### Topology and availability

- Keep one durable queue per consumer. The topic exchange may be shared, but queues should reflect subscription semantics so adding an analytics consumer does not compete with another consumer for the same messages.
- For production that requires broker-node failure tolerance, ask the CloudAMQP plan/provider whether the queue can be provisioned as a quorum queue and confirm its region/replication guarantees. RabbitMQ describes quorum queues as durable replicated queues using Raft; a 3-member queue tolerates one node failure. This is a decision based on availability needs, not a free-plan default ([quorum queues](https://www.rabbitmq.com/docs/quorum-queues)).
- Apply queue length/TTL, DLX, and delivery-limit settings as operator policies where supported. Policies are easier to change operationally than hard-coded queue arguments; queue limits can drop or dead-letter messages when reached, so set and alert on them deliberately ([queue length limits](https://www.rabbitmq.com/docs/maxlength), [DLX](https://www.rabbitmq.com/docs/dlx)).
- The .NET client supports automatic connection and topology recovery, but initial connection failure is not covered by automatic recovery. The publisher retry loop and consumer startup reconnect loop are therefore necessary. Recovery also cannot repair a channel-level protocol exception; incompatible redeclaration or other semantic channel failures need explicit operator visibility ([RabbitMQ .NET client recovery](https://www.rabbitmq.com/client-libraries/dotnet-api-guide)).

### Monitoring and alerting

Use the CloudAMQP management UI for initial/manual checks. For ongoing monitoring, use the provider's available metrics integration or RabbitMQ Prometheus-compatible metrics if the plan exposes it. Key queue signals include `messages_ready`, `messages_unacknowledged`, publish/delivery/ack rates, consumer count, redelivery count, and consumer capacity. Consumer capacity is a hint for deciding whether to add consumers or adjust processing/prefetch, not a standalone health verdict ([RabbitMQ monitoring](https://www.rabbitmq.com/docs/monitoring), [Prometheus metrics](https://www.rabbitmq.com/docs/prometheus), [consumer capacity](https://www.rabbitmq.com/docs/consumers)).

Add application metrics via `System.Diagnostics.Metrics`/OpenTelemetry for:

- Outbox pending count and age of oldest unpublished event.
- Publish confirms, returned/unroutable messages, publish failures, and retry attempts.
- Consumer processed count, processing duration, duplicate count, retry/requeue count, and DLQ count.
- The RabbitMQ queue depth and consumer count can come from broker metrics; avoid polling the management HTTP API at high frequency from the API process.

Use low-cardinality labels such as event type and outcome. Do not label metrics with content IDs, guest IDs, user IDs, exception text, or broker URI. OpenTelemetry's RabbitMQ semantic convention defines destination as exchange + routing key + queue; follow it when adding messaging spans/metrics and keep convention versioning stable ([RabbitMQ messaging semantic conventions](https://opentelemetry.io/docs/specs/semconv/messaging/rabbitmq/), [messaging semantic conventions](https://opentelemetry.io/docs/specs/semconv/messaging/)).

## Reuse existing analytics or add more?

**Reuse existing analytics for product reporting.** `ViewStatsRepository` already computes daily views, watch seconds, unique users, top content, and genre shares from authoritative view sessions. `PlaybackTelemetryRepository` is the appropriate current store/dashboard for playback starts, completions, watch progress, and errors. Avoid switching these dashboards to the Rabbit projection until it has equivalent semantics and reconciliation checks.

**Use the Rabbit consumer for asynchronous downstream work.** `ProcessedViewEvents` currently provides a durable, deduplicated per-event ledger. It can later feed a materialized daily aggregate, search/recommendation signals, or an external analytics warehouse without putting that work on the heartbeat request. If adding a daily aggregate, update it in the same transaction as the inbox/event receipt, keyed by `(ContentType, ContentId, ViewDate)`, so duplicate deliveries cannot increment twice.

**Reuse existing system observability, but add Rabbit-specific metrics.** OpenTelemetry and `SystemMetricsService` already cover API/DB/process behavior. They do not currently show Outbox age, Rabbit publish returns, consumer processing, or DLQ growth. Add these around the shared publisher/consumer; keep broker infrastructure metrics in CloudAMQP/RabbitMQ monitoring.

## Suggested rollout order

1. Fix and test mandatory unroutable-return handling in the publisher.
2. Add delayed bounded consumer retries and an explicit poison-message/DLQ policy.
3. Add Outbox cleanup with a documented retention period; retain `ProcessedViewEvents` according to analytics/data-retention needs.
4. Add low-cardinality OTel counters/histograms and an alert on oldest Outbox age, growing ready queue, zero consumers, or DLQ growth.
5. Decide whether Rabbit workers should remain in the API host or move to a separate Render worker service. Separate deployment allows independent scaling/restarts; keep DB and Rabbit settings identical and avoid running the same consumer twice unless competing consumers are intended.
6. Only after measuring query volume should the existing admin view reports be moved to a materialized aggregate. Reconcile it against `MovieViewSessions`/`TvShowViewSessions` before changing report results.

## Sources

- [RabbitMQ consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- [RabbitMQ reliability guide](https://www.rabbitmq.com/docs/reliability)
- [RabbitMQ negative acknowledgements](https://www.rabbitmq.com/docs/nack)
- [RabbitMQ dead-letter exchanges](https://www.rabbitmq.com/docs/dlx)
- [RabbitMQ quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
- [RabbitMQ monitoring](https://www.rabbitmq.com/docs/monitoring)
- [RabbitMQ Prometheus metrics](https://www.rabbitmq.com/docs/prometheus)
- [RabbitMQ consumers and consumer capacity](https://www.rabbitmq.com/docs/consumers)
- [RabbitMQ .NET/C# client API guide](https://www.rabbitmq.com/client-libraries/dotnet-api-guide)
- [OpenTelemetry RabbitMQ semantic conventions](https://opentelemetry.io/docs/specs/semconv/messaging/rabbitmq/)
