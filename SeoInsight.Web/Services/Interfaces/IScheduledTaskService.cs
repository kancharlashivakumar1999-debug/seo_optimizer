using SeoInsight.Web.Models.Dtos;

namespace SeoInsight.Web.Services.Interfaces;

public interface IScheduledTaskService
{
    Task<List<ScheduledTaskDto>> GetScheduledTaskDetailsAsync(CancellationToken ct = default);
}
