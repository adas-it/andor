namespace Andor.Tasks.Domain;

/// <summary>Reusable planning template saved by the family (for assets or projects).</summary>
public sealed class PlanTemplate
{
    private PlanTemplate()
    {
    }

    public PlanTemplate(
        Guid accountId,
        string name,
        PlanSubjectType kind,
        string templateKey,
        string color,
        string tasksJson,
        DateTime utcNow)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
        Name = name.Trim();
        Kind = kind;
        TemplateKey = templateKey.Trim();
        Color = color.Trim();
        TasksJson = tasksJson;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public PlanSubjectType Kind { get; private set; }
    public string TemplateKey { get; private set; } = string.Empty;
    public string Color { get; private set; } = string.Empty;
    public string TasksJson { get; private set; } = "[]";
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
}
