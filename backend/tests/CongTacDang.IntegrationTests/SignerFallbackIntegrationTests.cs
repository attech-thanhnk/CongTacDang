using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.Organization;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.IntegrationTests.Infrastructure;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Position = CongTacDang.Domain.Entities.Position;

namespace CongTacDang.IntegrationTests;

/// <summary>Người ký Mẫu 06/16: đơn vị không có cấp trưởng thì cấp phó có vai trò lãnh đạo của đơn vị ký, ghi chức danh thật.</summary>
[Collection(ApiCollection.Name)]
public sealed class SignerFallbackIntegrationTests
{
    private readonly ApiFactory _factory;

    public SignerFallbackIntegrationTests(ApiFactory factory) => _factory = factory;

    [SkippableFact]
    public async Task S1_NoHead_DeputyWithLeaderRoleSigns_TwoDeputiesBlank_HeadWins()
    {
        Skip.If(_factory.SkipReason != null, _factory.SkipReason);
        var sfx = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Guid cellId = Guid.Empty, deptId = Guid.Empty, periodId = Guid.Empty, deputyPartyPos = Guid.Empty, deputyDeptPos = Guid.Empty, headPartyPos = Guid.Empty, memberPos = Guid.Empty;
        await _factory.WithDbAsync(async db =>
        {
            var root = new PartyCell { Code = $"SG-R-{sfx}", Name = $"Đảng bộ SG {sfx}" };
            root.Path = OrgTree.BuildPath(null, root.Id);
            var cell = new PartyCell { Code = $"SG-C-{sfx}", Name = $"Chi bộ SG {sfx}", ParentId = root.Id };
            cell.Path = OrgTree.BuildPath(root.Path, cell.Id);
            var dept = new AdministrativeDepartment { Code = $"SG-D-{sfx}", Name = $"Trung tâm SG {sfx}" };
            dept.Path = OrgTree.BuildPath(null, dept.Id);
            var period = new EvaluationPeriod
            {
                Year = 2100 + Random.Shared.Next(0, 800), Quarter = EvaluationQuarter.Quy3, Name = $"Kỳ SG {sfx}",
                StartDate = DateTime.UtcNow.AddDays(-30), EndDate = DateTime.UtcNow.AddDays(30), Status = PeriodStatus.Open,
                CriteriaSnapshot = CriteriaTestData.Snapshot(collectiveFramework: false)
            };
            // Tên chức vụ là duy nhất: dùng chức vụ seeder đã tạo, chưa có thì thêm.
            async Task<Position> PositionAsync(string name, PositionSide side, bool isHead)
            {
                var found = await db.Positions.FirstOrDefaultAsync(p => p.Name == name);
                if (found != null)
                {
                    Assert.Equal(isHead, found.IsHead);
                    return found;
                }
                var created = new Position { Name = name, Side = side, IsLeadership = true, IsHead = isHead };
                db.Add(created);
                return created;
            }
            var deputyParty = await PositionAsync("Phó Bí thư Chi bộ", PositionSide.Party, false);
            var deputyDept = await PositionAsync("Phó Trưởng trung tâm", PositionSide.Administrative, false);
            var headParty = await PositionAsync("Bí thư Chi bộ", PositionSide.Party, true);
            await PositionAsync("Trưởng trung tâm", PositionSide.Administrative, true);
            // Chức vụ kiêm nhiệm cùng tổ chức, đứng trước trong danh mục: không được lấy làm chức danh ô ký.
            var member = new Position { Name = $"Ủy viên SG {sfx}", Side = PositionSide.Party, IsLeadership = true, SortOrder = -1 };
            db.Add(member);
            db.AddRange(root, cell, dept, period);
            await db.SaveChangesAsync();
            (cellId, deptId, periodId) = (cell.Id, dept.Id, period.Id);
            (deputyPartyPos, deputyDeptPos, headPartyPos, memberPos) = (deputyParty.Id, deputyDept.Id, headParty.Id, member.Id);
        });

        var (partyName, deptName, headName) = ($"SG Phó Bí Thư {sfx}", $"SG Phó Trưởng {sfx}", $"SG Bí Thư {sfx}");
        var partyDeputy = await _factory.CreateUserAsync(deptId, cellId, fullName: partyName);
        var deptDeputy = await _factory.CreateUserAsync(deptId, cellId, fullName: deptName);
        var otherDeputy = await _factory.CreateUserAsync(deptId, cellId, fullName: $"SG Phó Bí Thư Hai {sfx}");
        await _factory.WithDbAsync(async db =>
        {
            var from = DateTime.UtcNow.AddYears(-1);
            db.AddRange(
                new MemberPosition { UserId = partyDeputy.Id, PositionId = deputyPartyPos, PartyCellId = cellId, IsPrimary = true, ValidFrom = from },
                new MemberPosition { UserId = partyDeputy.Id, PositionId = memberPos, PartyCellId = cellId, ValidFrom = from },
                new MemberPosition { UserId = otherDeputy.Id, PositionId = deputyPartyPos, PartyCellId = cellId, IsPrimary = true, ValidFrom = from },
                new MemberPosition { UserId = deptDeputy.Id, PositionId = deputyDeptPos, DepartmentId = deptId, IsPrimary = true, ValidFrom = from });
            await db.SaveChangesAsync();
        });
        var cellRole = await _factory.CreateRoleAsync(PermissionCodes.EvaluationCellConfirm);
        var unitRole = await _factory.CreateRoleAsync(PermissionCodes.EvaluationUnitReview);
        await _factory.AssignAsync(partyDeputy.Id, cellRole.Id, RoleScopeType.PartyCell, cellId);
        await _factory.AssignAsync(deptDeputy.Id, unitRole.Id, RoleScopeType.Department, deptId);
        // Vai trò ở phạm vi khác (đơn vị chính quyền) không làm otherDeputy thành người phụ trách tổ chức Đảng.
        await _factory.AssignAsync(otherDeputy.Id, cellRole.Id, RoleScopeType.Department, deptId);

        var exporter = await _factory.CreateUserWithPermissionsAsync(
            PermissionCodes.ReportExport, PermissionCodes.CollectiveManage, PermissionCodes.EvaluationRead);
        var client = await _factory.LoginAsAsync(exporter.Username, exporter.Password, distinctClientIp: true);
        var created = await DataAsync(await client.PostAsJsonAsync("/api/evaluations/collective-records", new Dictionary<string, object?>
        {
            ["periodId"] = periodId, ["form"] = "M06", ["partyCellId"] = cellId, ["subjectName"] = "Tập thể SG",
            ["generalCriteriaScore"] = 27, ["taskCriteriaScore"] = 63, ["selfProposedGrade"] = "HoanThanhTot",
            ["sections"] = new Dictionary<string, string>()
        }));
        var m06 = $"/api/reports/docx/mau-06/{created.GetProperty("id").GetGuid()}";
        var m16 = $"/api/reports/docx/mau-16?periodId={periodId}&branchId={cellId}";

        var text = await DocxTextAsync(client, m06);
        Assert.Contains($"T/M TẬP THỂ LÃNH ĐẠO ĐƠN VỊ\nPHÓ TRƯỞNG TRUNG TÂM\n(Ký, ghi rõ họ tên)\n\n\n\n{deptName}", text);
        Assert.Contains($"PHÓ BÍ THƯ\n(Ký, ghi rõ họ tên)\n\n\n\n{partyName}", text);
        Assert.Contains($"T/M CHI BỘ\nPHÓ BÍ THƯ\n", await DocxTextAsync(client, m16));

        // Hai Phó Bí thư cùng có vai trò của chi bộ → để trống cho ký tay, giữ "BÍ THƯ".
        await _factory.AssignAsync(otherDeputy.Id, cellRole.Id, RoleScopeType.PartyCell, cellId);
        text = await DocxTextAsync(client, m06);
        Assert.Contains("T/M CHI BỘ\nBÍ THƯ\n", text);
        Assert.DoesNotContain(partyName, text);

        // Có Bí thư → Bí thư ký, chữ của mẫu.
        var head = await _factory.CreateUserAsync(deptId, cellId, fullName: headName);
        await _factory.WithDbAsync(async db =>
        {
            db.Add(new MemberPosition { UserId = head.Id, PositionId = headPartyPos, PartyCellId = cellId, IsPrimary = true, ValidFrom = DateTime.UtcNow.AddYears(-1) });
            await db.SaveChangesAsync();
        });
        text = await DocxTextAsync(client, m16);
        Assert.Contains("T/M CHI BỘ\nBÍ THƯ\n", text);
        Assert.Contains(headName, text);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("data").Clone();
    }

    private static async Task<string> DocxTextAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var doc = WordprocessingDocument.Open(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), false);
        return string.Join("\n", doc.MainDocumentPart!.Document!.Body!.Descendants<Paragraph>().Select(p =>
            string.Concat(p.Descendants().Select(e => e switch { Text t => t.Text, Break => "\n", _ => string.Empty }))));
    }
}
