using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.Organization;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CongTacDang.IntegrationTests;

/// <summary>Toàn vẹn hồ sơ tập thể và biên bản: trùng hồ sơ, kỳ đóng, phiên bản, cờ <c>canAttach</c>, số có mặt.</summary>
[Collection(ApiCollection.Name)]
public sealed class CollectiveIntegrityIntegrationTests
{
    private readonly ApiFactory _factory;

    public CollectiveIntegrityIntegrationTests(ApiFactory factory) => _factory = factory;

    private void SkipIfNoDatabase() => Skip.If(_factory.SkipReason != null, _factory.SkipReason);

    private sealed record Setup(Guid PeriodId, Guid CellId, Guid RecordId, HttpClient Manager, HttpClient Reader);

    private async Task<Setup> CreateAsync()
    {
        var sfx = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Guid periodId = Guid.Empty, cellId = Guid.Empty;
        await _factory.WithDbAsync(async db =>
        {
            var cell = new PartyCell { Code = $"CI-{sfx}", Name = $"Chi bộ CI {sfx}" };
            cell.Path = OrgTree.BuildPath(null, cell.Id);
            var period = new EvaluationPeriod
            {
                Year = 2100 + Random.Shared.Next(0, 800), Quarter = EvaluationQuarter.Quy2, Name = $"Kỳ CI {sfx}",
                StartDate = DateTime.UtcNow.AddDays(-30), EndDate = DateTime.UtcNow.AddDays(30), Status = PeriodStatus.Open,
                CriteriaSnapshot = CriteriaTestData.Snapshot(collectiveFramework: false)
            };
            db.AddRange(cell, period);
            await db.SaveChangesAsync();
            (periodId, cellId) = (period.Id, cell.Id);
        });

        var member = await _factory.CreateUserAsync(partyCellId: cellId);
        var recordId = Guid.Empty;
        await _factory.WithDbAsync(async db =>
        {
            var record = new EvaluationRecord
            {
                PeriodId = periodId, MemberId = member.Id, PartyCellId = cellId, ApprovalAuthority = ApprovalAuthority.CoSo,
                Status = RecordStatus.AwaitingCollective, WeightFrameCode = "K2"
            };
            db.Add(record);
            await db.SaveChangesAsync();
            recordId = record.Id;
        });

        var managerRole = await _factory.CreateRoleAsync(
            PermissionCodes.CollectiveManage, PermissionCodes.EvaluationRead, PermissionCodes.MeetingManage, PermissionCodes.MeetingRead);
        var readerRole = await _factory.CreateRoleAsync(PermissionCodes.EvaluationRead);
        var manager = await _factory.CreateUserAsync();
        var reader = await _factory.CreateUserAsync();
        await _factory.AssignAsync(manager.Id, managerRole.Id, RoleScopeType.PartyCell, cellId);
        await _factory.AssignAsync(reader.Id, readerRole.Id, RoleScopeType.PartyCell, cellId);
        return new Setup(periodId, cellId, recordId,
            await _factory.LoginAsAsync(manager.Username, manager.Password, distinctClientIp: true),
            await _factory.LoginAsAsync(reader.Username, reader.Password, distinctClientIp: true));
    }

    private static Dictionary<string, object?> Collective(Setup s, string form) => new()
    {
        ["periodId"] = s.PeriodId, ["form"] = form, ["partyCellId"] = s.CellId, ["subjectName"] = "Chi ủy kiểm tra",
        ["generalCriteriaScore"] = 25, ["taskCriteriaScore"] = 60, ["selfProposedGrade"] = "HoanThanhTot"
    };

    [SkippableFact]
    public async Task CollectiveTracking_ListsCellsInScope_WithFormStatus_AndDoesNotBlock()
    {
        SkipIfNoDatabase();
        var s = await CreateAsync();

        var before = await DataAsync(await s.Reader.GetAsync($"/api/evaluations/collective-records/tracking?periodId={s.PeriodId}"));
        var rowBefore = Assert.Single(before.GetProperty("rows").EnumerateArray());
        Assert.Equal(s.CellId, rowBefore.GetProperty("partyCellId").GetGuid());
        Assert.False(rowBefore.GetProperty("complete").GetBoolean());
        // Kỳ ở tương lai nên chưa quá hạn (quá hạn đã kiểm ở test đơn vị).
        Assert.False(rowBefore.GetProperty("overdue").GetBoolean());
        Assert.All(rowBefore.GetProperty("forms").EnumerateArray(), f => Assert.Equal(JsonValueKind.Null, f.GetProperty("recordId").ValueKind));

        Assert.Equal(HttpStatusCode.OK, (await s.Manager.PostAsJsonAsync("/api/evaluations/collective-records", Collective(s, "M07"))).StatusCode);

        var after = await DataAsync(await s.Reader.GetAsync($"/api/evaluations/collective-records/tracking?periodId={s.PeriodId}"));
        var forms = Assert.Single(after.GetProperty("rows").EnumerateArray()).GetProperty("forms").EnumerateArray().ToList();
        Assert.Equal("Submitted", forms[1].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, forms[0].GetProperty("status").ValueKind);
    }

    [SkippableFact]
    public async Task CollectiveRecord_UniquePerOrg_VersionRequired_ClosedPeriodBlocked_CanAttachFollowsAttachmentRule()
    {
        SkipIfNoDatabase();
        var s = await CreateAsync();

        var created = await DataAsync(await s.Manager.PostAsJsonAsync("/api/evaluations/collective-records", Collective(s, "M07")));
        var id = created.GetProperty("id").GetGuid();
        Assert.True(created.GetProperty("canAttach").GetBoolean());

        // Tạo trùng Mẫu 07 cho cùng tổ chức (DepartmentId luôn NULL) → 409 với thông báo rõ ràng.
        var duplicate = await s.Manager.PostAsJsonAsync("/api/evaluations/collective-records", Collective(s, "M07"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("đã có hồ sơ", await MessageAsync(duplicate));

        // CSDL cũng chặn (chỉ mục duy nhất coi NULL là bằng nhau).
        await _factory.WithDbAsync(async db =>
        {
            db.Add(new CollectiveEvaluationRecord
            {
                PeriodId = s.PeriodId, Form = CollectiveEvaluationForm.M07, PartyCellId = s.CellId, SubjectName = "Trùng trực tiếp"
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });

        // Danh sách và chi tiết: người chỉ có quyền xem không đính kèm được.
        var readerList = await DataAsync(await s.Reader.GetAsync($"/api/evaluations/collective-records?periodId={s.PeriodId}"));
        Assert.False(Assert.Single(readerList.EnumerateArray()).GetProperty("canAttach").GetBoolean());
        var managerList = await DataAsync(await s.Manager.GetAsync($"/api/evaluations/collective-records?periodId={s.PeriodId}"));
        Assert.True(Assert.Single(managerList.EnumerateArray()).GetProperty("canAttach").GetBoolean());

        // Sửa không gửi phiên bản → 400; gửi phiên bản → được.
        var noVersion = await s.Manager.PutAsJsonAsync($"/api/evaluations/collective-records/{id}", Collective(s, "M07"));
        Assert.Equal(HttpStatusCode.BadRequest, noVersion.StatusCode);
        Assert.Contains("phiên bản", await MessageAsync(noVersion));
        var body = Collective(s, "M07");
        body["version"] = created.GetProperty("version").GetUInt32();
        Assert.Equal(HttpStatusCode.OK, (await s.Manager.PutAsJsonAsync($"/api/evaluations/collective-records/{id}", body)).StatusCode);

        // Kỳ đã đóng: không tạo hồ sơ mới, không còn đính kèm được.
        await _factory.WithDbAsync(async db =>
        {
            var period = await db.EvaluationPeriods.SingleAsync(p => p.Id == s.PeriodId);
            period.Status = PeriodStatus.Closed;
            await db.SaveChangesAsync();
        });
        var closedCreate = await s.Manager.PostAsJsonAsync("/api/evaluations/collective-records", Collective(s, "M08"));
        Assert.Equal(HttpStatusCode.Conflict, closedCreate.StatusCode);
        Assert.Contains("đã đóng", await MessageAsync(closedCreate));
        var closedDetail = await DataAsync(await s.Manager.GetAsync($"/api/evaluations/collective-records/{id}"));
        Assert.False(closedDetail.GetProperty("canAttach").GetBoolean());
    }

    [SkippableFact]
    public async Task Meeting_Form12_WithVoteResults_PresentCountCannotDropBelowBallots()
    {
        SkipIfNoDatabase();
        var s = await CreateAsync();
        var request = new Dictionary<string, object?>
        {
            ["periodId"] = s.PeriodId, ["partyCellId"] = s.CellId, ["stage"] = "B4_DECISION", ["formCode"] = "M12",
            ["meetingType"] = "Hội nghị cấp ủy", ["location"] = "Phòng họp",
            ["startedAt"] = new DateTime(2026, 9, 14, 1, 0, 0, DateTimeKind.Utc),
            ["invitedCount"] = 7, ["presentCount"] = 6, ["absentCount"] = 1
        };
        var created = await DataAsync(await s.Manager.PostAsJsonAsync("/api/evaluations/meetings", request));
        var meetingId = created.GetProperty("id").GetGuid();

        // Kết quả kiểm phiếu ghi vào biên bản Mẫu 12: 5 phiếu.
        await _factory.WithDbAsync(async db =>
        {
            db.Add(new EvaluationMeetingVoteSummary { MeetingId = meetingId, RecordId = s.RecordId, VotesGood = 4, VotesSatisfactory = 1 });
            await db.SaveChangesAsync();
        });
        var current = await DataAsync(await s.Manager.GetAsync($"/api/evaluations/meetings/{meetingId}"));

        request["version"] = current.GetProperty("version").GetUInt32();
        request["presentCount"] = 4;
        var tooFew = await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{meetingId}", request);
        Assert.Equal(HttpStatusCode.BadRequest, tooFew.StatusCode);
        Assert.Contains("tổng số phiếu", await MessageAsync(tooFew));

        request["presentCount"] = 5;
        Assert.Equal(HttpStatusCode.OK, (await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{meetingId}", request)).StatusCode);
    }

    [SkippableFact]
    public async Task Meeting_Unused_ChangeStageAndDelete_UsedLocked()
    {
        SkipIfNoDatabase();
        var s = await CreateAsync();
        Dictionary<string, object?> Request(string stage) => new()
        {
            ["periodId"] = s.PeriodId, ["partyCellId"] = s.CellId, ["stage"] = stage, ["formCode"] = "M12",
            ["meetingType"] = "Hội nghị", ["location"] = "Phòng họp",
            ["startedAt"] = new DateTime(2026, 9, 14, 1, 0, 0, DateTimeKind.Utc),
            ["invitedCount"] = 7, ["presentCount"] = 6, ["absentCount"] = 1
        };

        // Lập nhầm bước quyết định → chưa dùng nên đổi được bước.
        var created = await DataAsync(await s.Manager.PostAsJsonAsync("/api/evaluations/meetings", Request("B4_DECISION")));
        var id = created.GetProperty("id").GetGuid();
        Assert.False(created.GetProperty("inUse").GetBoolean());
        var edit = Request("B3A_COLLECTIVE");
        edit["version"] = created.GetProperty("version").GetUInt32();
        // Không ghi đổi phạm vi → bước giữ nguyên như trước.
        var kept = await DataAsync(await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{id}", edit));
        Assert.Equal("B4_DECISION", kept.GetProperty("stage").GetString());
        edit["version"] = kept.GetProperty("version").GetUInt32();
        edit["changeScope"] = true;
        // Hội nghị đề xuất không tổ chức ở chi bộ.
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{id}", edit)).StatusCode);
        edit["stage"] = null;
        var changed = await DataAsync(await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{id}", edit));
        Assert.True(changed.GetProperty("stage").ValueKind == JsonValueKind.Null);
        Assert.Equal(s.CellId, changed.GetProperty("partyCellId").GetGuid());

        // Hồ sơ đã chọn biên bản → khóa đổi bước, không xóa được.
        await _factory.WithDbAsync(async db =>
        {
            var record = await db.EvaluationRecords.SingleAsync(r => r.Id == s.RecordId);
            record.CollectiveMeetingId = id;
            await db.SaveChangesAsync();
        });
        var used = await DataAsync(await s.Manager.GetAsync($"/api/evaluations/meetings/{id}"));
        Assert.True(used.GetProperty("inUse").GetBoolean());
        edit["version"] = used.GetProperty("version").GetUInt32();
        edit["stage"] = "B4_DECISION";
        Assert.Equal(HttpStatusCode.Conflict, (await s.Manager.PutAsJsonAsync($"/api/evaluations/meetings/{id}", edit)).StatusCode);
        var blocked = await s.Manager.DeleteAsync($"/api/evaluations/meetings/{id}");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("không thành công", await MessageAsync(blocked));

        // Biên bản khác chưa dùng: người không có quyền lập biên bản không xóa được, người lập xóa được.
        var spare = await DataAsync(await s.Manager.PostAsJsonAsync("/api/evaluations/meetings", Request("B4_DECISION")));
        var spareId = spare.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Reader.DeleteAsync($"/api/evaluations/meetings/{spareId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s.Manager.DeleteAsync($"/api/evaluations/meetings/{spareId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Manager.GetAsync($"/api/evaluations/meetings/{spareId}")).StatusCode);
    }

    [SkippableFact]
    public async Task RecordMeetings_UnitLeaderOnDepartment_SeesMinutesCoveringRecord()
    {
        SkipIfNoDatabase();
        var s = await CreateAsync();
        var sfx = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Guid deptId = Guid.Empty, otherDeptId = Guid.Empty, otherCellId = Guid.Empty;
        await _factory.WithDbAsync(async db =>
        {
            var dept = new AdministrativeDepartment { Code = $"CI-D-{sfx}", Name = $"Trung tâm CI {sfx}" };
            dept.Path = OrgTree.BuildPath(null, dept.Id);
            var otherDept = new AdministrativeDepartment { Code = $"CI-K-{sfx}", Name = $"Phòng khác {sfx}" };
            otherDept.Path = OrgTree.BuildPath(null, otherDept.Id);
            var other = new PartyCell { Code = $"CI-O-{sfx}", Name = $"Chi bộ khác {sfx}" };
            other.Path = OrgTree.BuildPath(null, other.Id);
            db.AddRange(dept, otherDept, other);
            var record = await db.EvaluationRecords.SingleAsync(r => r.Id == s.RecordId);
            record.DepartmentId = dept.Id;
            await db.SaveChangesAsync();
            (deptId, otherDeptId, otherCellId) = (dept.Id, otherDept.Id, other.Id);
        });
        Dictionary<string, object?> Meeting(Guid? cellId, Guid? departmentId, string stage) => new()
        {
            ["periodId"] = s.PeriodId, ["partyCellId"] = cellId, ["departmentId"] = departmentId, ["stage"] = stage, ["formCode"] = "M12",
            ["meetingType"] = "Hội nghị", ["location"] = "Phòng họp",
            ["startedAt"] = new DateTime(2026, 9, 14, 1, 0, 0, DateTimeKind.Utc),
            ["invitedCount"] = 3, ["presentCount"] = 3, ["absentCount"] = 0
        };
        await DataAsync(await s.Manager.PostAsJsonAsync("/api/evaluations/meetings", Meeting(s.CellId, null, "B4_DECISION")));
        var global = await _factory.CreateUserWithPermissionsAsync(PermissionCodes.MeetingManage, PermissionCodes.MeetingRead);
        var globalClient = await _factory.LoginAsAsync(global.Username, global.Password, distinctClientIp: true);
        var own = await DataAsync(await globalClient.PostAsJsonAsync("/api/evaluations/meetings", Meeting(null, deptId, "B3A_COLLECTIVE")));
        await DataAsync(await globalClient.PostAsJsonAsync("/api/evaluations/meetings", Meeting(null, otherDeptId, "B3A_COLLECTIVE")));

        // Trưởng đơn vị gán theo đơn vị chính quyền: chỉ chọn được biên bản đề xuất bao gồm hồ sơ.
        var leaderRole = await _factory.CreateRoleAsync(PermissionCodes.EvaluationUnitReview, PermissionCodes.EvaluationRead);
        var leader = await _factory.CreateUserAsync();
        await _factory.AssignAsync(leader.Id, leaderRole.Id, RoleScopeType.Department, deptId);
        var leaderClient = await _factory.LoginAsAsync(leader.Username, leader.Password, distinctClientIp: true);
        var list = await DataAsync(await leaderClient.GetAsync($"/api/evaluations/records/{s.RecordId}/meetings?stage=B3A_COLLECTIVE"));
        Assert.Equal(new[] { own.GetProperty("id").GetGuid() }, list.EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ToArray());

        // Người không có quyền trên hồ sơ → 403.
        var outsider = await _factory.CreateUserAsync();
        await _factory.AssignAsync(outsider.Id, leaderRole.Id, RoleScopeType.PartyCell, otherCellId);
        var outsiderClient = await _factory.LoginAsAsync(outsider.Username, outsider.Password, distinctClientIp: true);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsiderClient.GetAsync($"/api/evaluations/records/{s.RecordId}/meetings?stage=B3A_COLLECTIVE")).StatusCode);
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("message").GetString() ?? string.Empty;
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("data").Clone();
    }
}
