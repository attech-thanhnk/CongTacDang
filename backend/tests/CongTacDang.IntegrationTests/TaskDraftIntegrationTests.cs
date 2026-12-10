using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.IntegrationTests.Infrastructure;
using Xunit;

namespace CongTacDang.IntegrationTests;

/// <summary>Lưu nháp danh mục sản phẩm: không đổi bước, không ghi lịch sử, bỏ dòng trống, giữ dòng dở dang; sai định dạng vẫn 400.</summary>
[Collection(ApiCollection.Name)]
public sealed class TaskDraftIntegrationTests
{
    private readonly ApiFactory _factory;

    public TaskDraftIntegrationTests(ApiFactory factory) => _factory = factory;

    [SkippableFact]
    public async Task T1_Draft_KeepsStep_KeepsPartialRows_ThenSubmit()
    {
        var w = await World.CreateAsync(_factory);
        var recordId = await OpenRecordAsync(w);
        var historyBefore = (await Data(w.Owner, $"/api/evaluations/records/{recordId}/history")).GetArrayLength();

        // Một dòng mới nhập tên và trọng số, hai dòng trống như giao diện dựng sẵn.
        var draftBody = new { tasks = new object[] { Row(name: "Sản phẩm nháp (IT)", weight: 30), Row(), Row() } };
        var draft = await Data(await PostAsync(w.Owner, recordId, "tasks/draft", draftBody, w.Manager));
        Assert.Equal("AwaitingRegistration", draft.GetProperty("status").GetString());
        var tasks = draft.GetProperty("tasks");
        Assert.Equal(1, tasks.GetArrayLength());
        Assert.Equal("Sản phẩm nháp (IT)", tasks[0].GetProperty("taskName").GetString());
        Assert.Equal(30, tasks[0].GetProperty("weight").GetDouble());

        // Nạp lại: danh mục còn nguyên, không thêm dòng lịch sử.
        var reloaded = await Data(w.Owner, $"/api/evaluations/records/{recordId}");
        Assert.Equal("AwaitingRegistration", reloaded.GetProperty("status").GetString());
        Assert.Equal("Sản phẩm nháp (IT)", reloaded.GetProperty("tasks")[0].GetProperty("taskName").GetString());
        Assert.Equal(historyBefore, (await Data(w.Owner, $"/api/evaluations/records/{recordId}/history")).GetArrayLength());

        // Sai định dạng vẫn bị từ chối: loại việc đột xuất, trục lạ, quá số sản phẩm tối đa.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostAsync(w.Owner, recordId, "tasks/draft", new { tasks = new[] { Row(name: "x", kind: "DotXuat") } }, w.Manager)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostAsync(w.Owner, recordId, "tasks/draft", new { tasks = new[] { Row(name: "x", axis: "T9") } }, w.Manager)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostAsync(w.Owner, recordId, "tasks/draft", new { tasks = Enumerable.Range(1, 8).Select(i => Row(name: $"SP {i}")).ToArray() }, w.Manager)).StatusCode);

        // Người khác (kể cả người cũng có quyền đăng ký hồ sơ của mình) → 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(w.OtherSelf, recordId, "tasks/draft", draftBody, w.Manager)).StatusCode);

        // Nộp đủ danh mục sau khi lưu nháp: chuyển bước, ghi một dòng lịch sử.
        var full = new { tasks = new[] { Full("Sản phẩm 1", 30), Full("Sản phẩm 2", 20), Full("Sản phẩm 3", 20) } };
        var submitted = await Data(await PostAsync(w.Owner, recordId, "tasks/submit", full, w.Manager));
        Assert.NotEqual("AwaitingRegistration", submitted.GetProperty("status").GetString());
        Assert.Equal(3, submitted.GetProperty("tasks").GetArrayLength());
        Assert.True((await Data(w.Owner, $"/api/evaluations/records/{recordId}/history")).GetArrayLength() > historyBefore);

        // Đã qua bước đăng ký → không lưu nháp được (409).
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(w.Owner, recordId, "tasks/draft", draftBody, w.Manager)).StatusCode);
    }

    #region Hỗ trợ

    private static object Row(string name = "", double weight = 0, string kind = "", string axis = "") => new
    {
        taskName = name, targetOutput = "", weight, deadline = (string?)null, axisCode = axis, productCode = "", kind, role = "",
        exceedCriteria = "", evidenceSource = "", confirmer = ""
    };

    private static object Full(string name, double weight) => new
    {
        taskName = name, targetOutput = "Đạt yêu cầu", weight, deadline = (string?)null, axisCode = "T1", productCode = (string?)null,
        kind = "TrongTam", role = "ChuTri", exceedCriteria = "Vượt tiến độ", evidenceSource = "Biên bản nghiệm thu", confirmer = "Giám đốc"
    };

    /// <summary>Kỳ mở, hồ sơ đang chờ đăng ký sản phẩm.</summary>
    private static async Task<Guid> OpenRecordAsync(World w)
    {
        var body = new
        {
            year = TestPeriodSlots.NextYear(), quarter = TestPeriodSlots.Quarter, criteriaSetId = await TestCriteriaSets.LatestPublishedAsync(w.Manager),
            name = $"Kỳ nháp danh mục {Guid.NewGuid().ToString("N")[..8]}",
            startDate = DateTime.UtcNow.AddDays(-5), endDate = DateTime.UtcNow.AddDays(60)
        };
        var periodId = (await Data(await w.Manager.PostAsJsonAsync("/api/evaluations/periods", body))).GetProperty("id").GetGuid();
        await Data(await w.Manager.PostAsJsonAsync($"/api/evaluations/periods/{periodId}/participants", new { memberIds = new[] { w.OwnerId } }));
        var period = await Data(w.Manager, $"/api/evaluations/periods/{periodId}");
        await Data(await w.Manager.PostAsJsonAsync($"/api/evaluations/periods/{periodId}/open",
            new { version = period.GetProperty("version").GetUInt32(), reason = "Kiểm thử lưu nháp danh mục", force = true }));
        return (await Data(w.Manager, $"/api/evaluations/periods/{periodId}/participants")).EnumerateArray()
            .First(p => p.GetProperty("memberId").GetGuid() == w.OwnerId).GetProperty("recordId").GetGuid();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, Guid recordId, string action, object body, HttpClient reader)
    {
        var version = (await Data(reader, $"/api/evaluations/records/{recordId}")).GetProperty("version").GetUInt32();
        var json = JsonSerializer.SerializeToNode(body)!.AsObject();
        json["version"] = version;
        return await client.PostAsJsonAsync($"/api/evaluations/records/{recordId}/{action}", json);
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("data").Clone();
    }

    private static async Task<JsonElement> Data(HttpClient client, string url) => await Data(await client.GetAsync(url));

    /// <summary>Chủ hồ sơ, người khác cũng có quyền đăng ký, người quản lý kỳ.</summary>
    private sealed class World
    {
        public Guid OwnerId;
        public HttpClient Owner = null!, OtherSelf = null!, Manager = null!;

        public static async Task<World> CreateAsync(ApiFactory factory)
        {
            Skip.If(factory.SkipReason != null, factory.SkipReason);
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var w = new World();
            Guid dept = Guid.Empty, cell = Guid.Empty;
            await factory.WithDbAsync(async db =>
            {
                var d = new AdministrativeDepartment { Code = $"TD-P1-{suffix}", Name = $"Phòng nháp danh mục {suffix}" };
                var c = new PartyCell { Code = $"TD-C1-{suffix}", Name = $"Chi bộ nháp danh mục {suffix}" };
                db.AddRange(d, c);
                await db.SaveChangesAsync();
                (dept, cell) = (d.Id, c.Id);
            });

            var owner = await factory.CreateUserAsync(dept, cell, ApprovalAuthority.CoSo, $"TD Chủ hồ sơ {suffix}");
            w.OwnerId = owner.Id;
            var otherSelf = await factory.CreateUserAsync(dept, cell);
            var manager = await factory.CreateUserAsync(null, null);

            var selfRole = await factory.GetRoleIdAsync("NGUOI_DUOC_DANH_GIA");
            await factory.AssignAsync(owner.Id, selfRole, RoleScopeType.Global, null);
            await factory.AssignAsync(otherSelf.Id, selfRole, RoleScopeType.Global, null);
            await factory.AssignAsync(manager.Id, await factory.GetRoleIdAsync("CO_QUAN_THAM_DINH"), RoleScopeType.Global, null);

            Task<HttpClient> Login(TestUser user) => factory.LoginAsAsync(user.Username, user.Password, distinctClientIp: true);
            w.Owner = await Login(owner);
            w.OtherSelf = await Login(otherSelf);
            w.Manager = await Login(manager);
            return w;
        }
    }

    #endregion
}
