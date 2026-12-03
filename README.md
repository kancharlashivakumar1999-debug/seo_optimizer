# seo_optimizer
Engine for analyzing and optimizing SEO content

## Weekly scheduled analysis

Configure a weekly Power Automate recurrence to send an HTTP `POST` request to
`/api/powerflow/scheduled-run` (use the deployed application's base URL). The endpoint
loads active tasks, runs the existing SERP workflow, and starts the existing RAG analysis
for each task. Scheduled runs skip the `SerpCompleted` webhook that starts the approval
flow; the `AnalysisCompleted` webhook remains enabled so the analysis report is sent for
each task. The response includes the per-task run and analysis results, plus any failures.
