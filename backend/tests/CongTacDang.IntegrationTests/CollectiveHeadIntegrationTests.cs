using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.Organization;
using CongTacDang.Application.Reports;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Position = CongTacDang.Domain.Entities.Position;

namespace CongTacDang.IntegrationTests;

/// <summary>Người phụ trách Mẫu 06: chọn trong cán bộ của đơn vị, báo cáo gắn vào hồ sơ người đó khi xét điều kiện Hoàn thành xuất sắc.</summary>
[Collection(ApiCollection.Name)]
public sealed class CollectiveHeadIntegrationTests
{
    private readonly ApiFactory _factory;

    public CollectiveHeadIntegrationTests(ApiFactory factory) => _factory = factory;

    [SkippableFact]
    public async Task M06_HeadCandidates_HeadFirst_OutsiderRejected_ReportFeedsCondition()
    {
        Skip.If(_factory.SkipReason != null, _factory.SkipReason);
        var sfx = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Guid deptId = Guid.Empty, otherDeptId = Guid.Empty, periodId = Guid.Empty, headPos = Guid.Empty;
        await _factory.WithDbAsync(async db =>
        {
            var dept = new AdministrativeDepartment { Code = $"HD-D-{sfx}", Name = $"Đội HD {sfx}" };
            dept.Path = OrgTree.BuildPath(null, dept.Id);
            var other = new AdministrativeDepartment { Code = $"HD-O-{sfx}", Name = $"Phòng khác HD {sfx}" };
            other.Path = OrgTree.BuildPath(null, other.Id);
            var period = new EvaluationPeriod
            {
                Year = 2100 + Random.Shared.Next(0, 800), Quarter = EvaluationQuarter.Quy3, Name = $"Kỳ HD {sfx}",
                StartDate = DateTime.UtcNow.AddDays(-30), EndDate = DateTime.UtcNow.AddDays(30), Status = PeriodStatus.Open,
                CriteriaSnapshot = CriteriaTestData.Snapshot(collectiveFramework: false)
            };
            var head = await db.Positions.FirstOrDefaultAsync(p => p.Name == "Trưởng trung tâm");
            if (head == null)
            {
                head = new Position { Name = "Trưởng trung tâm", Side = PositionSide.Administrative, IsLeadership = true, IsHead = true };
                db.Add(head);
            }
            db.AddRange(dept, other, period);
            await db.SaveChangesAsync();
            (deptId, otherDeptId, periodId, headPos) = (dept.Id, other.Id, period.Id, head.Id);
        });

        var head = await _factory.CreateUserAsync(deptId, fullName: $"HD Trưởng {sfx}");
        var deputy = await _factory.CreateUserAsync(deptId, fullName: $"HD Phó {sfx}");
        var outsider = await _factory.CreateUserAsync(otherDeptId, fullName: $"HD Ngoài {sfx}");
        var records = new Dictionary<Guid, Guid>();
        await _factory.WithDbAsync(async db =>
        {
            db.Add(new MemberPosition { UserId = head.Id, PositionId = headPos, DepartmentId = deptId, IsPrimary = true, ValidFrom = DateTime.UtcNow.AddYears(-1) });
            foreach (var (user, unit) in new[] { (head, deptId), (deputy, deptId), (outsider, otherDeptId) })
            {
                var record = new EvaluationRecord
                {
                    PeriodId = periodId, MemberId = user.Id, DepartmentId = unit, ApprovalAuthority = ApprovalAuthority.CoSo,
                    Status = RecordStatus.AwaitingAppraisal, WeightFrameCode = "K2"
                };
                db.Add(record);
                records[user.Id] = record.Id;
            }
            await db.SaveChangesAsync();
        });

        var manager = await _factory.CreateUserWithPermissionsAsync(PermissionCodes.CollectiveManage, PermissionCodes.EvaluationRead);
        var client = await _factory.LoginAsAsync(manager.Username, manager.Password, distinctClientIp: true);

        var candidates = (await DataAsync(await client.GetAsync(
            $"/api/evaluations/collective-records/head-candidates?periodId={periodId}&departmentId={deptId}"))).EnumerateArray().ToList();
        Assert.Equal(new[] { head.Id, deputy.Id }, candidates.Select(c => c.GetProperty("memberId").GetGuid()));
        Assert.True(candidates[0].GetProperty("isHead").GetBoolean());
        Assert.False(candidates[1].GetProperty("isHead").GetBoolean());

        Dictionary<string, object?> M06(Guid headId) => new()
        {
            ["periodId"] = periodId, ["form"] = "M06", ["departmentId"] = deptId, ["headId"] = headId, ["subjectName"] = "Tập thể HD",
            ["generalCriteriaScore"] = 27, ["taskCriteriaScore"] = 63, ["selfProposedGrade"] = "HoanThanhTot",
            ["sections"] = new Dictionary<string, string> { [Hd03FormCatalog.Form06AssignedCode] = "5", [Hd03FormCatalog.Form06OnTimeCode] = "5" }
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/evaluations/collective-records", M06(outsider.Id))).StatusCode);

        // Cấp phó phụ trách lĩnh vực: báo cáo gắn vào hồ sơ của người được chọn, không phải người đứng đầu.
        var created = await DataAsync(await client.PostAsJsonAsync("/api/evaluations/collective-records", M06(deputy.Id)));
        Assert.Equal(deputy.Id, created.GetProperty("headId").GetGuid());
        Assert.Equal("Met", await UnitConditionAsync(client, records[deputy.Id]));
        Assert.NotEqual("Met", await UnitConditionAsync(client, records[head.Id]));
    }

    private static async Task<string?> UnitConditionAsync(HttpClient client, Guid recordId)
    {
        var conditions = await DataAsync(await client.GetAsync($"/api/evaluations/records/{recordId}/excellence-conditions"));
        return conditions.GetProperty("final").EnumerateArray()
            .Single(c => c.GetProperty("code").GetString() == "II").GetProperty("state").GetString();
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("data").Clone();
    }
}
