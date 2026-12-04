using SeoInsight.Web.Models.Dtos;
using SeoInsight.Web.Repositories.Interfaces;
using SeoInsight.Web.Services.Interfaces;

namespace SeoInsight.Web.Services.Implementations;

public sealed class ScheduledTaskService : IScheduledTaskService
{
    private readonly ISeoAuditRepository _auditRepository;

    public ScheduledTaskService(ISeoAuditRepository auditRepository)
    {
        _auditRepository = auditRepository;
    }

    public async Task<List<ScheduledTaskDto>> GetScheduledTaskDetailsAsync(CancellationToken ct = default)
    {
        var tasks = await _auditRepository.GetScheduledTaskDetailsAsync(ct);
        return tasks.ToList();
    }
}
