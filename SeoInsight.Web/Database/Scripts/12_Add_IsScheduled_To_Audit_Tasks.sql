-- ============================================================================
-- MIGRATION 12: Add is_scheduled Boolean to audit_tasks & default setting
-- Default value is FALSE; configurable from dashboard_settings
-- ============================================================================

ALTER TABLE audit_tasks
    ADD COLUMN IF NOT EXISTS is_scheduled BOOLEAN NOT NULL DEFAULT FALSE;

INSERT INTO dashboard_settings (setting_key, setting_value, description)
VALUES (
    'default_is_scheduled',
    'false',
    'Default isScheduled boolean value applied when creating a new task.'
)
ON CONFLICT (setting_key) DO NOTHING;
