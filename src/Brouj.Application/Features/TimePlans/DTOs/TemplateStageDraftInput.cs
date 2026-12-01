namespace Brouj.Application.Features.TimePlans.DTOs;

public class TemplateStageDraftInput
{
    public Guid? StageTemplateId { get; init; }

    public string Name { get; init; } = string.Empty;

    public DateTimeOffset? DeliveryDate { get; init; }

    public IReadOnlyList<StageItemDraftInput> Items { get; init; } = [];
}
