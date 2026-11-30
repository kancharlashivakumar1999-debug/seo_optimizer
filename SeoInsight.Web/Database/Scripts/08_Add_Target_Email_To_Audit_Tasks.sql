-- ============================================================================
-- MIGRATION 08: Add Target Email / User Email to Audit Tasks
-- Allows associating a notification / owner email with each audit task
-- ============================================================================

ALTER TABLE audit_tasks 
    ADD COLUMN IF NOT EXISTS target_email VARCHAR(255) DEFAULT '';

-- Optional index for faster lookups if filtering tasks by email
CREATE INDEX IF NOT EXISTS idx_audit_tasks_target_email ON audit_tasks (target_email) WHERE is_active = TRUE;
