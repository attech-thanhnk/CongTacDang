using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.DTOs;

namespace CongTacDang.Application.Services;

/// <summary>Cấu hình nhắc việc (<c>Notifications:*</c>).</summary>
public sealed class NotificationOptions
{
    /// <summary>Số ngày trước hạn bắt đầu báo "sắp tới hạn".</summary>
    public int DueSoonDays { get; set; } = 2;
}

/// <summary>Số việc trên chuông nhắc việc, tính khi tải.</summary>
public interface INotificationService
{
    Task<NotificationSummaryDto> GetSummaryAsync(CancellationToken ct = default);
}

/// <summary>Cùng nguồn với trang "Việc cần xử lý" (đã lọc quyền/phạm vi); không gửi email, không đẩy thời gian thực.</summary>
public sealed class NotificationService : INotificationService
{
    private const int MaxItems = 20;

    private readonly IEvaluationWorkflowService _workflow;
    private readonly NotificationOptions _options;

    public NotificationService(IEvaluationWorkflowService workflow, NotificationOptions options)
    {
        _workflow = workflow;
        _options = options;
    }

    /// <inheritdoc />
    public async Task<NotificationSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var queue = await _workflow.GetWorkQueueAsync(null, ct);
        var today = EvaluationMapping.Today(DateTime.UtcNow);
        var dueSoonDays = Math.Max(0, _options.DueSoonDays);
        var postPublishCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            PostPublishWorkQueue.AppealsGroup, PostPublishWorkQueue.ImprovementPlansGroup, PostPublishWorkQueue.PlanAcknowledgementGroup,
            PostPublishWorkQueue.UnassignedAppealsGroup, PostPublishWorkQueue.AppealAnswersGroup
        };

        var stepGroups = queue.Groups.Where(g => !postPublishCodes.Contains(g.Step)).ToList();
        var stepItems = stepGroups.SelectMany(g => g.Items.Select(i => (Group: g, Item: i))).ToList();
        bool IsDueSoon(WorkQueueItemDto i) =>
            !i.Overdue && i.Deadline is { } d && d >= today && d.DayNumber - today.DayNumber <= dueSoonDays;

        int CountOf(string code) => queue.Groups.FirstOrDefault(g => g.Step == code)?.Count ?? 0;

        var summary = new NotificationSummaryDto
        {
            Total = queue.Total,
            PendingSteps = stepItems.Count,
            Overdue = stepItems.Count(x => x.Item.Overdue),
            DueSoon = stepItems.Count(x => IsDueSoon(x.Item)),
            Appeals = CountOf(PostPublishWorkQueue.AppealsGroup),
            ImprovementPlans = CountOf(PostPublishWorkQueue.ImprovementPlansGroup),
            PlansToAcknowledge = CountOf(PostPublishWorkQueue.PlanAcknowledgementGroup),
            UnassignedAppeals = CountOf(PostPublishWorkQueue.UnassignedAppealsGroup),
            AppealAnswers = CountOf(PostPublishWorkQueue.AppealAnswersGroup),
            DueSoonDays = dueSoonDays
        };

        // Thứ tự ưu tiên: quá hạn → sắp tới hạn → kiến nghị chưa có người xử lý → kiến nghị → kế hoạch → xác nhận → trả lời kiến nghị → việc khác.
        var items = new List<NotificationItemDto>();
        items.AddRange(stepItems.Where(x => x.Item.Overdue).OrderBy(x => x.Item.Deadline)
            .Select(x => StepItem("overdue", x.Group, x.Item, $"Quá hạn {x.Group.StepName.ToLowerInvariant()}")));
        items.AddRange(stepItems.Where(x => IsDueSoon(x.Item)).OrderBy(x => x.Item.Deadline)
            .Select(x => StepItem("dueSoon", x.Group, x.Item, $"Sắp tới hạn: {x.Group.StepName}")));
        foreach (var (code, kind) in new[]
                 {
                     (PostPublishWorkQueue.UnassignedAppealsGroup, "appealUnassigned"),
                     (PostPublishWorkQueue.AppealsGroup, "appeal"),
                     (PostPublishWorkQueue.ImprovementPlansGroup, "improvementPlan"),
                     (PostPublishWorkQueue.PlanAcknowledgementGroup, "acknowledge")
                 })
        {
            var group = queue.Groups.FirstOrDefault(g => g.Step == code);
            if (group != null)
            {
                items.AddRange(group.Items.Select(i =>
                {
                    var item = StepItem(kind, group, i, group.StepName, $"{i.FullName} · {i.StatusDisplayName}");
                    // Người gán vai trò có thể không xem được hồ sơ và tài khoản: dẫn tới trang Người thực hiện của việc xử lý kiến nghị.
                    if (code == PostPublishWorkQueue.UnassignedAppealsGroup)
                        item.Link = "/admin/performers?permission=" + PermissionCodes.EvaluationAppealResolve;
                    return item;
                }));
            }
        }
        var answers = queue.Groups.FirstOrDefault(g => g.Step == PostPublishWorkQueue.AppealAnswersGroup);
        if (answers != null)
            items.AddRange(answers.Items.Select(i => StepItem("appealAnswered", answers, i,
                i.Status == PostPublishWorkQueue.AppealDoneStatus
                    ? $"Kiến nghị về hồ sơ {i.PeriodName} đã xử lý xong"
                    : $"Kiến nghị về hồ sơ {i.PeriodName} đã được trả lời",
                i.StatusDisplayName)));
        items.AddRange(stepItems.Where(x => !x.Item.Overdue && !IsDueSoon(x.Item))
            .Select(x => StepItem("pending", x.Group, x.Item, x.Group.StepName)));

        summary.Items = items.Take(MaxItems).ToList();
        return summary;
    }

    private static NotificationItemDto StepItem(string kind, WorkQueueGroupDto group, WorkQueueItemDto item, string title, string? detail = null) => new()
    {
        Kind = kind,
        Title = title,
        Detail = detail ?? $"{item.FullName}{(item.IsOwnRecord ? " (hồ sơ của bạn)" : string.Empty)} · {item.PeriodName}",
        Link = LinkOf(group, item),
        Deadline = item.Deadline
    };

    // Việc là phiếu, biên bản: người làm có thể không xem được hồ sơ nên dẫn thẳng tới phiếu, biên bản.
    private static string LinkOf(WorkQueueGroupDto group, WorkQueueItemDto item) => item.FormId switch
    {
        { } formId when group.Step == CalibrationService.WorkQueueGroup => $"/quality-control/calibrations/{formId}",
        { } formId when group.Step == ControlCheckService.WorkQueueGroup => $"/quality-control/control-checks/{formId}",
        { } formId => $"/crosschecks/{formId}",
        // Chưa có biên bản, phiếu: dẫn tới danh sách để lập mới.
        null when group.Step == CalibrationService.WorkQueueGroup => "/quality-control?tab=calibration",
        null when group.Step == ControlCheckService.WorkQueueGroup => "/quality-control?tab=control",
        _ => $"/evaluations/{item.RecordId}"
    };
}
