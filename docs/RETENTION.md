# Retention metrics

The API runs a daily, batched retention pass when `Retention__Enabled=true`.
It deliberately touches only technical data:

- published `media_job_outbox` rows older than `Retention__MediaOutboxDays`;
- finished `test_report_runs` older than `Retention__TestReportDays`;
- expired or revoked `auth_tokens` older than `Retention__AuthTokenGraceDays`;
- old market snapshots, compacting their full payload after
  `Retention__MarketSnapshotFullTextDays`.
- `audit_logs` older than `Retention__AuditLogDays`;
- terminal `workflow_runs` older than `Retention__WorkflowRunDays` when no export,
  media, promo-video, child-run, or other dependent artifact still references them;
  their `workflow_node_runs` are removed in the same batch.

Invoices, subscriptions, users, API keys, active workflows, and referenced workflow history are not deleted by this pass.
The cleanup is bounded by `Retention__BatchSize` and can continue on the next run.
Market snapshot compaction uses `Retention__MarketSnapshotBatchSize` because those rows carry larger JSON payloads.

Each pass writes a structured `Retention pass completed` log with row counts, duration, and
PostgreSQL relation sizes before and after the pass. It also emits the `APCS.Retention` meter:

- `retention_media_outbox_rows_deleted`;
- `retention_test_report_rows_deleted`;
- `retention_auth_token_rows_deleted`;
- `retention_market_snapshot_rows_compacted`;
- `retention_audit_log_rows_deleted`;
- `retention_workflow_run_rows_deleted`;
- `retention_cleanup_duration_ms`;
- `retention_run_failures`.

These values provide the before/after evidence for storage reduction, cleanup throughput and
operational cost. Relation size may not decrease immediately after deletion until PostgreSQL
vacuum/reuse; the row counters and log sizes should therefore be read together.
