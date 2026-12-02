-- ============================================================================
-- MIGRATION 09: Create Method Audit Logs Table
-- Captures step-by-step execution traces, accuracy metrics, timings, and errors
-- for controller/service methods (starting with StartAnalyzing).
-- ============================================================================

CREATE TABLE IF NOT EXISTS method_audit_logs (
    log_id UUID PRIMARY KEY DEFAULT generate_uuid_v7(),
    trace_id UUID NOT NULL,
    correlation_id VARCHAR(100),
    controller_name VARCHAR(150) NOT NULL,
    method_name VARCHAR(150) NOT NULL,
    step_order INT NOT NULL DEFAULT 1,
    step_name VARCHAR(200) NOT NULL,
    step_status VARCHAR(30) NOT NULL
        CHECK (step_status IN ('Started', 'Success', 'Warning', 'Skipped', 'Failed')),
    log_level VARCHAR(20) NOT NULL DEFAULT 'Information'
        CHECK (log_level IN ('Information', 'Warning', 'Error')),
    task_id UUID,
    run_id UUID,
    duration_ms BIGINT,
    accuracy_metrics JSONB NOT NULL DEFAULT '{}'::jsonb,
    message TEXT,
    error_details TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp()
);

CREATE INDEX IF NOT EXISTS idx_method_audit_logs_trace
    ON method_audit_logs (trace_id, step_order ASC);

CREATE INDEX IF NOT EXISTS idx_method_audit_logs_method_created
    ON method_audit_logs (method_name, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_method_audit_logs_run
    ON method_audit_logs (run_id, step_order ASC)
    WHERE run_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_method_audit_logs_status_level
    ON method_audit_logs (step_status, log_level, created_at DESC);
