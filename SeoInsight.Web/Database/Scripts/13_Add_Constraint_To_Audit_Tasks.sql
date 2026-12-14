ALTER TABLE audit_tasks
ADD CONSTRAINT uq_audit_tasks_task_name UNIQUE (task_name);