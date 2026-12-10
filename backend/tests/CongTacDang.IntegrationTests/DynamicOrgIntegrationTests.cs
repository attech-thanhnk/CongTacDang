using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using CongTacDang.Application.Common.Security;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CongTacDang.IntegrationTests;

/// <summary>Cây đơn vị qua API, phạm vi bao trùm cây con, kiêm nhiệm → thẩm quyền suy ra, Mẫu 15A/15B.</summary>
[Collection(ApiCollection.Name)]
public sealed class DynamicOrgIntegrationTests
{
    private readonly ApiFactory _factory;

    public DynamicOrgIntegrationTests(ApiFactory factory) => _factory = factory;

    private void SkipIfNoDatabase() => Skip.If(_factory.SkipReason != null, _factory.SkipReason);

    private async Task<HttpClient> AdminAsync()
    {
        var admin = await _factory.CreateUserWithPermissionsAsync(
            PermissionCodes.CatalogManage, PermissionCodes.SystemUsersManage,
            PermissionCodes.SystemUsersRead, PermissionCodes.PeriodManage, PermissionCodes.ReportExport);
        return await _factory.LoginAsAsync(admin.Username, admin.Password, distinctClientIp: true);
    }

    // ===================== O1: cây 3 cấp + phạm vi bao trùm cây con =====================

    [SkippableFact]
    public async Task O1_ThreeLevelTree_AssignmentAtMiddleNode_CoversDescendantsOnly()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string R = $"R-{s}", M = $"M-{s}", L = $"L-{s}", S = $"S-{s}";

        // Dựng cây qua trang Danh mục; loại đơn vị theo danh mục mặc định.
        var unitTypes = (await DataAsync(await admin.GetAsync("/api/organizations/unit-types"))).EnumerateArray()
            .Where(t => t.GetProperty("side").GetString() == "Administrative")
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("id").GetGuid());
        // Mỗi cây một gốc: nhánh R đặt dưới gốc hiện có của cây đơn vị chính quyền.
        var treeRoot = await RootAsync(admin, "departments");
        var rootId = await CreateUnitAsync(admin, "departments", new { code = R, name = "Công ty R", parentId = treeRoot, unitTypeId = unitTypes["Đơn vị"] });
        var middleId = await CreateUnitAsync(admin, "departments", new { code = M, name = "Phòng M", parentId = rootId, unitTypeId = unitTypes["Phòng"] });
        await CreateUnitAsync(admin, "departments", new { code = L, name = "Đội L", parentId = middleId, unitTypeId = unitTypes["Đội"] });
        await CreateUnitAsync(admin, "departments", new { code = S, name = "Phòng S", parentId = rootId, unitTypeId = unitTypes["Phòng"] });

        var departments = (await DataAsync(await admin.GetAsync("/api/organizations/departments"))).EnumerateArray().ToList();
        JsonElement Dept(string code) => departments.Single(d => d.GetProperty("code").GetString() == code);
        Guid Id(string code) => Dept(code).GetProperty("id").GetGuid();
        Assert.Equal(Id(M), Dept(L).GetProperty("parentId").GetGuid());
        Assert.Equal(Dept(R).GetProperty("depth").GetInt32() + 2, Dept(L).GetProperty("depth").GetInt32());
        Assert.Contains($"/{Id(R)}/", Dept(L).GetProperty("path").GetString());
        Assert.Equal("Đội", Dept(L).GetProperty("unitTypeName").GetString());
        // Danh sách sắp theo cây: cha đứng trước con.
        var order = departments.Select(d => d.GetProperty("code").GetString()).ToList();
        Assert.True(order.IndexOf(R) < order.IndexOf(M) && order.IndexOf(M) < order.IndexOf(L));

        // Đơn vị cha không tồn tại → 400, không tạo.
        var missingParent = await admin.PostAsJsonAsync("/api/organizations/departments",
            new { code = $"X-{s}", name = "Đơn vị X", parentId = Guid.NewGuid(), unitTypeId = unitTypes["Phòng"] });
        Assert.Equal(HttpStatusCode.BadRequest, missingParent.StatusCode);
        Assert.Contains("Không tìm thấy đơn vị cha", await MessageAsync(missingParent));

        // Cán bộ ở từng nút; người được gán vai trò ở nút giữa M.
        var userM = await _factory.CreateUserAsync(Id(M));
        var userL = await _factory.CreateUserAsync(Id(L));
        var userS = await _factory.CreateUserAsync(Id(S));
        var role = await _factory.CreateRoleAsync(PermissionCodes.SystemUsersRead, PermissionCodes.SystemUsersManage, PermissionCodes.EvaluationRead);
        var leader = await _factory.CreateUserAsync(Id(M));
        await _factory.AssignAsync(leader.Id, role.Id, RoleScopeType.Department, Id(M));
        var leaderClient = await _factory.LoginAsAsync(leader.Username, leader.Password, distinctClientIp: true);

        var visible = await VisibleUserIdsAsync(leaderClient);
        Assert.Contains(userM.Id, visible);
        Assert.Contains(userL.Id, visible); // cháu của nút được gán
        Assert.DoesNotContain(userS.Id, visible); // nhánh anh em

        var leafDetail = await DataAsync(await leaderClient.GetAsync($"/api/users/{userL.Id}"));
        Assert.True(leafDetail.GetProperty("canManage").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await leaderClient.GetAsync($"/api/users/{userS.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await leaderClient.PutAsJsonAsync($"/api/users/{userL.Id}", new { positionTitle = "Tổ trưởng" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await leaderClient.PutAsJsonAsync($"/api/users/{userS.Id}", new { positionTitle = "Không được" })).StatusCode);

        // Hồ sơ đánh giá: thấy hồ sơ ở nút cháu, không thấy nhánh khác.
        var (recordL, recordS) = await SeedRecordsAsync(userL, Id(L), userS, Id(S));
        Assert.Equal(HttpStatusCode.OK, (await leaderClient.GetAsync($"/api/evaluations/records/{recordL}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await leaderClient.GetAsync($"/api/evaluations/records/{recordS}")).StatusCode);

        // Đổi cha S → dưới M: có hiệu lực ngay (cache quyền được xóa khi cây đổi).
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync($"/api/organizations/departments/{Id(S)}", new { parentId = Id(M) })).StatusCode);
        Assert.Contains(userS.Id, await VisibleUserIdsAsync(leaderClient));
        Assert.Equal(HttpStatusCode.OK, (await leaderClient.GetAsync($"/api/evaluations/records/{recordS}")).StatusCode);

        // Chống vòng qua API; xóa nút còn con → 409 nêu số lượng.
        var cycle = await admin.PutAsJsonAsync($"/api/organizations/departments/{Id(R)}", new { parentId = Id(L) });
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);
        Assert.Contains("vòng", await MessageAsync(cycle));
        var delete = await admin.DeleteAsync($"/api/organizations/departments/{Id(M)}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        var deleteMessage = await MessageAsync(delete);
        Assert.Contains("cấp dưới", deleteMessage);
        Assert.Contains("bản gán vai trò", deleteMessage);
        Assert.Contains("cán bộ", deleteMessage);
    }

    // ===================== O2: kiêm nhiệm → thẩm quyền suy ra → hồ sơ mới; Mẫu 15A/15B =====================

    [SkippableFact]
    public async Task O2_ConcurrentPositions_DeriveCapTren_SnapshotOnNewRecord_AndForm15GroupsByStatCode()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        // Cây: đơn vị chính quyền (Phòng) + tổ chức Đảng (Đảng ủy → Chi bộ) qua API.
        var adminTypes = await UnitTypesAsync(admin, "Administrative");
        var partyTypes = await UnitTypesAsync(admin, "Party");
        var deptId = await CreateUnitAsync(admin, "departments",
            new { code = $"PH-{s}", name = $"Phòng {s}", parentId = await RootAsync(admin, "departments"), unitTypeId = adminTypes["Phòng"] });
        var partyId = await CreateUnitAsync(admin, "branches",
            new { code = $"DU-{s}", name = $"Đảng ủy {s}", parentId = await RootAsync(admin, "branches"), unitTypeId = partyTypes["Đảng ủy"] });
        var cellId = await CreateUnitAsync(admin, "branches", new { code = $"CB-{s}", name = $"Chi bộ {s}", parentId = partyId, unitTypeId = partyTypes["Chi bộ"] });
        var cell = (await DataAsync(await admin.GetAsync($"/api/organizations/branches/{cellId}")));
        Assert.Equal(partyId, cell.GetProperty("parentId").GetGuid());

        var x = await _factory.CreateUserAsync(deptId, cellId, fullName: $"Kiêm nhiệm {s}");
        var y = await _factory.CreateUserAsync(deptId, cellId, fullName: $"Bí thư chi bộ {s}");
        var z = await _factory.CreateUserAsync(deptId, cellId, fullName: $"Phó phòng {s}");

        // Chức vụ của cán bộ khai báo qua trang Tài khoản.
        var catalog = (await DataAsync(await admin.GetAsync("/api/positions"))).EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("id").GetGuid());
        var from = new DateTime(2025, 12, 31, 17, 0, 0, DateTimeKind.Utc); // 01/01/2026 giờ Việt Nam
        await AddPositionAsync(admin, x.Id, new { positionId = catalog["Trưởng phòng"], departmentId = deptId, isPrimary = true, validFrom = from });
        await AddPositionAsync(admin, x.Id, new { positionId = catalog["Bí thư Đảng ủy"], partyCellId = partyId, isPrimary = false, validFrom = from });
        await AddPositionAsync(admin, y.Id, new { positionId = catalog["Bí thư Chi bộ"], partyCellId = cellId, isPrimary = true, validFrom = from });
        await AddPositionAsync(admin, z.Id, new { positionId = catalog["Phó Trưởng phòng"], departmentId = deptId, isPrimary = true, validFrom = from });

        // Sai đơn vị theo bên chức vụ (chức vụ Đảng + đơn vị chính quyền) → 400.
        var wrong = await admin.PostAsJsonAsync($"/api/users/{y.Id}/positions",
            new { positionId = catalog["Phó Bí thư Chi bộ"], departmentId = deptId });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("chức vụ Đảng", await MessageAsync(wrong));

        var authority = await DataAsync(await admin.GetAsync($"/api/users/{x.Id}/approval-authority"));
        Assert.Equal("CapTren", authority.GetProperty("effective").GetString());
        Assert.Equal("CapTren", authority.GetProperty("derived").GetString());
        Assert.Equal("M8", authority.GetProperty("statCode").GetString());
        Assert.Equal("Trưởng phòng", (await DataAsync(await admin.GetAsync($"/api/users/{x.Id}"))).GetProperty("positionTitle").GetString());
        var positions = (await DataAsync(await admin.GetAsync($"/api/users/{x.Id}/positions"))).EnumerateArray().ToList();
        Assert.Equal(2, positions.Count);
        Assert.Single(positions, p => p.GetProperty("isPrimary").GetBoolean());

        // Kỳ mới + thêm người → ảnh chụp thẩm quyền trên hồ sơ mới tạo.
        var period = await DataAsync(await admin.PostAsJsonAsync("/api/evaluations/periods", new
        {
            year = TestPeriodSlots.NextYear(), quarter = TestPeriodSlots.Quarter, name = $"Kỳ tổ chức động {s}",
            criteriaSetId = await TestCriteriaSets.LatestPublishedAsync(admin),
            startDate = DateTime.UtcNow.AddDays(-10), endDate = DateTime.UtcNow.AddDays(30)
        }));
        var periodId = period.GetProperty("id").GetGuid();
        var add = await admin.PostAsJsonAsync($"/api/evaluations/periods/{periodId}/participants", new { memberIds = new[] { x.Id, y.Id, z.Id } });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        await _factory.WithDbAsync(async db =>
        {
            var records = await db.EvaluationRecords.Where(r => r.PeriodId == periodId).ToListAsync();
            Assert.Equal(ApprovalAuthority.CapTren, records.Single(r => r.MemberId == x.Id).ApprovalAuthority);
            Assert.Equal(ApprovalAuthority.CoSo, records.Single(r => r.MemberId == y.Id).ApprovalAuthority);
            Assert.Equal(ApprovalAuthority.CoSo, records.Single(r => r.MemberId == z.Id).ApprovalAuthority);
        });

        // Mẫu 15B: mỗi người một lần theo mã nhỏ nhất — M22 (Bí thư Chi bộ), M26 (Phó phòng); X (M8) nằm ở 15A.
        var form15B = await ReadFormCountsAsync(admin, $"/api/reports/form-15b?periodId={periodId}");
        Assert.Equal(1, form15B["M22"]);
        Assert.Equal(1, form15B["M26"]);
        Assert.False(form15B.ContainsKey("M8"));
        var form15A = await ReadFormCountsAsync(admin, $"/api/reports/form-15a?periodId={periodId}");
        Assert.Equal(1, form15A["M8"]);
        Assert.Equal(0, form15A["M14"]);

        // Mẫu 11 theo Đảng ủy cấp trên của chi bộ: phạm vi gồm cán bộ của chi bộ con.
        var m11 = await admin.GetAsync($"/api/reports/docx/mau-11?periodId={periodId}&branchId={partyId}");
        Assert.Equal(HttpStatusCode.OK, m11.StatusCode);
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await m11.Content.ReadAsByteArrayAsync())))
        using (var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
        {
            var xml = await reader.ReadToEndAsync();
            Assert.Contains($"Bí thư chi bộ {s}", xml);
            Assert.Contains($"Phó phòng {s}", xml);
        }

        // Đặt tay có lý do (thiếu lý do → 400), bỏ đặt tay → quay về suy ra.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/users/{z.Id}/approval-authority", new { @override = "CapTren" })).StatusCode);
        var manual = await DataAsync(await admin.PutAsJsonAsync($"/api/users/{z.Id}/approval-authority",
            new { @override = "CapTren", reason = "Theo văn bản phân cấp số 01" }));
        Assert.Equal("CapTren", manual.GetProperty("effective").GetString());
        Assert.Equal("CoSo", manual.GetProperty("derived").GetString());
        var cleared = await DataAsync(await admin.PutAsJsonAsync($"/api/users/{z.Id}/approval-authority", new { @override = "" }));
        Assert.Equal("CoSo", cleared.GetProperty("effective").GetString());

        // Kết thúc chức vụ CapTren → thẩm quyền suy ra quay về CoSo.
        var partyPosition = positions.Single(p => p.GetProperty("positionName").GetString() == "Bí thư Đảng ủy").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/users/{x.Id}/positions/{partyPosition}/end", null)).StatusCode);
        Assert.Equal("CoSo", (await DataAsync(await admin.GetAsync($"/api/users/{x.Id}/approval-authority"))).GetProperty("effective").GetString());

        // Kết thúc chức vụ chính → chức vụ còn lại thành chính, chức danh hiển thị đổi theo.
        await AddPositionAsync(admin, x.Id, new { positionId = catalog["Phó Bí thư Chi bộ"], partyCellId = cellId, isPrimary = false, validFrom = from });
        var headPosition = positions.Single(p => p.GetProperty("positionName").GetString() == "Trưởng phòng").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/users/{x.Id}/positions/{headPosition}/end", null)).StatusCode);
        Assert.Equal("Phó Bí thư Chi bộ", (await DataAsync(await admin.GetAsync($"/api/users/{x.Id}"))).GetProperty("positionTitle").GetString());
    }

    // ===================== O2b: chức vụ dạng "Quyền" =====================

    [SkippableFact]
    public async Task O2b_ActingPosition_DisplaysQuyen_AndDerivesLikeHeadPosition()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var adminTypes = await UnitTypesAsync(admin, "Administrative");
        var partyTypes = await UnitTypesAsync(admin, "Party");
        var deptId = await CreateUnitAsync(admin, "departments",
            new { code = $"PQ-{s}", name = $"Phòng quyền {s}", parentId = await RootAsync(admin, "departments"), unitTypeId = adminTypes["Phòng"] });
        var partyId = await CreateUnitAsync(admin, "branches",
            new { code = $"DQ-{s}", name = $"Đảng ủy quyền {s}", parentId = await RootAsync(admin, "branches"), unitTypeId = partyTypes["Đảng ủy"] });

        var catalog = (await DataAsync(await admin.GetAsync("/api/positions"))).EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p);
        var head = catalog["Trưởng phòng"];
        var secretary = catalog["Bí thư Đảng ủy"];
        Assert.Equal("CapTren", secretary.GetProperty("defaultApprovalAuthority").GetString());

        // Chỉ giữ "Quyền Trưởng phòng" (chức vụ chính).
        var a = await _factory.CreateUserAsync(deptId, null, fullName: $"Quyền trưởng {s}");
        var added = await DataAsync(await admin.PostAsJsonAsync($"/api/users/{a.Id}/positions",
            new { positionId = head.GetProperty("id").GetGuid(), departmentId = deptId, isPrimary = true, isActing = true }));
        Assert.True(added.GetProperty("isActing").GetBoolean());
        Assert.Equal("Trưởng phòng", added.GetProperty("positionName").GetString());
        Assert.Equal("Quyền Trưởng phòng", added.GetProperty("displayName").GetString());
        Assert.Equal("Quyền Trưởng phòng", (await DataAsync(await admin.GetAsync($"/api/users/{a.Id}"))).GetProperty("positionTitle").GetString());
        var authorityA = await DataAsync(await admin.GetAsync($"/api/users/{a.Id}/approval-authority"));
        Assert.Equal(head.GetProperty("statCode").GetString(), authorityA.GetProperty("statCode").GetString());
        Assert.Equal(head.GetProperty("defaultApprovalAuthority").GetString() ?? "CoSo", authorityA.GetProperty("derived").GetString());

        // Bỏ dạng quyền khi sửa → chức danh mặc định theo tên chức vụ.
        var updated = await DataAsync(await admin.PutAsJsonAsync($"/api/users/{a.Id}/positions/{added.GetProperty("id").GetGuid()}", new { isActing = false }));
        Assert.False(updated.GetProperty("isActing").GetBoolean());
        Assert.Equal("Trưởng phòng", (await DataAsync(await admin.GetAsync($"/api/users/{a.Id}"))).GetProperty("positionTitle").GetString());

        // "Quyền Bí thư Đảng ủy" → thẩm quyền cấp trên, mã chức danh như Bí thư Đảng ủy.
        var b = await _factory.CreateUserAsync(null, partyId, fullName: $"Quyền bí thư {s}");
        await AddPositionAsync(admin, b.Id, new { positionId = secretary.GetProperty("id").GetGuid(), partyCellId = partyId, isPrimary = true, isActing = true });
        var authorityB = await DataAsync(await admin.GetAsync($"/api/users/{b.Id}/approval-authority"));
        Assert.Equal("CapTren", authorityB.GetProperty("derived").GetString());
        Assert.Equal("CapTren", authorityB.GetProperty("effective").GetString());
        Assert.Equal(secretary.GetProperty("statCode").GetString(), authorityB.GetProperty("statCode").GetString());
        Assert.Contains("Quyền Bí thư Đảng ủy", authorityB.GetProperty("capTrenPositions").EnumerateArray().Select(e => e.GetString()));
        var listB = (await DataAsync(await admin.GetAsync($"/api/users/{b.Id}/positions"))).EnumerateArray().Single();
        Assert.True(listB.GetProperty("isActing").GetBoolean());
        Assert.Equal("Quyền Bí thư Đảng ủy", listB.GetProperty("displayName").GetString());
        await _factory.WithDbAsync(async db =>
            Assert.True((await db.MemberPositions.SingleAsync(mp => mp.UserId == b.Id)).IsActing));
    }

    // ===================== O3: danh mục chức vụ, loại đơn vị =====================

    [SkippableFact]
    public async Task O3_PositionAndUnitTypeCatalogs_Crud()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6];

        // Mã thống kê sai → 400; mã viết thường được chuẩn hóa.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/positions",
            new { name = $"Sai mã {s}", side = "Administrative", statCode = "X9" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/positions",
            new { name = $"Tổ trưởng {s}", side = "Administrative", statCode = "m26", defaultApprovalAuthority = "CoSo", isLeadership = true })).StatusCode);

        var positions = (await DataAsync(await admin.GetAsync("/api/positions"))).EnumerateArray().ToList();
        var created = positions.Single(p => p.GetProperty("name").GetString() == $"Tổ trưởng {s}");
        Assert.Equal("M26", created.GetProperty("statCode").GetString());
        Assert.Equal("CoSo", created.GetProperty("defaultApprovalAuthority").GetString());
        Assert.Contains(positions, p => p.GetProperty("statCode").ValueKind == JsonValueKind.String && p.GetProperty("statCode").GetString() == "M1");

        // Trùng tên → 409; xóa chức vụ chưa gán → OK.
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/positions", new { name = $"tổ trưởng {s}", side = "Administrative" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/positions/{created.GetProperty("id").GetGuid()}")).StatusCode);

        // Loại đơn vị: thêm, trùng → 409, đang dùng → không xóa được.
        var type = await DataAsync(await admin.PostAsJsonAsync("/api/organizations/unit-types", new { name = $"Ban {s}", side = "Administrative" }));
        var typeId = type.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/organizations/unit-types", new { name = $"ban {s}", side = "Administrative" })).StatusCode);
        var dept = await CreateUnitAsync(admin, "departments",
            new { code = $"BAN-{s.ToUpperInvariant()}", name = $"Ban {s}", parentId = await RootAsync(admin, "departments"), unitTypeId = typeId });
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/organizations/unit-types/{typeId}")).StatusCode);
        // Loại bên chính quyền không dùng được cho tổ chức Đảng.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/organizations/branches",
                new { code = $"CB-T{s}", name = "Sai loại", parentId = await RootAsync(admin, "branches"), unitTypeId = typeId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/organizations/departments/{dept}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/organizations/unit-types/{typeId}")).StatusCode);
    }

    // ===================== O4: bắt buộc loại đơn vị, mỗi cây một gốc =====================

    [SkippableFact]
    public async Task O4_CreateUnit_RequiresUnitType_AndOnlyOneRootPerTree()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var adminTypes = await UnitTypesAsync(admin, "Administrative");
        var partyTypes = await UnitTypesAsync(admin, "Party");
        var deptRoot = await RootAsync(admin, "departments");
        var cellRoot = await RootAsync(admin, "branches");

        // Thiếu loại → 400 (cả hai cây).
        var noType = await admin.PostAsJsonAsync("/api/organizations/departments", new { code = $"NT-{s}", name = "Không loại", parentId = deptRoot });
        Assert.Equal(HttpStatusCode.BadRequest, noType.StatusCode);
        Assert.Contains("Hãy chọn loại", await MessageAsync(noType));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/organizations/branches",
            new { code = $"NT-{s}", name = "Không loại", parentId = cellRoot, unitTypeId = Guid.Empty })).StatusCode);

        // Gốc thứ hai → 400 (cả hai cây).
        var root2 = await admin.PostAsJsonAsync("/api/organizations/departments", new { code = $"ROOT2-{s}", name = "Gốc 2", unitTypeId = adminTypes["Công ty"] });
        Assert.Equal(HttpStatusCode.BadRequest, root2.StatusCode);
        Assert.Contains("một gốc", await MessageAsync(root2));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/organizations/branches",
            new { code = $"ROOT2-{s}", name = "Gốc 2", unitTypeId = partyTypes["Đảng ủy"] })).StatusCode);

        // Đưa đơn vị con lên làm gốc khi đã có gốc → 400; bỏ loại khi sửa → 400; sửa không gửi loại → giữ nguyên.
        var child = await CreateUnitAsync(admin, "departments", new { code = $"CH-{s}", name = $"Phòng con {s}", parentId = deptRoot, unitTypeId = adminTypes["Phòng"] });
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/organizations/departments/{child}", new { parentId = Guid.Empty })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/organizations/departments/{child}", new { unitTypeId = Guid.Empty })).StatusCode);
        var renamed = await DataAsync(await admin.PutAsJsonAsync($"/api/organizations/departments/{child}", new { name = $"Phòng con đổi tên {s}" }));
        Assert.Equal("Phòng", renamed.GetProperty("unitTypeName").GetString());
        Assert.Equal(deptRoot, renamed.GetProperty("parentId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/organizations/departments/{child}")).StatusCode);
    }

    // ===================== O5: nơi sinh hoạt là chi bộ, chức vụ Đảng giữ đúng cấp =====================

    [SkippableFact]
    public async Task O5_PartyCellMustBeLeaf_AndLeveledPartyPositionsHeldAtNearestUnitOfType()
    {
        SkipIfNoDatabase();
        var admin = await AdminAsync();
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var partyTypes = await UnitTypesAsync(admin, "Party");
        var du = await CreateUnitAsync(admin, "branches",
            new { code = $"DU5-{s}", name = $"Đảng ủy {s}", parentId = await RootAsync(admin, "branches"), unitTypeId = partyTypes["Đảng ủy"] });
        var dbbp = await CreateUnitAsync(admin, "branches", new { code = $"DB5-{s}", name = $"Đảng bộ bộ phận {s}", parentId = du, unitTypeId = partyTypes["Đảng bộ bộ phận"] });
        var cb = await CreateUnitAsync(admin, "branches", new { code = $"CB5-{s}", name = $"Chi bộ {s}", parentId = dbbp, unitTypeId = partyTypes["Chi bộ"] });

        // Tạo/đổi nơi sinh hoạt sang tổ chức có tổ chức con → 400; chi bộ → được.
        var atDu = await admin.PostAsJsonAsync("/api/users", new { username = $"o5.du.{s.ToLowerInvariant()}", fullName = "Ở Đảng ủy", partyCellId = du });
        Assert.Equal(HttpStatusCode.BadRequest, atDu.StatusCode);
        Assert.Equal("Lưu tài khoản không thành công: đảng viên phải sinh hoạt tại một chi bộ, không chọn Đảng bộ có chi bộ trực thuộc.",
            await MessageAsync(atDu));
        var created = await DataAsync(await admin.PostAsJsonAsync("/api/users",
            new { username = $"o5.cb.{s.ToLowerInvariant()}", fullName = "Ở chi bộ", partyCellId = cb }));
        var memberId = created.GetProperty("userId").GetGuid();
        var moved = await admin.PutAsJsonAsync($"/api/users/{memberId}", new { partyCellId = dbbp });
        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
        Assert.Contains("sinh hoạt tại một chi bộ", await MessageAsync(moved));

        // Tài khoản cũ đang ở Đảng bộ: sửa trường khác vẫn lưu được.
        var legacy = await _factory.CreateUserAsync(null, du, fullName: $"Cũ ở Đảng ủy {s}");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/users/{legacy.Id}",
            new { phoneNumber = "0912000000", partyCellId = du })).StatusCode);

        // Chức vụ Đảng có cấp, không chọn tổ chức → tổ chức gần nhất đúng loại từ chi bộ của cán bộ trở lên.
        var catalog = (await DataAsync(await admin.GetAsync("/api/positions"))).EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p);
        Assert.Equal(partyTypes["Đảng ủy"], catalog["Đảng ủy viên"].GetProperty("partyUnitTypeId").GetGuid());
        Assert.Equal(partyTypes["Đảng bộ bộ phận"], catalog["Ủy viên Ban Chấp hành Đảng bộ bộ phận"].GetProperty("partyUnitTypeId").GetGuid());
        Assert.Equal(JsonValueKind.Null, catalog["Bí thư Đảng ủy Tổng công ty"].GetProperty("partyUnitTypeId").ValueKind);
        Guid PositionId(string name) => catalog[name].GetProperty("id").GetGuid();
        foreach (var name in new[] { "Đảng ủy viên", "Ủy viên Ban Chấp hành Đảng bộ bộ phận", "Chi ủy viên" })
            await AddPositionAsync(admin, memberId, new { positionId = PositionId(name), isPrimary = false });
        var held = (await DataAsync(await admin.GetAsync($"/api/users/{memberId}/positions"))).EnumerateArray()
            .ToDictionary(p => p.GetProperty("positionName").GetString()!, p => p.GetProperty("partyCellId").GetGuid());
        Assert.Equal(du, held["Đảng ủy viên"]);
        Assert.Equal(dbbp, held["Ủy viên Ban Chấp hành Đảng bộ bộ phận"]);
        Assert.Equal(cb, held["Chi ủy viên"]);

        // Tự chọn tổ chức sai loại → 400; cán bộ chưa có nơi sinh hoạt → không tìm được tổ chức → 400.
        var wrongType = await admin.PostAsJsonAsync($"/api/users/{memberId}/positions",
            new { positionId = PositionId("Phó Bí thư Đảng ủy"), partyCellId = cb });
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        Assert.StartsWith("Gán chức vụ không thành công:", await MessageAsync(wrongType));
        var noCell = await _factory.CreateUserAsync();
        var notFound = await admin.PostAsJsonAsync($"/api/users/{noCell.Id}/positions", new { positionId = PositionId("Chi ủy viên") });
        Assert.Equal(HttpStatusCode.BadRequest, notFound.StatusCode);
        Assert.Contains("không tìm thấy", await MessageAsync(notFound));

        // Cấp chỉ đặt cho chức vụ Đảng và phải là loại bên Đảng.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/positions",
            new { name = $"Sai bên {s}", side = "Administrative", partyUnitTypeId = partyTypes["Chi bộ"] })).StatusCode);
        var adminTypes = await UnitTypesAsync(admin, "Administrative");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/positions",
            new { name = $"Sai loại {s}", side = "Party", partyUnitTypeId = adminTypes["Phòng"] })).StatusCode);
    }

    // ===================== Hỗ trợ =====================

    private static async Task<HashSet<Guid>> VisibleUserIdsAsync(HttpClient client)
    {
        var page = await DataAsync(await client.GetAsync("/api/users?pageSize=200"));
        return page.GetProperty("items").EnumerateArray().Select(u => u.GetProperty("id").GetGuid()).ToHashSet();
    }

    private async Task<(Guid RecordL, Guid RecordS)> SeedRecordsAsync(TestUser userL, Guid deptL, TestUser userS, Guid deptS)
    {
        var period = new EvaluationPeriod
        {
            Year = 2090 + Random.Shared.Next(0, 9),
            Quarter = EvaluationQuarter.Quy2,
            Name = $"Kỳ cây đơn vị {Guid.NewGuid():N}"[..40],
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var recordL = new EvaluationRecord { Period = period, MemberId = userL.Id, DepartmentId = deptL, UpdatedAt = DateTime.UtcNow };
        var recordS = new EvaluationRecord { Period = period, MemberId = userS.Id, DepartmentId = deptS, UpdatedAt = DateTime.UtcNow };
        await _factory.WithDbAsync(async db =>
        {
            db.EvaluationRecords.AddRange(recordL, recordS);
            await db.SaveChangesAsync();
        });
        return (recordL.Id, recordS.Id);
    }

    /// <summary>Loại đơn vị theo bên: tên → Id.</summary>
    private static async Task<Dictionary<string, Guid>> UnitTypesAsync(HttpClient client, string side) =>
        (await DataAsync(await client.GetAsync("/api/organizations/unit-types"))).EnumerateArray()
            .Where(t => t.GetProperty("side").GetString() == side)
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("id").GetGuid());

    /// <summary>Gốc của cây (<c>departments</c>/<c>branches</c>): gốc hiện có, chưa có thì tạo (mỗi cây chỉ một gốc).</summary>
    private static async Task<Guid> RootAsync(HttpClient client, string kind)
    {
        var units = (await DataAsync(await client.GetAsync($"/api/organizations/{kind}"))).EnumerateArray().ToList();
        var root = units.FirstOrDefault(u => u.GetProperty("parentId").ValueKind == JsonValueKind.Null);
        if (root.ValueKind != JsonValueKind.Undefined)
            return root.GetProperty("id").GetGuid();
        var isParty = kind == "branches";
        var types = await UnitTypesAsync(client, isParty ? "Party" : "Administrative");
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return await CreateUnitAsync(client, kind, isParty
            ? (object)new { code = $"GOC-DU-{s}", name = $"Đảng ủy gốc {s}", unitTypeId = types["Đảng ủy"] }
            : new { code = $"GOC-CT-{s}", name = $"Công ty gốc {s}", unitTypeId = types["Công ty"] });
    }

    private static async Task<Guid> CreateUnitAsync(HttpClient client, string kind, object body)
    {
        var response = await client.PostAsJsonAsync($"/api/organizations/{kind}", body);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await DataAsync(response)).GetProperty("id").GetGuid();
    }

    /// <summary>Đọc Mẫu 15A/15B: mã (cột A) → tổng số (cột C).</summary>
    private static async Task<Dictionary<string, int>> ReadFormCountsAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        var sheet = workbook.Worksheets.First();
        var counts = new Dictionary<string, int>();
        foreach (var row in sheet.RowsUsed())
        {
            // Mẫu 15A/15B: cột 3 mã chức danh, cột 4 tổng số.
            var code = row.Cell(3).GetString();
            if (code.StartsWith('M') && int.TryParse(row.Cell(4).GetString(), out var total))
                counts[code] = total;
        }
        return counts;
    }

    private static async Task AddPositionAsync(HttpClient client, Guid userId, object body)
    {
        var response = await client.PostAsJsonAsync($"/api/users/{userId}/positions", body);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("data").Clone();
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("message").GetString() ?? string.Empty;
    }
}
