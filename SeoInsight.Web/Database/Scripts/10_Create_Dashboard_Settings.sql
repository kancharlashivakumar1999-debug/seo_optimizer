-- ============================================================================
-- MIGRATION 10: Create Dashboard Settings Table
-- Stores configurable UI/dashboard preferences in PostgreSQL
-- ============================================================================

CREATE TABLE IF NOT EXISTS dashboard_settings (
    setting_key VARCHAR(100) PRIMARY KEY,
    setting_value VARCHAR(500) NOT NULL,
    description TEXT,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
    updated_by VARCHAR(100) DEFAULT 'System'
);

INSERT INTO dashboard_settings (setting_key, setting_value, description)
VALUES (
    'dashboard_analyze_count',
    '6',
    'Number of latest tasks/analyzers (ordered by created_at DESC) to display in Dashboard Average Rank chart and Tasks Overview.'
)
ON CONFLICT (setting_key) DO NOTHING;
