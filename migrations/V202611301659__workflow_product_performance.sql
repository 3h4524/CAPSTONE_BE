ALTER TABLE public.workflow_runs
    ADD COLUMN first_started_at timestamptz,
    ADD COLUMN first_completed_at timestamptz,
    ADD CONSTRAINT workflow_runs_first_completion_check CHECK (
        first_completed_at IS NULL OR
        (first_started_at IS NOT NULL AND first_completed_at >= first_started_at)
    );

CREATE INDEX idx_workflow_runs_first_completed_at
    ON public.workflow_runs (first_completed_at, id)
    WHERE first_completed_at IS NOT NULL;

CREATE TABLE public.workflow_node_attempts (
    id uuid PRIMARY KEY,
    workflow_node_run_id uuid NOT NULL REFERENCES public.workflow_node_runs (id),
    attempt_number integer NOT NULL CHECK (attempt_number > 0),
    trigger text NOT NULL CHECK (trigger IN ('initial', 'auto_retry', 'manual_retry', 'regenerate')),
    status text NOT NULL CHECK (status IN ('queued', 'running', 'succeeded', 'failed', 'cancelled')),
    requested_at timestamptz NOT NULL,
    started_at timestamptz,
    finished_at timestamptz,
    failure_stage text,
    error_code text,
    error_summary text,
    UNIQUE (workflow_node_run_id, attempt_number),
    CHECK (started_at IS NULL OR started_at >= requested_at),
    CHECK (finished_at IS NULL OR finished_at >= COALESCE(started_at, requested_at))
);
