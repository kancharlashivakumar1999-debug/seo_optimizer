namespace SeoInsight.Web.Models.Dtos;

public sealed class ScheduledTaskDto
{
    public Guid TaskId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}
