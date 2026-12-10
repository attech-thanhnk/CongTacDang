using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using CongTacDang.Application.Common;
using CongTacDang.Application.Common.Interfaces;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.DTOs;
using CongTacDang.Application.Organization;
using CongTacDang.Application.Reports;
using CongTacDang.Application.Services;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.Domain.Evaluation;
using CongTacDang.Infrastructure.Data;
using CongTacDang.Infrastructure.Documents;
using CongTacDang.Infrastructure.Documents.Forms;
using static CongTacDang.Infrastructure.Documents.ExcelFormLayout;

namespace CongTacDang.Infrastructure.Services;

/// <summary>Kết xuất biểu mẫu (Word, Excel) và báo cáo nội bộ; bố cục theo biểu mẫu gốc.</summary>
public partial class ReportService : IReportService
{
    private readonly CongTacDangDbContext _db;
    private readonly IUserRepository _userRepo;
    private readonly IOrganizationRepository _orgRepo;
    private readonly IEvaluationRepository _evalRepo;
    private readonly IWordTemplateStore _templates;
    private readonly IPdfConverter _pdfConverter;
    private readonly IOrganizationSettingsService _orgSettings;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IExpertCrosscheckService _crosschecks;
    private readonly IControlCheckService _controlChecks;
    private readonly ICalibrationService _calibrations;

    public ReportService(
        CongTacDangDbContext db,
        IUserRepository userRepo,
        IOrganizationRepository orgRepo,
        IEvaluationRepository evalRepo,
        IWordTemplateStore templates,
        IPdfConverter pdfConverter,
        IOrganizationSettingsService orgSettings,
        IUnitOfWork unitOfWork,
        IExpertCrosscheckService crosschecks,
        IControlCheckService controlChecks,
        ICalibrationService calibrations)
    {
        _db = db;
        _userRepo = userRepo;
        _orgRepo = orgRepo;
        _evalRepo = evalRepo;
        _templates = templates;
        _pdfConverter = pdfConverter;
        _orgSettings = orgSettings;
        _unitOfWork = unitOfWork;
        _crosschecks = crosschecks;
        _controlChecks = controlChecks;
        _calibrations = calibrations;
    }

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    #region Báo cáo nội bộ

    public async Task<ReportFileResult> ExportCadresReportAsync(CongTacDang.Application.Common.Security.ScopeFilter scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        // Chỉ cán bộ thuộc phạm vi report.export của người yêu cầu.
        var members = (await _userRepo.GetAllWithDetailsAsync())
            .Where(m => scope.Matches(null, m.DepartmentId, m.PartyCellId))
            .ToList();
        var partyPositions = await PartyPositionNamesAsync(members.Select(m => m.Id), DateTime.UtcNow);
        var org = await _orgSettings.GetAsync();

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Danh sách cán bộ");

        ws.Cell("A1").Value = org.PartyCommitteeName;
        ws.Cell("A1").Style.Font.Bold = true;

        ws.Cell("A3").Value = $"DANH SÁCH CÁN BỘ LÃNH ĐẠO, QUẢN LÝ {org.ShortName.ToUpperInvariant()}";
        ws.Range("A3:H3").Merge().Style.Font.SetBold(true).Font.SetFontSize(13).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Cell("A4").Value = "(Báo cáo nội bộ — không thuộc danh mục biểu mẫu HD03)";
        ws.Range("A4:H4").Merge().Style.Font.SetItalic(true).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

        var headers = new[] { "STT", "Họ và tên", "Số thẻ Đảng", "Chi bộ", "Chức vụ Đảng", "Đơn vị chuyên môn", "Chức danh chính quyền", "Trạng thái" };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(5, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        var row = 6;
        var stt = 1;
        foreach (var m in members)
        {
            ws.Cell(row, 1).Value = stt++;
            ws.Cell(row, 2).Value = m.FullName;
            ws.Cell(row, 3).Value = m.PartyCardNumber ?? "";
            ws.Cell(row, 4).Value = m.PartyCell?.Name ?? "";
            ws.Cell(row, 5).Value = partyPositions.GetValueOrDefault(m.Id) ?? "";
            ws.Cell(row, 6).Value = m.Department?.Name ?? "";
            ws.Cell(row, 7).Value = m.PositionTitle ?? "";
            ws.Cell(row, 8).Value = m.IsActive ? "Đang hoạt động" : "Đã khóa";
            for (var c = 1; c <= 8; c++)
                ws.Cell(row, c).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            row++;
        }

        ws.Columns().AdjustToContents();
        PrintSetup(ws, landscape: true, repeatFirstRow: 5);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ReportFileResult
        {
            FileBytes = stream.ToArray(),
            FileName = $"DanhSach_CanBo_{SafeName(org.ShortName, "DonVi")}.xlsx"
        };
    }

    /// <summary>Báo cáo nội bộ: trần Hoàn thành xuất sắc theo nhóm chức danh trong từng cấp quyết định (gồm tổ chức con).</summary>
    public async Task<ReportFileResult> ExportExcellentQuotaReportAsync(Guid? periodId = null, Guid? partyCellId = null, ReportFormat format = ReportFormat.Original)
    {
        var (activePeriod, records, scopeCell) = await LoadExcelScopeAsync(periodId, partyCellId);
        var rule = QuotaRule(activePeriod);
        var groups = await QuotaGroupsAsync(activePeriod, records);
        var org = await _orgSettings.GetAsync();

        const int last = 11;
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Kiểm soát tỷ lệ xuất sắc");
        ws.Cell("A1").Value = org.SuperiorPartyName;
        ws.Cell("A2").Value = org.PartyCommitteeName;
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A2").Style.Font.Bold = true;

        ws.Cell("A4").Value = $"BÁO CÁO NỘI BỘ — KIỂM SOÁT TỶ LỆ HOÀN THÀNH XUẤT SẮC NHIỆM VỤ THEO NHÓM CHỨC DANH ({ExcelTitleSuffix(activePeriod, scopeCell)})";
        ws.Range(4, 1, 4, last).Merge().Style.Font.SetBold(true).Font.SetFontSize(13).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Cell("A5").Value = $"(Số Xuất sắc tối đa = {FormText.Number(rule.EffectiveRatio * 100, 0)}% số \"Hoàn thành tốt nhiệm vụ\" của nhóm chức danh, "
            + "làm tròn từ 0,5 trở lên thành 1; không tính người đứng đầu. Vượt trần chỉ để cảnh báo.)";
        ws.Range(5, 1, 5, last).Merge().Style.Font.SetItalic(true).Font.SetFontSize(10).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

        var headers = new[]
        {
            "STT", "Cấp quyết định", "Mã chức danh", "Nhóm chức danh", "Tổng số hồ sơ", "Người đứng đầu (không tính)",
            "Hoàn thành tốt", "Hoàn thành xuất sắc", "Xuất sắc tối đa", "Tỷ lệ xuất sắc / hoàn thành tốt (%)", "Kết luận"
        };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(7, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Alignment.WrapText = true;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        var row = 8;
        var stt = 1;
        foreach (var g in groups)
        {
            ws.Cell(row, 1).Value = stt++;
            ws.Cell(row, 2).Value = PositionRules.AuthorityName(g.Authority);
            ws.Cell(row, 3).Value = g.StatCode ?? string.Empty;
            ws.Cell(row, 4).Value = ExcellentQuotaCalculator.GroupName(g.StatCode);
            ws.Cell(row, 5).Value = g.Total;
            ws.Cell(row, 6).Value = g.Heads;
            ws.Cell(row, 7).Value = g.Good;
            ws.Cell(row, 8).Value = g.Excellent;
            ws.Cell(row, 9).Value = g.MaxExcellent;
            ws.Cell(row, 10).Value = g.ExcellentPercentOfGood is { } pct ? FormText.Number(pct, 1) + "%" : string.Empty;
            ws.Cell(row, 11).Value = g.IsExceeding ? $"Vượt trần {g.Excess} người" : "Trong giới hạn";
            if (g.IsExceeding)
            {
                ws.Cell(row, 11).Style.Font.FontColor = XLColor.Red;
                ws.Cell(row, 11).Style.Font.Bold = true;
            }
            ws.Cell(row, 4).Style.Alignment.WrapText = true;
            for (var col = 1; col <= last; col++)
                ws.Cell(row, col).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            row++;
        }
        if (groups.Count == 0)
            ws.Cell(row, 1).Value = "Kỳ chưa có hồ sơ trong phạm vi báo cáo.";

        ws.Column(1).Width = 5;
        ws.Column(2).Width = 26;
        ws.Column(3).Width = 9;
        ws.Column(4).Width = 50;
        for (var c = 5; c <= 10; c++)
            ws.Column(c).Width = 13;
        ws.Column(11).Width = 18;
        PrintSetup(ws, landscape: true, repeatFirstRow: 7);
        FitRowHeights(ws);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return await ToResultAsync(stream.ToArray(), XlsxMimeType, ExcelFileName("Bao cao noi bo - Kiem soat ty le Xuat sac", (await _orgSettings.GetAsync()).ShortName, activePeriod, scopeCell), format);
    }

    #endregion

    #region Mẫu 14, 15A, 15B (bảng tính — HD03 V.1: lập trên file Excel)

    /// <summary>Tiêu đề và cột Mẫu 14 đúng nguyên văn biểu mẫu gốc.</summary>
    private static readonly string[] Form14Columns =
    {
        "TT", "Họ và tên", "Chức vụ, đơn vị công tác (đảng, chính quyền, đoàn thể)", "Mã chức danh",
        "Điểm nhóm tiêu chí chung", "Điểm nhóm tiêu chí kết quả thực hiện chức trách, NV được giao", "Mức tự xếp loại đề xuất",
        "Tập thể lãnh đạo phòng/trung tâm, ban, đơn vị đề xuất",
        "Cơ quan tham mưu về công tác TCCB hoặc tổ chức, cá nhân được giao nhiệm vụ thực hiện tổng hợp, thẩm định và đề xuất",
        "Cấp có thẩm quyền trực tiếp sử dụng cán bộ đề xuất",
        "Ban Thường vụ Đảng ủy TCT hoặc đảng ủy, chi ủy cơ sở quyết định, phê duyệt mức xếp loại",
        "Tóm tắt căn cứ, cơ sở lý do trong trường hợp đề xuất mức xếp loại hoàn thành xuất sắc hoặc mức xếp loại không hoàn thành nhiệm vụ hoặc các nội dung khác (nếu có)",
        "Đề xuất nội dung liên quan về công tác cán bộ (nếu có)"
    };

    /// <summary>Mẫu 14: mỗi cấp quyết định (theo ảnh chụp trên hồ sơ) một trang tính.</summary>
    public async Task<ReportFileResult> ExportForm14ReportAsync(Guid? periodId = null, Guid? partyCellId = null, ReportFormat format = ReportFormat.Original)
    {
        var (period, records, scopeCell) = await LoadExcelScopeAsync(periodId, partyCellId);
        var at = PositionDate(period);
        var header = await ReportHeaderAsync(scopeCell);
        var org = await _orgSettings.GetAsync();
        var held = await HeldPositionsAsync(records.Select(r => r.MemberId), at);
        var settings = SettingsOrNull(period);

        using var workbook = new XLWorkbook();
        foreach (var (authority, sheetName, decider) in new[]
        {
            (ApprovalAuthority.CoSo, "Mẫu 14 - ĐU cơ sở", "ĐẢNG ỦY CƠ SỞ"),
            (ApprovalAuthority.CapTren, "Mẫu 14 - BTV ĐUTCT", "BAN THƯỜNG VỤ ĐẢNG ỦY TỔNG CÔNG TY")
        })
        {
            var ws = workbook.Worksheets.Add(sheetName);
            var last = Form14Columns.Length;
            WriteFormHeader(ws, last, "Mẫu 14", header, org.Location, leftColumns: 4);
            TitleRow(ws, 5, last, $"DANH SÁCH ĐÁNH GIÁ VÀ ĐỀ XUẤT XẾP LOẠI QUÝ {QuarterYear(period, " NĂM ")}", bold: true);
            TitleRow(ws, 6, last, $"ĐỐI VỚI CÁN BỘ THUỘC DIỆN {decider} QUYẾT ĐỊNH, PHÊ DUYỆT MỨC XẾP LOẠI", bold: true);

            // Hai dòng tiêu đề: cột 5–7 gộp nhóm "Cá nhân tự chấm điểm, đề xuất mức xếp loại".
            const int h1 = 8, h2 = 9, numbers = 10;
            for (var c = 1; c <= last; c++)
            {
                if (c is >= 5 and <= 7)
                {
                    ws.Cell(h2, c).Value = Form14Columns[c - 1];
                    continue;
                }
                ws.Cell(h1, c).Value = Form14Columns[c - 1];
                ws.Range(h1, c, h2, c).Merge();
            }
            ws.Cell(h1, 5).Value = "Cá nhân tự chấm điểm, đề xuất mức xếp loại";
            ws.Range(h1, 5, h1, 7).Merge();
            for (var c = 1; c <= last; c++)
                ws.Cell(numbers, c).Value = c;
            StyleHeader(ws.Range(h1, 1, numbers, last));

            var row = numbers + 1;
            var stt = 1;
            foreach (var r in FormOrder(records.Where(r => r.ApprovalAuthority == authority), held))
            {
                var positions = held.GetValueOrDefault(r.MemberId) ?? new List<MemberPosition>();
                var unitLeader = ProposalColumns.IsUnitLeaderProposal(r, settings);
                var values = new object?[]
                {
                    stt++,
                    r.Member?.FullName,
                    PositionAndUnit(r, positions),
                    PositionRules.PersonStatCode(positions.Select(PositionRules.Held)),
                    r.SelfScoredAt.HasValue ? r.GeneralCriteriaScore : null,
                    r.SelfScoredAt.HasValue ? r.TasksScore : null,
                    GradeOrBlank(r.SelfProposedGrade),
                    GradeOrBlank(ProposalColumns.Collective(r, unitLeader).Grade),
                    GradeOrBlank(r.ReviewedGrade()),
                    GradeOrBlank(ProposalColumns.DirectSupervisor(r, unitLeader).Grade),
                    r.DecisionRecordedAt != null ? FormText.Grade(r.FinalGrade) : GradeOrBlank(r.FinalGrade),
                    Rationale(r),
                    r.CadreWorkProposal
                };
                for (var c = 1; c <= last; c++)
                {
                    var cell = ws.Cell(row, c);
                    switch (values[c - 1])
                    {
                        case int n: cell.Value = n; break;
                        case double d: SetScore(cell, d); break;
                        case string s: cell.Value = s; break;
                    }
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Alignment.WrapText = true;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                }
                row++;
            }

            row++;
            ws.Cell(row++, 1).Value = "Ghi chú: - Mẫu này được áp dụng chung đối với tất cả các cấp tại cột 8, 9, 10, 11.";
            ws.Cell(row++, 1).Value = "- Cột 4 (Mã chức danh): Ghi mã chức danh theo Mẫu 15.";
            ws.Cell(row++, 1).Value = "- Cột 12, 13 ghi ý kiến của cấp đề xuất hoặc cấp quyết định, phê duyệt mức xếp loại.";
            row++;
            SignatureRow(ws, row, last, "NGƯỜI LẬP", "(Ký, ghi rõ họ tên)",
                "T/M CẤP ỦY (HOẶC TẬP THỂ LÃNH ĐẠO, QUẢN LÝ CƠ QUAN, ĐƠN VỊ)", "(Ký, ghi rõ họ tên và đóng dấu)");

            ws.Column(1).Width = 5;
            ws.Column(2).Width = 22;
            ws.Column(3).Width = 30;
            ws.Column(4).Width = 8;
            for (var c = 5; c <= last; c++)
                ws.Column(c).Width = c >= 12 ? 30 : 14;
            PrintSetup(ws, landscape: true, h1, numbers);
            FitRowHeights(ws);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return await ToResultAsync(stream.ToArray(), XlsxMimeType, Hd03FileName("14", org.ShortName, scopeCell, period, ".xlsx"), format);
    }

    /// <summary>Mẫu 15A: mã M1–M16, diện cấp trên quyết định.</summary>
    public Task<ReportFileResult> ExportForm15AReportAsync(Guid? periodId = null, Guid? partyCellId = null, ReportFormat format = ReportFormat.Original)
        => ExportStatCodeFormAsync(periodId, partyCellId, format, Hd03FormCatalog.Form15AFirstCode, Hd03FormCatalog.Form15ALastCode, "15A",
            "(Đối tượng đề nghị BTVĐUTCT quyết định, phê duyệt mức xếp loại)", "Mức xếp loại đề nghị BTVĐUTCT quyết định");

    /// <summary>Mẫu 15B: mã M17–M26, diện cơ sở quyết định.</summary>
    public Task<ReportFileResult> ExportForm15BReportAsync(Guid? periodId = null, Guid? partyCellId = null, ReportFormat format = ReportFormat.Original)
        => ExportStatCodeFormAsync(periodId, partyCellId, format, Hd03FormCatalog.Form15BFirstCode, Hd03FormCatalog.Form15BLastCode, "15B",
            "(Đối tượng thuộc diện Đảng ủy/Chi ủy cơ sở quyết định, phê duyệt mức xếp loại)", "Mức xếp loại");

    /// <summary>Mẫu 15A/15B: một dòng mỗi mã chức danh và dòng tổng; cán bộ chưa có mã ghi ở trang "Kiểm tra dữ liệu".</summary>
    private async Task<ReportFileResult> ExportStatCodeFormAsync(Guid? periodId, Guid? partyCellId, ReportFormat format,
        int firstCode, int lastCode, string formName, string subject, string gradeGroupTitle)
    {
        var (period, records, scopeCell) = await LoadExcelScopeAsync(periodId, partyCellId);
        var statCodes = await PersonStatCodesAsync(records.Select(r => r.MemberId), PositionDate(period));
        var header = await ReportHeaderAsync(scopeCell);
        var org = await _orgSettings.GetAsync();

        var coded = records
            .Select(r => (Record: r, Order: PositionRules.StatCodeOrder(statCodes.GetValueOrDefault(r.MemberId))))
            .ToList();
        var inForm = coded.Where(x => x.Order >= firstCode && x.Order <= lastCode).ToList();
        // Cảnh báo vượt trần ở cột "Ghi chú"; trần tính theo nhóm chức danh trong cấp quyết định.
        var quotaGroups = await QuotaGroupsAsync(period, records);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add($"Mẫu {formName}");
        const int last = 11;
        WriteFormHeader(ws, last, $"Mẫu {formName}", header, org.Location, leftColumns: 3);
        TitleRow(ws, 5, last, $"TỔNG HỢP KẾT QUẢ ĐÁNH GIÁ, XẾP LOẠI CÁN BỘ QUÝ {QuarterYear(period, " NĂM ")}", bold: true);
        TitleRow(ws, 6, last, subject, bold: true);
        TitleRow(ws, 7, last, "-----", bold: false);

        const int h1 = 8, h2 = 9, numbers = 10;
        var titles = new[]
        {
            "TT", "Đối tượng đánh giá, xếp loại", "Mã chức danh", "Tổng số đối tượng đánh giá, xếp loại", null, null, null, null, null,
            "Tỷ lệ % xếp loại xuất sắc trong số xếp loại tốt trở lên", "Ghi chú"
        };
        for (var c = 1; c <= last; c++)
        {
            if (titles[c - 1] == null)
                continue;
            ws.Cell(h1, c).Value = titles[c - 1];
            ws.Range(h1, c, h2, c).Merge();
        }
        ws.Cell(h1, 5).Value = gradeGroupTitle;
        ws.Range(h1, 5, h1, 9).Merge();
        var gradeTitles = new[] { "Hoàn thành xuất sắc nhiệm vụ", "Hoàn thành tốt nhiệm vụ", "Hoàn thành nhiệm vụ", "Không hoàn thành nhiệm vụ", "Chưa xếp loại" };
        for (var i = 0; i < gradeTitles.Length; i++)
            ws.Cell(h2, 5 + i).Value = gradeTitles[i];
        for (var c = 1; c <= last; c++)
            ws.Cell(numbers, c).Value = c;
        StyleHeader(ws.Range(h1, 1, numbers, last));

        var row = numbers + 1;
        void WriteRow(string order, string name, string code, IReadOnlyCollection<EvaluationRecord> group, bool bold)
        {
            var counts = CountGrades(group);
            ws.Cell(row, 1).Value = order;
            ws.Cell(row, 2).Value = name;
            ws.Cell(row, 3).Value = code;
            ws.Cell(row, 4).Value = counts.Total;
            ws.Cell(row, 5).Value = counts.Excellent;
            ws.Cell(row, 6).Value = counts.Good;
            ws.Cell(row, 7).Value = counts.Satisfactory;
            ws.Cell(row, 8).Value = counts.Unsatisfactory;
            ws.Cell(row, 9).Value = counts.NotRated;
            if (counts.ExcellentPercent is { } pct)
                ws.Cell(row, 10).Value = FormText.Number(pct, 1) + "%";
            if (code.Length > 0 && QuotaWarning(quotaGroups.Where(g => g.StatCode == code)) is { } warning)
            {
                ws.Cell(row, 11).Value = warning;
                ws.Cell(row, 11).Style.Font.FontColor = XLColor.Red;
                ws.Cell(row, 11).Style.Alignment.WrapText = true;
            }
            var range = ws.Range(row, 1, row, last);
            range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            range.Style.Font.Bold = bold;
            ws.Cell(row, 2).Style.Alignment.WrapText = true;
            row++;
        }

        for (var order = firstCode; order <= lastCode; order++)
        {
            var code = "M" + order.ToString(CultureInfo.InvariantCulture);
            var group = inForm.Where(x => x.Order == order).Select(x => x.Record).ToList();
            WriteRow((order - firstCode + 1).ToString(CultureInfo.InvariantCulture),
                Hd03FormCatalog.StatCodeSubjects.GetValueOrDefault(code) ?? code, code, group, bold: false);
        }
        WriteRow(string.Empty, "Tổng cộng", string.Empty, inForm.Select(x => x.Record).ToList(), bold: true);

        row++;
        ws.Cell(row, 1).Value = "Ghi chú: Để tránh trùng lặp số liệu thì ưu tiên thống kê theo nhóm chức danh có thứ tự đứng trước.";
        ws.Range(row, 1, row, last).Merge().Style.Font.SetItalic(true);
        row += 2;
        SignatureRow(ws, row, last, "NGƯỜI LẬP", "(ký, ghi rõ họ tên)", CollectiveFormText.SignOnBehalf(header.Organization) ?? "T/M ĐẢNG ỦY (CHI BỘ)", "(ký, ghi rõ họ tên và đóng dấu)");

        ws.Column(1).Width = 5;
        ws.Column(2).Width = 45;
        ws.Column(3).Width = 9;
        for (var c = 4; c <= 9; c++)
            ws.Column(c).Width = 12;
        ws.Column(10).Width = 16;
        ws.Column(11).Width = 12;
        PrintSetup(ws, landscape: true, h1, numbers);
        FitRowHeights(ws);

        // Trang kiểm tra (không in): cán bộ chưa có mã chức danh thống kê.
        var withoutCode = coded.Where(x => x.Order == null).Select(x => x.Record).ToList();
        var check = workbook.Worksheets.Add("Kiểm tra dữ liệu");
        check.Cell(1, 1).Value = withoutCode.Count == 0
            ? "Mọi cán bộ trong phạm vi đã có mã chức danh thống kê."
            : $"Có {withoutCode.Count} cán bộ chưa có chức vụ mang mã chức danh thống kê nên không được đưa vào Mẫu 15A/15B. "
              + "Hãy cập nhật chức vụ của cán bộ hoặc mã thống kê trong danh mục chức vụ.";
        var checkRow = 3;
        foreach (var r in withoutCode)
            check.Cell(checkRow++, 1).Value = r.Member?.FullName ?? r.MemberId.ToString();
        check.Column(1).Width = 60;
        ExcludeFromPrint(check);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return await ToResultAsync(stream.ToArray(), XlsxMimeType, Hd03FileName(formName, org.ShortName, scopeCell, period, ".xlsx"), format);
    }

    /// <summary>
    /// Cột chức vụ Mẫu 03/11/13/14, QĐ: chức danh in (đã kèm đơn vị) của chức vụ Đảng, chính quyền, đoàn thể theo thứ tự danh mục;
    /// chưa khai báo chức vụ → chức danh trên hồ sơ cán bộ kèm đơn vị công tác.
    /// </summary>
    private static string PositionAndUnit(EvaluationRecord record, IReadOnlyCollection<MemberPosition> positions)
    {
        if (positions.Count > 0 && PositionRules.JoinFormTitles(positions) is { Length: > 0 } titles)
            return titles;
        var unit = record.Department?.Name ?? record.Member?.Department?.Name;
        return string.Join(" — ", new[] { record.Member?.PositionTitle, unit }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    /// <summary>Cột 12 Mẫu 14: căn cứ, lý do khi đề xuất Hoàn thành xuất sắc hoặc Không hoàn thành nhiệm vụ; lý do của cấp quyết định đứng đầu.</summary>
    private static string? Rationale(EvaluationRecord record)
    {
        // Chưa xếp loại: in lý do như cột Ghi chú của Phụ lục Quyết định.
        if (record.IsMarkedNotRated())
            return FormText.OrNull(record.NotRatedReason?.Trim());
        var grade = ReportGrade(record);
        if (grade is not (EvaluationGrade.HoanThanhXuatSac or EvaluationGrade.KhongHoanThanh))
            return null;
        var parts = new[] { record.DecisionExplanation, record.AppraisalExplanation, record.AppraisalComment, record.DirectorComment, record.CollectiveComment }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .Distinct()
            .ToList();
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    private static string? GradeOrBlank(EvaluationGrade grade) =>
        grade == EvaluationGrade.ChuaXepLoai ? null : FormText.Grade(grade);

    /// <summary>Không có kỳ hoặc cấu hình lỗi định dạng → null (biểu mẫu vẫn in được).</summary>
    private static PeriodSettings? SettingsOrNull(EvaluationPeriod? period)
    {
        if (period == null)
            return null;
        try
        {
            return period.GetSettings();
        }
        catch (FormatException)
        {
            return null;
        }
    }

    #endregion

    #region Mẫu 16 — báo cáo Word của cấp ủy

    private const string Form16Code = "M16";
    private static readonly JsonSerializerOptions DraftJson = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<Form16DraftDto> GetForm16DraftAsync(Guid periodId, Guid? partyCellId)
    {
        var period = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId)
            ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");
        var (_, records, cell) = await LoadExcelScopeAsync(periodId, partyCellId);
        var draft = await _db.Set<ReportDraft>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.PeriodId == periodId && d.PartyCellId == partyCellId && d.FormCode == Form16Code);
        var header = await ReportHeaderAsync(cell);
        var statCodes = await PersonStatCodesAsync(records.Select(r => r.MemberId), PositionDate(period));

        // Báo cáo của chính Đảng bộ (tổ chức gốc): hội nghị cấp Công ty không gắn tổ chức Đảng.
        var committee = partyCellId.HasValue && IsPartyCommittee(cell, await _orgSettings.GetAsync());
        var latestDecision = await _db.EvaluationMeetings.AsNoTracking()
            .Where(m => m.PeriodId == periodId && m.Stage == WorkflowStep.B4_DECISION
                && (partyCellId == null || m.PartyCellId == partyCellId || (committee && m.PartyCellId == null)))
            .OrderByDescending(m => m.StartedAt)
            .Select(m => (DateTime?)m.StartedAt)
            .FirstOrDefaultAsync();
        var quotaGroups = await QuotaGroupsAsync(period, records);

        return new Form16DraftDto
        {
            PeriodId = period.Id,
            PeriodName = period.Name,
            PartyCellId = partyCellId,
            PartyOrganizationName = header.UnitName ?? string.Empty,
            Version = draft?.Version,
            UpdatedAt = draft?.UpdatedAt ?? draft?.CreatedAt,
            Content = ReadDraft(draft?.Content),
            BaseRows = Summarize(records.Where(r => r.ApprovalAuthority == ApprovalAuthority.CoSo), statCodes,
                quotaGroups.Where(g => g.Authority == ApprovalAuthority.CoSo).ToList()),
            SuperiorRows = Summarize(records.Where(r => r.ApprovalAuthority == ApprovalAuthority.CapTren), statCodes,
                quotaGroups.Where(g => g.Authority == ApprovalAuthority.CapTren).ToList()),
            SuggestedMeetingDate = latestDecision.HasValue ? CollectiveFormText.Date(latestDecision.Value) : null
        };
    }

    /// <inheritdoc />
    public async Task<Form16DraftDto> SaveForm16DraftAsync(Guid periodId, Guid? partyCellId, Guid requesterId, SaveForm16DraftDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        _ = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId)
            ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");
        var content = CleanDraft(dto.Content ?? new Form16DraftContentDto());
        var json = JsonSerializer.Serialize(content, DraftJson);

        var draft = await _db.Set<ReportDraft>()
            .FirstOrDefaultAsync(d => d.PeriodId == periodId && d.PartyCellId == partyCellId && d.FormCode == Form16Code);
        if (draft == null)
        {
            if (dto.Version.HasValue)
                throw new CongTacDang.Application.Common.Exceptions.ConflictException(
                    "Bản nháp Mẫu 16 đã bị xóa hoặc chưa từng được lưu. Hãy tải lại trang rồi nhập lại.");
            _db.Set<ReportDraft>().Add(new ReportDraft
            {
                PeriodId = periodId,
                PartyCellId = partyCellId,
                FormCode = Form16Code,
                Content = json,
                CreatedBy = requesterId,
                UpdatedBy = requesterId,
                UpdatedAt = DateTime.UtcNow
            });
        }
        else
        {
            // Không gửi phiên bản mà đã có bản nháp: người khác vừa lưu, ghi đè sẽ mất nội dung của họ.
            if (!dto.Version.HasValue)
                throw new CongTacDang.Application.Common.Exceptions.ConflictException(
                    "Bản nháp Mẫu 16 vừa được người khác lưu. Hãy tải lại trang để xem nội dung mới nhất rồi nhập lại phần của bạn.");
            draft.Content = json;
            draft.UpdatedBy = requesterId;
            draft.UpdatedAt = DateTime.UtcNow;
            _unitOfWork.SetOriginalVersion(draft, dto.Version);
        }
        await _unitOfWork.SaveChangesAsync();
        return await GetForm16DraftAsync(periodId, partyCellId);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau16DocxAsync(Guid periodId, Guid? partyCellId, ReportFormat format = ReportFormat.Original)
    {
        var period = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId)
            ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");
        var draft = await GetForm16DraftAsync(periodId, partyCellId);
        var cell = partyCellId.HasValue ? await _db.PartyCells.AsNoTracking().FirstOrDefaultAsync(c => c.Id == partyCellId.Value) : null;
        var header = await ReportHeaderAsync(cell);
        var org = await _orgSettings.GetAsync();
        // Nơi nhận khi chưa ghi: Đảng bộ gửi Ban Thường vụ cấp trên, tổ chức trực thuộc gửi Đảng ủy cơ sở.
        var baseCommittee = CollectiveFormText.CommitteeInSentence(CollectiveFormText.PartyCommitteeInSentence(org));
        var superior = CollectiveFormText.CommitteeInSentence(
            CollectiveFormText.NameInSentence(org.SuperiorPartyName, org.CompanyName, org.ParentCompanyName));
        var recipient = IsPartyCommittee(cell, org) ? (superior == null ? null : "Ban Thường vụ " + superior) : baseCommittee;
        var signer = await PartySignerAsync(period, partyCellId);
        var bytes = await RenderWordAsync(Mau16Data.TemplateFileName,
            Mau16Data.From(period, header, draft, recipient, baseCommittee, signer.Name, IsPartyCommittee(cell, org), signer.SignTitle));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("16", org.ShortName, cell, period, ".docx"), format);
    }

    /// <summary>Người ký thay mặt một đơn vị hoặc tổ chức Đảng; <c>SignTitle</c> null khi cấp trưởng ký (giữ chữ của mẫu).</summary>
    private sealed record UnitSigner(Guid UserId, string FullName, string? SignTitle);

    /// <summary>Bí thư ký báo cáo tập thể (Mẫu 06–08): theo chức vụ của tổ chức Đảng của hồ sơ.</summary>
    private async Task<UnitSigner?> CollectiveSecretaryAsync(CollectiveEvaluationRecord record) =>
        record.PartyCellId.HasValue ? await PartySecretaryAsync(record.Period, record.PartyCellId) : null;

    /// <summary>Thủ trưởng đơn vị (chính quyền) tại thời điểm kỳ; <c>Title</c> là chức danh in ở mục thông tin.</summary>
    private async Task<(UnitSigner? Signer, string? Title)> DepartmentHeadAsync(EvaluationPeriod period, Guid? departmentId)
    {
        if (departmentId == null)
            return (null, null);
        var at = PositionDate(period);
        var signer = await UnitSignerAsync(PositionSide.Administrative, departmentId.Value, at);
        return signer == null ? (null, null) : (signer, await FormPositions.PrimaryTitleAsync(_db, signer.UserId, at));
    }

    /// <summary>
    /// Cấp trưởng của đơn vị (người chính thức trước người được giao quyền); không có cấp trưởng thì cấp phó được giao
    /// vai trò lãnh đạo của chính đơn vị đó ký, có từ hai người trở lên thì để trống cho ký tay.
    /// </summary>
    private async Task<UnitSigner?> UnitSignerAsync(PositionSide side, Guid unitId, DateTime at)
    {
        var held = _db.MemberPositions.AsNoTracking()
            .Where(mp => mp.Position != null && mp.Position.Side == side && mp.User != null
                && (side == PositionSide.Party ? mp.PartyCellId == unitId : mp.DepartmentId == unitId)
                && mp.ValidFrom <= at && (mp.ValidTo == null || mp.ValidTo > at));
        var head = await held.Where(mp => mp.Position!.IsHead)
            .OrderBy(mp => mp.IsActing).ThenBy(mp => mp.Position!.SortOrder).ThenByDescending(mp => mp.ValidFrom)
            .Select(mp => new UnitSigner(mp.UserId, mp.User!.FullName, null))
            .FirstOrDefaultAsync();
        if (head != null)
            return head;

        // Vai trò lãnh đạo nhận theo quyền, không theo tên vai trò; còn hiệu lực trong khoảng từ thời điểm xét đến nay.
        var permission = side == PositionSide.Party ? PermissionCodes.EvaluationCellConfirm : PermissionCodes.EvaluationUnitReview;
        var scope = side == PositionSide.Party ? RoleScopeType.PartyCell : RoleScopeType.Department;
        var now = DateTime.UtcNow;
        var leaders = _db.Set<UserRoleAssignment>().AsNoTracking()
            .Where(a => a.ScopeType == scope && a.ScopeId == unitId && a.ValidFrom <= now && (a.ValidTo == null || a.ValidTo > at)
                && a.Role != null && !a.Role.IsDeleted && a.Role.Permissions.Any(p => p.Code == permission))
            .Select(a => a.UserId);
        // Cấp phó là chức vụ "Phó <chức vụ đứng đầu>" (vd. Phó Bí thư Đảng bộ bộ phận); kiêm chức vụ khác ở cùng tổ chức không tính.
        var headNames = (await _db.Positions.AsNoTracking().Where(p => p.IsHead && p.Side == side).Select(p => p.Name).ToListAsync())
            .Select(n => "Phó " + n.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deputies = (await held.Where(mp => !mp.Position!.IsHead && leaders.Contains(mp.UserId))
                .Select(mp => new { mp.UserId, mp.User!.FullName, mp.Position!.Name })
                .ToListAsync())
            .Where(d => headNames.Contains(d.Name.Trim()))
            .GroupBy(d => d.UserId).Select(g => g.First()).ToList();
        return deputies.Count == 1
            ? new UnitSigner(deputies[0].UserId, deputies[0].FullName,
                CollectiveFormText.DeputySignTitle(side == PositionSide.Party, deputies[0].Name))
            : null;
    }

    /// <summary>Đơn vị chính quyền ứng với tổ chức Đảng: đơn vị chung gần nhất của các đảng viên sinh hoạt trong tổ chức (kể cả tổ chức con).</summary>
    private async Task<Guid?> CellDepartmentIdAsync(Guid? partyCellId)
    {
        if (partyCellId == null)
            return null;
        var cellPath = await _db.PartyCells.AsNoTracking().Where(c => c.Id == partyCellId).Select(c => c.Path).FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(cellPath))
            return null;
        var paths = await _db.PartyMemberProfiles.AsNoTracking()
            .Where(p => p.PartyCell != null && p.PartyCell.Path.StartsWith(cellPath) && p.Department != null)
            .Select(p => p.Department!.Path).Distinct().ToListAsync();
        if (paths.Count == 0)
            return null;
        var common = paths.Select(p => p.Split('/', StringSplitOptions.RemoveEmptyEntries)).Aggregate((a, b) => a.Zip(b).TakeWhile(x => x.First == x.Second).Select(x => x.First).ToArray());
        return common.Length > 0 && Guid.TryParse(common[^1], out var id) ? id : null;
    }

    /// <summary>Bí thư của tổ chức tại thời điểm xét của kỳ (không có thì Phó Bí thư phụ trách); toàn Đảng bộ → tổ chức gốc.</summary>
    private async Task<UnitSigner?> PartySecretaryAsync(EvaluationPeriod period, Guid? partyCellId)
    {
        var cellId = partyCellId ?? await RootPartyCellIdAsync();
        return cellId == null ? null : await UnitSignerAsync(PositionSide.Party, cellId.Value, PositionDate(period));
    }

    private async Task<string?> PartySecretaryNameAsync(EvaluationPeriod period, Guid? partyCellId) =>
        (await PartySecretaryAsync(period, partyCellId))?.FullName;

    #endregion

    #region Quyết định xếp loại kèm Phụ lục — văn bản Word của cấp ủy cơ sở

    /// <inheritdoc />
    public async Task<DecisionReadinessDto> GetDecisionReadinessAsync(Guid periodId)
    {
        var (_, _, problem) = await DecisionScopeAsync(periodId);
        return new DecisionReadinessDto { Ready = problem == null, Message = problem };
    }

    /// <summary>Hồ sơ của Quyết định: toàn Đảng bộ, diện cơ sở, bước quyết định làm trong hệ thống.
    /// <c>Problem</c> khác null → chưa lập được Quyết định.</summary>
    private async Task<(EvaluationPeriod Period, List<EvaluationRecord> Decided, string? Problem)> DecisionScopeAsync(Guid periodId)
    {
        var (loadedPeriod, records, _) = await LoadExcelScopeAsync(periodId, null);
        var period = loadedPeriod ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");
        PeriodSettings settings;
        try
        {
            settings = period.GetSettings();
        }
        catch (FormatException)
        {
            return (period, new List<EvaluationRecord>(),
                "Lập Quyết định không thành công: cấu hình của kỳ đánh giá bị lỗi định dạng. Hãy liên hệ người quản lý kỳ.");
        }

        var decided = records
            .Where(r => r.ApprovalAuthority == ApprovalAuthority.CoSo
                && EvaluationMapping.ProfileOf(settings, r).Mode(WorkflowStep.B4_DECISION) == StepMode.Internal)
            .ToList();
        if (decided.Count == 0)
            return (period, decided,
                "Kỳ đánh giá không có hồ sơ nào thuộc diện Đảng ủy (Chi ủy) cơ sở quyết định nên không có Quyết định để lập.");
        var pending = decided.Where(r => r.DecisionRecordedAt == null).ToList();
        if (pending.Count > 0)
        {
            // Nêu tối đa 3 tên để thông báo gọn khi nhiều người; danh sách đủ xem ở Việc cần xử lý.
            const int shown = 3;
            var names = string.Join(", ", pending.Take(shown).Select(r => r.Member?.FullName ?? r.MemberId.ToString()));
            var more = pending.Count > shown ? $" và {pending.Count - shown} người khác" : string.Empty;
            return (period, decided,
                $"Còn {pending.Count} hồ sơ chưa ghi quyết định: {names}{more}. Ghi đủ quyết định rồi lập lại.");
        }
        return (period, decided, null);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportDecisionDocxAsync(Guid periodId, ReportFormat format = ReportFormat.Original)
    {
        var (period, decided, problem) = await DecisionScopeAsync(periodId);
        if (problem != null)
            throw new ArgumentException(problem);

        var org = await _orgSettings.GetAsync();
        // Chỉ Đảng ủy cơ sở ban hành Quyết định nên đầu văn bản luôn là của Đảng bộ.
        var header = await ReportHeaderAsync(null);
        var superior = CollectiveFormText.NameInSentence(org.SuperiorPartyName, org.CompanyName, org.ParentCompanyName);
        var held = await HeldPositionsAsync(decided.Select(r => r.MemberId), PositionDate(period));
        var settings = SettingsOrNull(period);
        var lines = FormOrder(decided, held).Select(r => new MauQdLine(
            r.Member?.FullName,
            PositionAndUnit(r, held.GetValueOrDefault(r.MemberId) ?? new List<MemberPosition>()),
            r.SelfProposedGrade,
            ProposalColumns.Collective(r, ProposalColumns.IsUnitLeaderProposal(r, settings)).Grade,
            r.ReviewedGrade(),
            ProposalColumns.DirectSupervisor(r, ProposalColumns.IsUnitLeaderProposal(r, settings)).Grade,
            r.FinalGrade,
            r.IsMarkedNotRated() ? r.NotRatedReason : null));

        var guideParty = CollectiveFormText.NameInSentence(org.SuperiorPartyName, org.CompanyName, org.ParentCompanyName);
        var data = MauQdData.From(period, header, superior, await DecisionInfoAsync(period, decided), lines, guideParty);
        var bytes = await RenderWordAsync(MauQdData.TemplateFileName, data);
        return await ToResultAsync(bytes, DocxMimeType, ScopedFileName("Quyet dinh xep loai", org.ShortName, null, period, ".docx"), format);
    }

    /// <summary>Số, ngày quyết định (khi mọi hồ sơ ghi giống nhau) và hội nghị: biên bản được nhiều hồ sơ gắn nhất,
    /// không có thì hội nghị quyết định gần nhất cấp Đảng bộ.</summary>
    private async Task<DecisionDocumentInfo> DecisionInfoAsync(EvaluationPeriod period, IReadOnlyCollection<EvaluationRecord> decided)
    {
        static T? Single<T>(IEnumerable<T?> values) where T : struct
        {
            var distinct = values.Where(v => v.HasValue).Select(v => v!.Value).Distinct().ToList();
            return distinct.Count == 1 ? distinct[0] : null;
        }

        var numbers = decided.Select(r => FormText.OrNull(r.DecisionDocumentNumber?.Trim())).Where(n => n != null).Distinct().ToList();
        var number = numbers.Count == 1 ? numbers[0] : null;
        var date = Single(decided.Select(r => r.DecisionDocumentDate?.Date));

        var meeting = await DecisionMeetingAsync(period.Id, decided.Select(r => r.DecisionMeetingId));
        return new DecisionDocumentInfo(number, date, meeting?.StartedAt, await CommitteeSignerAsync(period, meeting));
    }

    /// <summary>Hội nghị quyết định cấp Đảng bộ: biên bản được nhiều hồ sơ gắn nhất, không có thì hội nghị quyết định gần nhất cấp Đảng bộ.</summary>
    private async Task<EvaluationMeeting?> DecisionMeetingAsync(Guid periodId, IEnumerable<Guid?> recordMeetingIds)
    {
        var meetingId = recordMeetingIds.Where(id => id.HasValue)
            .GroupBy(id => id!.Value)
            .OrderByDescending(g => g.Count())
            .Select(g => (Guid?)g.Key)
            .FirstOrDefault();
        var meetings = _db.EvaluationMeetings.AsNoTracking();
        return meetingId.HasValue
            ? await meetings.FirstOrDefaultAsync(m => m.Id == meetingId.Value)
            : await meetings
                .Where(m => m.PeriodId == periodId && m.Stage == WorkflowStep.B4_DECISION && (m.PartyCellId == null || m.PartyCell!.ParentId == null))
                .OrderByDescending(m => m.StartedAt)
                .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Người ký thay mặt Đảng ủy cơ sở (Quyết định, Mẫu 16 cấp Đảng bộ, ô duyệt Mẫu 10): chủ trì hội nghị quyết định,
    /// chưa có thì Bí thư theo chức vụ của tổ chức gốc.
    /// </summary>
    private async Task<string?> CommitteeSignerAsync(EvaluationPeriod period, EvaluationMeeting? meeting) =>
        FormText.OrNull(meeting?.ChairName?.Trim()) ?? await PartySecretaryNameAsync(period, null);

    /// <summary>Người ký Mẫu 16 của tổ chức: cấp Đảng bộ cơ sở cùng người ký Quyết định, tổ chức trực thuộc là Bí thư theo chức vụ.</summary>
    private async Task<(string? Name, string? SignTitle)> PartySignerAsync(EvaluationPeriod period, Guid? partyCellId)
    {
        if (!partyCellId.HasValue || partyCellId == await RootPartyCellIdAsync())
        {
            var meetingIds = await _db.EvaluationRecords.AsNoTracking()
                .Where(r => r.PeriodId == period.Id && r.ApprovalAuthority == ApprovalAuthority.CoSo)
                .Select(r => r.DecisionMeetingId)
                .ToListAsync();
            if (FormText.OrNull((await DecisionMeetingAsync(period.Id, meetingIds))?.ChairName?.Trim()) is { } chair)
                return (chair, null);
            partyCellId = null;
        }
        var signer = await PartySecretaryAsync(period, partyCellId);
        return (signer?.FullName, signer?.SignTitle);
    }

    private Task<Guid?> RootPartyCellIdAsync() =>
        _db.PartyCells.AsNoTracking().Where(c => c.ParentId == null).Select(c => (Guid?)c.Id).FirstOrDefaultAsync();

    #endregion

    #region Mẫu 16 — số liệu tổng hợp

    /// <summary>Số liệu Mẫu 16 theo mã chức danh của một cấp quyết định, kèm trần Xuất sắc để cảnh báo khi xem trước.</summary>
    private static List<Form16SummaryRowDto> Summarize(IEnumerable<EvaluationRecord> records, IReadOnlyDictionary<Guid, string?> statCodes,
        IReadOnlyCollection<ExcellentQuotaGroup> quotaGroups)
    {
        var list = records.ToList();
        var rows = list
            .GroupBy(r => statCodes.GetValueOrDefault(r.MemberId))
            .OrderBy(g => PositionRules.StatCodeOrder(g.Key) ?? int.MaxValue)
            .Select(g => ToSummaryRow(g.Key, g.Key == null
                ? Hd03FormCatalog.NoStatCodeSubject
                : Hd03FormCatalog.StatCodeSubjects.GetValueOrDefault(g.Key) ?? g.Key, g.ToList(),
                quotaGroups.FirstOrDefault(q => PositionRules.StatCodeOrder(q.StatCode) == PositionRules.StatCodeOrder(g.Key))))
            .ToList();
        rows.Add(ToSummaryRow(null, "Tổng cộng", list, null));
        return rows;
    }

    private static Form16SummaryRowDto ToSummaryRow(string? code, string subject, IReadOnlyCollection<EvaluationRecord> group, ExcellentQuotaGroup? quota)
    {
        var c = CountGrades(group);
        return new Form16SummaryRowDto
        {
            StatCode = code,
            Subject = subject,
            Total = c.Total,
            Excellent = c.Excellent,
            Good = c.Good,
            Satisfactory = c.Satisfactory,
            Unsatisfactory = c.Unsatisfactory,
            NotRated = c.NotRated,
            ExcellentPercent = c.ExcellentPercent,
            MaxExcellentAllowed = quota?.MaxExcellent,
            IsExceedingQuota = quota?.IsExceeding ?? false
        };
    }

    private static Form16DraftContentDto ReadDraft(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Form16DraftContentDto();
        try
        {
            return JsonSerializer.Deserialize<Form16DraftContentDto>(json, DraftJson) ?? new Form16DraftContentDto();
        }
        catch (JsonException)
        {
            return new Form16DraftContentDto();
        }
    }

    /// <summary>Cắt khoảng trắng, chuỗi rỗng → null; kiểm tra độ dài từng mục.</summary>
    private static Form16DraftContentDto CleanDraft(Form16DraftContentDto c)
    {
        static string? Clean(string? value, int max, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var text = value.Trim();
            if (text.Length > max)
                throw new ArgumentException($"Mục \"{name}\" dài {text.Length} ký tự, vượt giới hạn {max} ký tự. Hãy rút gọn.");
            return text;
        }

        return new Form16DraftContentDto
        {
            DocumentNumber = Clean(c.DocumentNumber, 100, "Số văn bản"),
            Recipient = Clean(c.Recipient, 300, "Nơi gửi"),
            WorkingRules = Clean(c.WorkingRules, 500, "Quy chế làm việc"),
            MeetingDate = Clean(c.MeetingDate, 100, "Ngày tổ chức hội nghị"),
            Organizer = Clean(c.Organizer, 300, "Tổ chức Đảng tổ chức hội nghị"),
            Proposer = Clean(c.Proposer, 300, "Đề xuất của"),
            Proposal1 = Clean(c.Proposal1, 10000, "Đề xuất III.1"),
            Proposal2 = Clean(c.Proposal2, 10000, "Đề xuất III.2"),
            Proposal3 = Clean(c.Proposal3, 10000, "Đề xuất III.3"),
            SignerName = Clean(c.SignerName, 200, "Người ký")
        };
    }

    #endregion

    #region Số liệu dùng chung

    /// <summary>Số lượng theo 5 mức và tỷ lệ % xuất sắc trong số tốt trở lên.</summary>
    private sealed record GradeCounts(int Total, int Excellent, int Good, int Satisfactory, int Unsatisfactory, int NotRated)
    {
        public double? ExcellentPercent => Excellent + Good > 0 ? Math.Round((double)Excellent / (Excellent + Good) * 100, 1) : null;
    }

    private static GradeCounts CountGrades(IReadOnlyCollection<EvaluationRecord> group)
    {
        var grades = group.Select(ReportGrade).ToList();
        return new GradeCounts(
            grades.Count,
            grades.Count(g => g == EvaluationGrade.HoanThanhXuatSac),
            grades.Count(g => g == EvaluationGrade.HoanThanhTot),
            grades.Count(g => g == EvaluationGrade.HoanThanh),
            grades.Count(g => g == EvaluationGrade.KhongHoanThanh),
            grades.Count(g => g == EvaluationGrade.ChuaXepLoai));
    }

    /// <summary>Mức cho báo cáo: mức quyết định (kể cả "Chưa xếp loại"); chưa quyết định thì mức đề xuất gần nhất,
    /// không tính mức tự đề xuất.</summary>
    private static EvaluationGrade ReportGrade(EvaluationRecord record)
    {
        if (record.DecisionRecordedAt != null)
            return record.FinalGrade;
        var ordered = record.CalibratedSupersedesDirector()
            ? new[] { record.FinalGrade, record.ReviewedGrade(), record.DirectorProposedGrade, record.CollectiveProposedGrade }
            : new[] { record.FinalGrade, record.DirectorProposedGrade, record.ReviewedGrade(), record.CollectiveProposedGrade };
        foreach (var grade in ordered)
        {
            if (grade != EvaluationGrade.ChuaXepLoai)
                return grade;
        }
        return EvaluationGrade.ChuaXepLoai;
    }

    /// <summary>Thời điểm xét chức vụ: cuối kỳ nếu kỳ đã kết thúc, ngược lại hiện tại.</summary>
    private static DateTime PositionDate(EvaluationPeriod? period) => ExcellentQuotaCalculator.PositionDate(period, DateTime.UtcNow);

    /// <summary>Trần Hoàn thành xuất sắc theo nhóm chức danh trong từng cấp quyết định; chức vụ tại thời điểm xét của kỳ.</summary>
    private async Task<List<ExcellentQuotaGroup>> QuotaGroupsAsync(EvaluationPeriod? period, IReadOnlyCollection<EvaluationRecord> records)
    {
        var held = await HeldPositionsAsync(records.Select(r => r.MemberId), PositionDate(period));
        return ExcellentQuotaCalculator.Compute(
            records.Select(r => ExcellentQuotaCalculator.EntryFor(r,
                held.TryGetValue(r.MemberId, out var positions) ? positions.Select(PositionRules.Held).ToList() : null)),
            QuotaRule(period).EffectiveRatio);
    }

    /// <summary>Chữ cảnh báo vượt trần của một mã chức danh (gộp các cấp quyết định); null nếu không vượt.</summary>
    private static string? QuotaWarning(IEnumerable<ExcellentQuotaGroup> groups)
    {
        var list = groups.ToList();
        return list.Any(g => g.IsExceeding)
            ? $"Vượt trần Xuất sắc (tối đa {list.Sum(g => g.MaxExcellent).ToString(CultureInfo.InvariantCulture)})"
            : null;
    }

    /// <summary>Chức vụ đang hiệu lực của các cán bộ, kèm tổ chức Đảng / đơn vị để in chức danh đầy đủ.</summary>
    private Task<Dictionary<Guid, List<MemberPosition>>> HeldPositionsAsync(IEnumerable<Guid> memberIds, DateTime at) =>
        FormPositions.HeldAsync(_db, memberIds, at);

    /// <summary>Mã chức danh thống kê của từng cán bộ (mã nhỏ nhất trong các chức vụ đang hiệu lực).</summary>
    private async Task<Dictionary<Guid, string?>> PersonStatCodesAsync(IEnumerable<Guid> memberIds, DateTime at)
        => (await HeldPositionsAsync(memberIds, at)).ToDictionary(
            kv => kv.Key,
            kv => PositionRules.PersonStatCode(kv.Value.Select(PositionRules.Held)));

    /// <summary>Tên các chức vụ Đảng đang giữ của từng cán bộ (ngăn cách bằng dấu phẩy).</summary>
    private async Task<Dictionary<Guid, string>> PartyPositionNamesAsync(IEnumerable<Guid> memberIds, DateTime at)
        => (await HeldPositionsAsync(memberIds, at)).ToDictionary(
            kv => kv.Key,
            kv => string.Join(", ", kv.Value.Where(p => p.Position!.Side == PositionSide.Party).Select(PositionRules.DisplayName)));

    /// <summary>Id tổ chức Đảng được chọn và mọi tổ chức con cháu (cây); null = toàn Đảng bộ.</summary>
    private async Task<HashSet<Guid>?> SubtreeCellIdsAsync(PartyCell? cell)
    {
        if (cell == null)
            return null;
        var nodes = await _db.PartyCells.AsNoTracking().Select(c => new { c.Id, c.Path }).ToListAsync();
        var ids = OrgTree.SelfAndDescendants(nodes.Select(n => (n.Id, n.Path)), cell.Id).ToHashSet();
        ids.Add(cell.Id);
        return ids;
    }

    /// <summary>Toàn Đảng bộ, hoặc tổ chức gốc trùng tên Đảng bộ trong cài đặt: cấp trên là Đảng bộ cấp trên chứ không phải chính nó.</summary>
    private static bool IsPartyCommittee(PartyCell? cell, OrganizationSettingsDto org) =>
        cell == null || (!cell.ParentId.HasValue
            && string.Equals(cell.Name?.Trim(), org.PartyCommitteeName?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Tiêu đề trái theo phạm vi: dòng trên là tổ chức cha, không có thì tên Đảng bộ (lấy từ cài đặt đơn vị).</summary>
    private async Task<PartyHeader> ReportHeaderAsync(PartyCell? cell)
    {
        var org = await _orgSettings.GetAsync();
        if (IsPartyCommittee(cell, org))
            return PartyHeader.Of(org.SuperiorPartyName, org.PartyCommitteeName, CollectiveFormText.PartyCommitteeInSentence(org));
        var parentName = cell!.ParentId.HasValue
            ? await _db.PartyCells.AsNoTracking().Where(c => c.Id == cell.ParentId.Value).Select(c => c.Name).FirstOrDefaultAsync()
            : null;
        return PartyHeader.Of(parentName ?? org.PartyCommitteeName, cell.Name);
    }

    /// <summary>Phạm vi dữ liệu báo cáo (mặc định kỳ đang hoạt động; tổ chức null = toàn Đảng bộ); quyền đã kiểm tra ở controller.</summary>
    private async Task<(EvaluationPeriod? Period, List<EvaluationRecord> Records, PartyCell? Cell)> LoadExcelScopeAsync(Guid? periodId, Guid? partyCellId)
    {
        EvaluationPeriod? period;
        if (periodId.HasValue && periodId.Value != Guid.Empty)
        {
            period = await _evalRepo.GetPeriodByIdAsync(periodId.Value)
                ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");
        }
        else
        {
            period = await _evalRepo.GetActivePeriodAsync();
        }

        PartyCell? cell = null;
        if (partyCellId.HasValue && partyCellId.Value != Guid.Empty)
        {
            cell = await _orgRepo.GetPartyCellByIdAsync(partyCellId.Value)
                ?? throw new KeyNotFoundException("Không tìm thấy tổ chức Đảng.");
        }

        var records = period != null
            ? await _evalRepo.GetRecordsByPeriodAsync(period.Id)
            : new List<EvaluationRecord>();
        if (cell != null)
        {
            // Tổ chức Đảng của hồ sơ theo ảnh chụp trên hồ sơ; chỉ hồ sơ cũ chưa có ảnh chụp mới dùng nơi sinh hoạt của cán bộ.
            var cellIds = (await SubtreeCellIdsAsync(cell))!;
            records = records.Where(r => r.PartyCellId is { } recordCell
                ? cellIds.Contains(recordCell)
                : r.Member?.PartyCellId is { } memberCell && cellIds.Contains(memberCell)).ToList();
        }

        return (period, records, cell);
    }

    /// <summary>"III NĂM 2026" (dấu phân cách tùy biểu mẫu); chưa có kỳ → "… NĂM …".</summary>
    private static string QuarterYear(EvaluationPeriod? period, string separator) =>
        period == null ? "…" + separator + "…" : CollectiveFormText.RomanQuarter(period.Quarter) + separator + FormText.Year(period.Year);

    /// <summary>Tiêu đề phạm vi của báo cáo nội bộ: tên kỳ (chữ hoa) và tên tổ chức Đảng nếu xuất theo tổ chức.</summary>
    private static string ExcelTitleSuffix(EvaluationPeriod? period, PartyCell? cell)
    {
        var periodTitle = period != null ? period.Name.ToUpper(Vietnamese) : "CHƯA CÓ KỲ ĐÁNH GIÁ";
        return cell != null ? $"{periodTitle} - {cell.Name.ToUpper(Vietnamese)}" : periodTitle;
    }

    private static string ExcelFileName(string baseName, string? shortName, EvaluationPeriod? period, IOrgUnit? cell) =>
        ScopedFileName(baseName, shortName, cell, period, ".xlsx");

    /// <summary>Tên tệp không dấu "Mau bao cao_Ten viet tat_Ky bao cao", ví dụ "Mau 16_QLBMB_Quy III-2026".</summary>
    private static string Hd03FileName(string formCode, string? shortName, IOrgUnit? cell, EvaluationPeriod? period, string extension)
        => ScopedFileName($"Mau {formCode}", shortName, cell, period, extension);

    /// <summary>Đơn vị / tổ chức Đảng: tên viết tắt rồi mã; không có thì tên viết tắt trong cài đặt đơn vị.</summary>
    private static string ScopedFileName(string prefix, string? shortName, IOrgUnit? cell, EvaluationPeriod? period, string extension)
    {
        var unit = ExportFileName.Unit(cell, shortName);
        return ExportFileName.Build(prefix, unit, null, period == null ? null : (int)period.Quarter, period?.Year, extension);
    }

    /// <summary>Phiếu của một cán bộ: thêm họ tên sau tên viết tắt để các tệp cùng kỳ không trùng nhau; có tên viết tắt của tổ chức Đảng / đơn vị của hồ sơ thì dùng tên đó.</summary>
    private static string PersonalFileName(string formCode, string? shortName, string? fullName, EvaluationRecord record, string extension) =>
        PersonalFileName(formCode, ExportFileName.PersonalUnit(record.PartyCell, record.Department, shortName), fullName, record.Period, extension);

    private static string PersonalFileName(string formCode, string? shortName, string? fullName, EvaluationPeriod? period, string extension) =>
        ExportFileName.Build($"Mau {formCode}", shortName, string.IsNullOrWhiteSpace(fullName) ? "CanBo" : fullName, period == null ? null : (int)period.Quarter, period?.Year, extension);

    /// <summary>Quy tắc trần Xuất sắc theo bộ tiêu chí của kỳ (chưa chọn bộ → mặc định).</summary>
    private static ExcellentQuotaRule QuotaRule(EvaluationPeriod? period) =>
        (EvaluationMapping.SafeCriteria(period)?.Content.Parameters ?? new CriteriaParameters()).ExcellentQuota;

    #endregion

    private const string DocxMimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string XlsxMimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string PdfMimeType = "application/pdf";

    #region Biểu mẫu Word — mỗi mẫu = một template .docx + một lớp dữ liệu trong Documents/Forms

    public async Task<ReportFileResult> ExportMau01DocxAsync(Guid recordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadRecordAsync(recordId);
        var bytes = await RenderWordAsync(Mau01Data.TemplateFileName, await Mau01DataAsync(record));
        return await ToResultAsync(bytes, DocxMimeType, PersonalFileName("01", (await _orgSettings.GetAsync()).ShortName, record.Member?.FullName, record, ".docx"), format);
    }

    public async Task<ReportFileResult> ExportMau02DocxAsync(Guid recordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadRecordAsync(recordId);
        var evidenceNames = await GetEvidenceNamesAsync(record.Tasks);
        var bytes = await RenderWordAsync(Mau02Data.TemplateFileName, Mau02Data.From(record, evidenceNames, await AdminParentAsync(record), await MemberFormTitleAsync(record)));
        return await ToResultAsync(bytes, DocxMimeType, PersonalFileName("02", (await _orgSettings.GetAsync()).ShortName, record.Member?.FullName, record, ".docx"), format);
    }

    private Task<string?> AdminParentAsync(EvaluationRecord record) => OrgHeaderLookup.AdminParentLineAsync(_db, record.Department);

    /// <summary>
    /// Ô "Cấp có thẩm quyền duyệt" Mẫu 10: Đảng ủy cơ sở quyết định → cùng người ký Quyết định;
    /// cấp trên quyết định → tên cơ quan cấp trên (đã ghi nhận, chưa thì Ban Thường vụ Đảng ủy cấp trên theo cài đặt đơn vị).
    /// </summary>
    private async Task<string?> Mau10ApproverAsync(EvaluationRecord record)
    {
        if (Mau01Data.ExternalAuthority(record, WorkflowStep.B4_DECISION) is { } authority)
            return authority;
        if (record.ApprovalAuthority == ApprovalAuthority.CapTren)
        {
            var org = await _orgSettings.GetAsync();
            var committee = CollectiveFormText.CommitteeInSentence(
                CollectiveFormText.NameInSentence(org.SuperiorPartyName, org.CompanyName, org.ParentCompanyName));
            return committee == null ? null : "Ban Thường vụ " + committee;
        }
        return await CommitteeSignerAsync(record.Period, await DecisionMeetingAsync(record.PeriodId, new[] { record.DecisionMeetingId }));
    }

    private async Task<Mau01Data> Mau01DataAsync(EvaluationRecord record)
    {
        // Chức danh in của người quản lý trực tiếp theo chức vụ người đó giữ tại thời điểm xét của kỳ.
        var managerPosition = Mau01Data.DirectManager(record) is { } manager
            ? await FormPositions.PrimaryTitleAsync(_db, manager.Id, PositionDate(record.Period))
            : null;
        return Mau01Data.From(record, await AdminParentAsync(record), managerPosition, await MemberFormTitleAsync(record));
    }

    /// <summary>Chức danh in một ô của chủ hồ sơ (Mẫu 01/02/10).</summary>
    private Task<string?> MemberFormTitleAsync(EvaluationRecord record) =>
        FormPositions.PrimaryTitleAsync(_db, record.MemberId, PositionDate(record.Period));

    private async Task<ExcellenceConditionReport> ConditionsAsync(EvaluationRecord record) =>
        (await new ExcellenceConditionSource(_db).LoadAsync(record)).Report;

    public async Task<ReportFileResult> ExportMau10DocxAsync(Guid recordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadRecordAsync(recordId);
        var bytes = await RenderWordAsync(Mau10Data.TemplateFileName, Mau10Data.From(record, await GetMemberExplanationAsync(record.Id), await ConditionsAsync(record), await Mau10ApproverAsync(record), await MemberFormTitleAsync(record)));
        return await ToResultAsync(bytes, DocxMimeType, PersonalFileName("10", (await _orgSettings.GetAsync()).ShortName, record.Member?.FullName, record, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportPersonalFormExcelAsync(Guid recordId, string formCode)
    {
        var record = await LoadRecordAsync(recordId);
        var org = await _orgSettings.GetAsync();
        var fields = OrganizationSettingsService.ToTemplateFields(org);
        var bytes = formCode switch
        {
            RecordFormCodes.Form01 => PersonalFormWorkbooks.Mau01(await Mau01DataAsync(record), fields),
            RecordFormCodes.Form02 => PersonalFormWorkbooks.Mau02(Mau02Data.From(record, await GetEvidenceNamesAsync(record.Tasks), await AdminParentAsync(record), await MemberFormTitleAsync(record)), fields),
            RecordFormCodes.Form10 => PersonalFormWorkbooks.Mau10(Mau10Data.From(record, await GetMemberExplanationAsync(record.Id), await ConditionsAsync(record), await Mau10ApproverAsync(record), await MemberFormTitleAsync(record)), fields),
            _ => throw new ArgumentException($"Mẫu {formCode} không xuất Excel theo cách này.")
        };
        return new ReportFileResult
        {
            FileBytes = bytes,
            ContentType = XlsxMimeType,
            FileName = PersonalFileName(formCode, org.ShortName, record.Member?.FullName, record, ".xlsx")
        };
    }

    public async Task<ReportFileResult> ExportMau11DocxAsync(Guid periodId, Guid? branchId, ReportFormat format = ReportFormat.Original)
    {
        var (period, records, branch) = await LoadPeriodRecordsAsync(periodId, branchId);
        // Xuất toàn Đảng bộ: dòng tổ chức Đảng lập phiếu là tên Đảng bộ (cài đặt đơn vị).
        var issuer = branch?.Name ?? (await _orgSettings.GetAsync()).PartyCommitteeName;

        var lines = await Mau11LinesAsync(period, records);
        var bytes = await RenderWordAsync(Mau11Data.TemplateFileName, Mau11Data.From(period, lines, issuer));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("11", (await _orgSettings.GetAsync()).ShortName, branch, period, ".docx"), format);
    }

    /// <summary>Thứ tự theo mã chức danh rồi họ tên (như Mẫu 13).</summary>
    private async Task<List<Mau11Line>> Mau11LinesAsync(EvaluationPeriod period, IReadOnlyCollection<EvaluationRecord> records)
    {
        var held = await HeldPositionsAsync(records.Select(r => r.MemberId), PositionDate(period));
        return records
            .Select(r =>
            {
                var positions = held.GetValueOrDefault(r.MemberId) ?? new List<MemberPosition>();
                var code = PositionRules.PersonStatCode(positions.Select(PositionRules.Held));
                return (Line: new Mau11Line(r, PositionAndUnit(r, positions)), Code: code);
            })
            .OrderBy(x => StatCodeOrder(x.Code))
            .ThenBy(x => x.Line.Record.Member?.FullName, StringComparer.Create(new CultureInfo("vi-VN"), true))
            .Select(x => x.Line)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau11MeetingDocxAsync(Guid meetingId, ReportFormat format = ReportFormat.Original)
    {
        var meeting = await _db.EvaluationMeetings.AsNoTracking()
            .Include(m => m.Period)
            .Include(m => m.PartyCell)
            .Include(m => m.Department)
            .Include(m => m.VoteSummaries)
            .FirstOrDefaultAsync(m => m.Id == meetingId)
            ?? throw new KeyNotFoundException("Không tìm thấy biên bản hội nghị.");

        // Biên bản đã có kết quả kiểm phiếu → đúng các cán bộ đó; chưa có → cán bộ của tổ chức hội nghị trong kỳ.
        var voted = meeting.VoteSummaries.Select(v => v.RecordId).ToList();
        var query = _db.EvaluationRecords.AsNoTracking()
            .Include(r => r.Period)
            .Include(r => r.Member).ThenInclude(m => m.Department)
            .Include(r => r.Department)
            .Include(r => r.PartyCell)
            .Where(r => r.PeriodId == meeting.PeriodId);
        if (voted.Count > 0)
            query = query.Where(r => voted.Contains(r.Id));
        else if (meeting.PartyCellId.HasValue)
            query = query.Where(r => r.PartyCellId == meeting.PartyCellId || r.Member.PartyCellId == meeting.PartyCellId);
        else if (meeting.DepartmentId.HasValue)
            query = query.Where(r => r.DepartmentId == meeting.DepartmentId);
        var records = await query.ToListAsync();

        var org = await _orgSettings.GetAsync();
        // Tiêu đề trái, cấp ủy mục II như Mẫu 13 của cùng biên bản (tổ chức Đảng, không phải đơn vị chính quyền).
        var (header, _, archive, unitForFile) = await MeetingUnitAsync(meeting, org);
        var lines = await Mau11LinesAsync(meeting.Period, records);
        var data = TemplateDataBinder.Bind(Mau11Data.From(meeting.Period, lines, header.Organization, archive, meeting.StartedAt));
        if (header.Parent != null)
            data.Field("ORG_SUPERIOR_PARTY_NAME", header.Parent);
        var bytes = await RenderWordAsync(Mau11Data.TemplateFileName, data);
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("11", org.ShortName, unitForFile, meeting.Period, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau13DocxAsync(Guid meetingId, ReportFormat format = ReportFormat.Original)
    {
        var meeting = await _db.EvaluationMeetings.AsNoTracking()
            .Include(m => m.Period)
            .Include(m => m.PartyCell)
            .Include(m => m.Department)
            .Include(m => m.VoteSummaries).ThenInclude(v => v.Record).ThenInclude(r => r.Member).ThenInclude(u => u!.Department)
            .Include(m => m.VoteSummaries).ThenInclude(v => v.Record).ThenInclude(r => r.Department)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == meetingId)
            ?? throw new KeyNotFoundException("Không tìm thấy biên bản hội nghị.");
        if (meeting.VoteSummaries.Count == 0)
            throw new ArgumentException(
                "Lập Mẫu 13 không thành công: biên bản chưa có kết quả kiểm phiếu của hồ sơ nào. Hãy ghi kết quả kiểm phiếu khi ghi nhận đề xuất (B3a) hoặc quyết định (B4), hoặc nhập khi lập biên bản kiểm phiếu.");

        var org = await _orgSettings.GetAsync();
        var (header, unit, archive, unitForFile) = await MeetingUnitAsync(meeting, org);

        // Thứ tự theo mã chức danh (M1…M26) rồi họ tên.
        var at = PositionDate(meeting.Period);
        var held = await HeldPositionsAsync(meeting.VoteSummaries.Select(v => v.Record.MemberId), at);
        var lines = meeting.VoteSummaries
            .Select(v =>
            {
                var positions = held.GetValueOrDefault(v.Record.MemberId) ?? new List<MemberPosition>();
                var code = PositionRules.PersonStatCode(positions.Select(PositionRules.Held));
                return (Line: new Mau13Line(v, v.Record.Member?.FullName, PositionAndUnit(v.Record, positions), v.Record.ApprovalAuthority), Code: code);
            })
            .OrderBy(x => StatCodeOrder(x.Code))
            .ThenBy(x => x.Line.FullName, StringComparer.Create(new CultureInfo("vi-VN"), true))
            .Select(x => x.Line)
            .ToList();

        var details = CollectiveEvaluationService.DeserializeDetails(meeting.Details);
        var bytes = await RenderWordAsync(Mau13Data.TemplateFileName, Mau13Data.From(meeting, header, unit, archive, details, lines));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("13", org.ShortName, unitForFile, meeting.Period, ".docx"), format);
    }

    /// <summary>Thứ tự in như Mẫu 11/13: mã chức danh rồi họ tên theo tiếng Việt (không theo collation của CSDL).</summary>
    private static List<EvaluationRecord> FormOrder(IEnumerable<EvaluationRecord> records, IReadOnlyDictionary<Guid, List<MemberPosition>> held) =>
        records
            .OrderBy(r => StatCodeOrder(PositionRules.PersonStatCode((held.GetValueOrDefault(r.MemberId) ?? new List<MemberPosition>()).Select(PositionRules.Held))))
            .ThenBy(r => r.Member?.FullName, StringComparer.Create(new CultureInfo("vi-VN"), true))
            .ToList();

    /// <summary>Thứ tự mã chức danh M1…M26 (không có mã → cuối).</summary>
    private static int StatCodeOrder(string? code) =>
        code != null && code.StartsWith('M') && int.TryParse(code[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;

    /// <summary>Tổ chức đứng tên biên bản: hội nghị của tổ chức Đảng → tổ chức đó; cấp Phòng / Công ty → Đảng bộ.</summary>
    private async Task<(PartyHeader Header, string? Unit, string? Archive, IOrgUnit? UnitForFile)> MeetingUnitAsync(
        EvaluationMeeting meeting, OrganizationSettingsDto org)
    {
        if (meeting.PartyCell != null)
            return (await CollectiveHeaderAsync(meeting.PartyCell), meeting.PartyCell.Name, meeting.PartyCell.Name, meeting.PartyCell);
        IOrgUnit? unitForFile = meeting.Department;
        // Tên Đảng bộ trong cài đặt viết HOA (dòng tiêu đề) — giữa câu dùng dạng thường.
        var partyName = CollectiveFormText.PartyCommitteeInSentence(org);
        return (PartyHeader.Of(org.SuperiorPartyName, org.PartyCommitteeName, partyName), meeting.Department?.Name ?? partyName,
            partyName, unitForFile);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau03DocxAsync(Guid crosscheckId, ReportFormat format = ReportFormat.Original)
    {
        // GetAsync kiểm quyền xem phiếu; chức vụ và đơn vị công tác lấy từ hồ sơ được đối soát.
        var crosscheck = await _crosschecks.GetAsync(crosscheckId);
        var record = await LoadRecordAsync(crosscheck.RecordId);
        var held = await HeldPositionsAsync(new[] { record.MemberId }, PositionDate(record.Period));
        var positionDept = PositionAndUnit(record, held.GetValueOrDefault(record.MemberId) ?? new List<MemberPosition>());
        // Ô ký lãnh đạo ghi rõ họ tên và chức danh in của người xác nhận.
        var leaderTitle = crosscheck.ConfirmedById is { } leaderId
            ? await FormPositions.PrimaryTitleAsync(_db, leaderId, PositionDate(record.Period))
            : null;
        var bytes = await RenderWordAsync(Mau03Data.TemplateFileName, Mau03Data.From(crosscheck, positionDept, record.Tasks, leaderTitle));
        return await ToResultAsync(bytes, DocxMimeType, PersonalFileName("03", (await _orgSettings.GetAsync()).ShortName, crosscheck.MemberFullName, record, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau19DocxAsync(Guid controlCheckId, ReportFormat format = ReportFormat.Original)
    {
        var check = await _controlChecks.GetAsync(controlCheckId);
        var period = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == check.PeriodId);
        var org = await _orgSettings.GetAsync();
        var (unitName, cell) = await CheckUnitAsync(check.DepartmentId, check.PartyCellId);
        var bytes = await RenderWordAsync(Mau19Data.TemplateFileName,
            Mau19Data.From(check, unitName ?? FormText.OrNull(org.CompanyName), period?.StartDate, period?.EndDate));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("19", org.ShortName, cell, period, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau20DocxAsync(Guid calibrationSessionId, ReportFormat format = ReportFormat.Original)
    {
        var session = await _calibrations.GetAsync(calibrationSessionId);
        var period = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == session.PeriodId);
        var org = await _orgSettings.GetAsync();
        var cell = session.PartyCellId is { } cellId ? await _db.PartyCells.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cellId) : null;
        var bytes = await RenderWordAsync(Mau20Data.TemplateFileName, Mau20Data.From(session));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("20", org.ShortName, cell, period, ".docx"), format);
    }

    /// <summary>Tên đơn vị của phiếu: tổ chức Đảng, không có thì đơn vị chính quyền.</summary>
    private async Task<(string? Name, IOrgUnit? Cell)> CheckUnitAsync(Guid? departmentId, Guid? partyCellId)
    {
        if (partyCellId is { } cellId)
        {
            var cell = await _db.PartyCells.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cellId);
            if (cell != null)
                return (cell.Name, cell);
        }
        if (departmentId is { } id)
        {
            var department = await _db.AdministrativeDepartments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
            return (department?.Name, department);
        }
        return (null, null);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau06DocxAsync(Guid collectiveRecordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadCollectiveAsync(collectiveRecordId, CollectiveEvaluationForm.M06);
        var header = await CollectiveHeaderAsync(record.PartyCell);
        var sections = CollectiveEvaluationService.DeserializeSections(record.Sections);
        var org = await _orgSettings.GetAsync();
        var head = await DepartmentHeadAsync(record.Period, record.DepartmentId ?? await CellDepartmentIdAsync(record.PartyCellId));
        var secretary = await CollectiveSecretaryAsync(record);
        var bytes = await RenderWordAsync(Mau06Data.TemplateFileName, Mau06Data.From(record, header, sections,
            secretary?.FullName, head.Signer?.FullName, head.Title, secretary?.SignTitle, head.Signer?.SignTitle));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("06", org.ShortName, record.PartyCell, record.Period, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau07DocxAsync(Guid collectiveRecordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadCollectiveAsync(collectiveRecordId, CollectiveEvaluationForm.M07);
        var header = await CollectiveHeaderAsync(record.PartyCell);
        var sections = CollectiveEvaluationService.DeserializeSections(record.Sections);
        var org = await _orgSettings.GetAsync();
        var bytes = await RenderWordAsync(Mau07Data.TemplateFileName, Mau07Data.From(record, header, sections, (await CollectiveSecretaryAsync(record))?.FullName));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("07", org.ShortName, record.PartyCell, record.Period, ".docx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau08DocxAsync(Guid collectiveRecordId, ReportFormat format = ReportFormat.Original)
    {
        var record = await LoadCollectiveAsync(collectiveRecordId, CollectiveEvaluationForm.M08);
        var header = await CollectiveHeaderAsync(record.PartyCell);
        var org = await _orgSettings.GetAsync();
        var bytes = await RenderWordAsync(Mau08Data.TemplateFileName, Mau08Data.From(record, header, (await CollectiveSecretaryAsync(record))?.FullName));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("08", org.ShortName, record.PartyCell, record.Period, ".docx"), format);
    }

    /// <summary>Tiêu đề cột Mẫu 08 giữ nguyên văn biểu mẫu gốc.</summary>
    private static readonly string[] Form08Columns =
    {
        "TT", "Nội dung công việc", "Kế hoạch hoặc sự chỉ đạo, yêu cầu của lãnh đạo Tổng công ty",
        "Kết quả thực hiện trong kỳ đánh giá (đối chiếu với kế hoạch hoặc sự chỉ đạo, yêu cầu của lãnh đạo TCT để phân tích, đánh giá)",
        "Tồn tại, hạn chế hoặc thành tích đã được ghi nhận, biểu dương", "Ghi chú"
    };

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportForm08ExcelAsync(Guid collectiveRecordId, ReportFormat format = ReportFormat.Original)
    {
        // Mẫu 08 bản Excel cùng dữ liệu bản Word.
        var record = await LoadCollectiveAsync(collectiveRecordId, CollectiveEvaluationForm.M08);
        var header = await CollectiveHeaderAsync(record.PartyCell);
        var org = await _orgSettings.GetAsync();
        var data = Mau08Data.From(record, header, (await CollectiveSecretaryAsync(record))?.FullName);
        var last = Form08Columns.Length;

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Mẫu 08");
        // Ngày tiêu đề như bản Word (lần cập nhật hồ sơ), không phải ngày xuất.
        WriteFormHeader(ws, last, "Mẫu số 08", header, org.Location, leftColumns: 2, data.DateLine);
        TitleRow(ws, 5, last, $"BÁO CÁO TỔNG HỢP KẾT QUẢ THỰC HIỆN CÁC NHIỆM VỤ CỦA CƠ QUAN, ĐƠN VỊ QUÝ {QuarterYear(record.Period, "/NĂM ")}", bold: true);
        TitleRow(ws, 6, last, "-----", bold: false);

        const int head = 8, numbers = 9;
        for (var c = 1; c <= last; c++)
        {
            ws.Cell(head, c).Value = Form08Columns[c - 1];
            ws.Cell(numbers, c).Value = c;
        }
        StyleHeader(ws.Range(head, 1, numbers, last));

        var row = numbers + 1;
        foreach (var item in data.Rows)
        {
            // Cột 2: tên nhóm + các dòng "- nhiệm vụ"; nhóm 1–7 chưa nhập giữ dòng mẫu.
            var category = Hd03FormCatalog.Form08Categories.First(x => x.Code == item.Order);
            var tasks = item.Tasks ?? (category.HasTaskLines ? "\n- Nhiệm vụ 1: …\n- …" : string.Empty);
            var values = new object?[] { int.Parse(item.Order!, CultureInfo.InvariantCulture), item.Title + tasks, item.Plan, item.Result, item.Issues, item.Notes };
            for (var c = 1; c <= last; c++)
            {
                var cell = ws.Cell(row, c);
                switch (values[c - 1])
                {
                    case int n: cell.Value = n; break;
                    case string s: cell.Value = s; break;
                }
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Alignment.WrapText = true;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            }
            ws.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            row++;
        }

        row++;
        ws.Cell(row, 2).Value = "Ghi chú:\n- Các nội dung nêu trên được phân tích, đánh giá trên các khía cạnh sau: (1) Việc xây dựng, thực hiện kế hoạch, chương trình công tác; (2) Việc lãnh đạo, chỉ đạo, phân công, phối hợp thực hiện công việc; (3) Việc đánh giá, xếp loại kết quả thực hiện công việc; (4) Việc khen thưởng, động viên hoặc phê bình, nhắc nhở, kỷ luật tập thể, cá nhân có liên quan.\n- Đồng chí Bí thư - Trưởng các cơ quan/đơn vị trực tiếp chỉ đạo lập, rà soát, ký báo cáo (không ủy quyền cho cấp Phó).";
        ws.Range(row, 2, row, last).Merge().Style.Alignment.SetWrapText(true).Alignment.SetVertical(XLAlignmentVerticalValues.Top).Font.SetItalic(true);
        ws.Row(row).Height = 90;
        row += 2;
        SignatureRow(ws, row, last, "NGƯỜI LẬP", "(ký, ghi rõ họ tên)", CollectiveFormText.SignOnBehalf(header.Organization) ?? "T/M ĐẢNG ỦY (CHI BỘ)", "(ký, ghi rõ họ tên và đóng dấu)");
        if (data.SecretaryName != null)
        {
            // Họ tên dưới khối ký bên phải, chừa bốn dòng để ký như bản Word.
            var signer = ws.Range(row + 5, 1 + last / 2, row + 5, last).Merge();
            signer.FirstCell().Value = data.SecretaryName;
            signer.Style.Font.SetBold(true).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }

        ws.Column(1).Width = 5;
        ws.Column(2).Width = 45;
        ws.Column(3).Width = 28;
        ws.Column(4).Width = 34;
        ws.Column(5).Width = 28;
        ws.Column(6).Width = 14;
        PrintSetup(ws, landscape: true, head, numbers);
        FitRowHeights(ws);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return await ToResultAsync(stream.ToArray(), XlsxMimeType, Hd03FileName("08", org.ShortName, record.PartyCell, record.Period, ".xlsx"), format);
    }

    /// <inheritdoc />
    public async Task<ReportFileResult> ExportMau12DocxAsync(Guid meetingId, ReportFormat format = ReportFormat.Original)
    {
        var meeting = await _db.EvaluationMeetings.AsNoTracking()
            .Include(m => m.Period)
            .Include(m => m.PartyCell)
            .Include(m => m.Department)
            .FirstOrDefaultAsync(m => m.Id == meetingId)
            ?? throw new KeyNotFoundException("Không tìm thấy biên bản hội nghị.");
        if (meeting.FormCode != "M12")
            throw new ArgumentException("Biên bản này là biên bản kiểm phiếu (Mẫu 13). Mẫu 12 chỉ xuất từ biên bản hội nghị (M12).");

        var org = await _orgSettings.GetAsync();
        var (header, unit, archive, unitForFile) = await MeetingUnitAsync(meeting, org);
        var details = CollectiveEvaluationService.DeserializeDetails(meeting.Details);
        var bytes = await RenderWordAsync(Mau12Data.TemplateFileName, Mau12Data.From(meeting, header, unit, archive, details));
        return await ToResultAsync(bytes, DocxMimeType, Hd03FileName("12", org.ShortName, unitForFile, meeting.Period, ".docx"), format);
    }

    /// <summary>Hồ sơ tập thể kèm kỳ, tổ chức, dòng nội dung; biểu mẫu phải đúng loại.</summary>
    private async Task<CollectiveEvaluationRecord> LoadCollectiveAsync(Guid id, CollectiveEvaluationForm form)
    {
        var record = await _db.CollectiveEvaluationRecords.AsNoTracking()
            .Include(r => r.Period)
            .Include(r => r.PartyCell)
            .Include(r => r.Department)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new KeyNotFoundException("Không tìm thấy hồ sơ tập thể.");
        if (record.Form != form)
            throw new ArgumentException($"Hồ sơ tập thể này lập theo Mẫu {(int)record.Form:00}, không xuất theo Mẫu {(int)form:00}.");
        return record;
    }

    /// <summary>Tiêu đề trái của văn bản tập thể/biên bản: tổ chức Đảng của hồ sơ (không gắn → Đảng bộ).</summary>
    private Task<PartyHeader> CollectiveHeaderAsync(PartyCell? cell) => ReportHeaderAsync(cell);

    /// <summary>Điền template (phiên bản đang kích hoạt hoặc file gốc) kèm tag thông tin đơn vị.</summary>
    private async Task<byte[]> RenderWordAsync(string templateFileName, object formData)
    {
        var template = await _templates.LoadAsync(templateFileName);
        var org = OrganizationSettingsService.ToTemplateFields(await _orgSettings.GetAsync());
        var data = (formData as TemplateData ?? TemplateDataBinder.Bind(formData)).WithShared(TemplateDataBinder.Bind(org));
        return DocxTemplateEngine.Render(template, data).Content;
    }

    /// <summary>Trả tệp ở định dạng gốc, hoặc chuyển sang PDF phía máy chủ khi <paramref name="format"/> là PDF.</summary>
    private async Task<ReportFileResult> ToResultAsync(byte[] bytes, string contentType, string fileName, ReportFormat format)
    {
        if (format != ReportFormat.Pdf)
            return new ReportFileResult { FileBytes = bytes, ContentType = contentType, FileName = fileName };

        var pdf = await _pdfConverter.ConvertToPdfAsync(bytes, Path.GetExtension(fileName));
        return new ReportFileResult
        {
            FileBytes = pdf,
            ContentType = PdfMimeType,
            FileName = Path.ChangeExtension(fileName, ".pdf")
        };
    }

    private static string SafeName(string? name, string fallback)
    {
        var ascii = ExportFileName.Ascii(name).Replace(' ', '_');
        return ascii.Length == 0 ? fallback : ascii;
    }

    private async Task<EvaluationRecord> LoadRecordAsync(Guid recordId)
    {
        return await _db.EvaluationRecords
            .AsNoTracking()
            .Include(r => r.Period)
            .Include(r => r.Member)
            .Include(r => r.Department)
            .Include(r => r.PartyCell)
            .Include(r => r.Tasks)
            .Include(r => r.ExternalResults)
            .FirstOrDefaultAsync(r => r.Id == recordId)
            ?? throw new KeyNotFoundException("Không tìm thấy hồ sơ đánh giá.");
    }

    private async Task<(EvaluationPeriod Period, List<EvaluationRecord> Records, PartyCell? Branch)> LoadPeriodRecordsAsync(Guid periodId, Guid? branchId)
    {
        var period = await _db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId)
            ?? throw new KeyNotFoundException("Không tìm thấy kỳ đánh giá.");

        var query = _db.EvaluationRecords
            .AsNoTracking()
            .Include(r => r.Period)
            .Include(r => r.Member).ThenInclude(m => m.Department)
            .Include(r => r.Department)
            .Include(r => r.PartyCell)
            .Where(r => r.PeriodId == periodId);

        PartyCell? branch = null;
        if (branchId.HasValue && branchId.Value != Guid.Empty)
            branch = await _db.PartyCells.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId.Value)
                ?? throw new KeyNotFoundException("Không tìm thấy tổ chức Đảng.");

        var records = await query.ToListAsync();
        if (branch != null)
        {
            // Phạm vi tổ chức Đảng bao trùm mọi tổ chức con, như các báo cáo Excel.
            var cellIds = (await SubtreeCellIdsAsync(branch))!;
            records = records.Where(r => r.PartyCellId is { } recordCell
                ? cellIds.Contains(recordCell)
                : r.Member?.PartyCellId is { } memberCell && cellIds.Contains(memberCell)).ToList();
        }

        return (period, records, branch);
    }

    /// <summary>Giải trình mới nhất của chủ hồ sơ (Mẫu 10); bản sau thay bản trước.</summary>
    private Task<string?> GetMemberExplanationAsync(Guid recordId) =>
        _db.Set<RecordOpinion>().AsNoTracking()
            .Where(o => o.RecordId == recordId && o.Kind == RecordOpinionKind.MemberExplanation)
            .OrderByDescending(o => o.RecordedAt)
            .Select(o => (string?)o.Content)
            .FirstOrDefaultAsync();

    /// <summary>Tên tệp minh chứng (phiên bản hiện hành) của từng nhiệm vụ.</summary>
    private async Task<Dictionary<Guid, string>> GetEvidenceNamesAsync(IEnumerable<EvaluationTask> tasks)
    {
        var linked = tasks.Where(t => t.AttachmentId.HasValue).ToList();
        var result = new Dictionary<Guid, string>();
        if (linked.Count == 0)
            return result;

        var versionIds = linked.Select(t => t.AttachmentId!.Value).Distinct().ToList();
        var versions = await _db.TaskAttachments.AsNoTracking()
            .Where(a => versionIds.Contains(a.Id))
            .Select(a => new { a.Id, GroupId = a.FileGroupId ?? a.Id })
            .ToListAsync();
        var groupIds = versions.Select(v => v.GroupId).Distinct().ToList();
        var currents = await _db.TaskAttachments.AsNoTracking()
            .Where(a => !a.IsSuperseded && (groupIds.Contains(a.Id) || (a.FileGroupId.HasValue && groupIds.Contains(a.FileGroupId.Value))))
            .Select(a => new { GroupId = a.FileGroupId ?? a.Id, a.OriginalFileName })
            .ToListAsync();

        foreach (var task in linked)
        {
            var version = versions.FirstOrDefault(v => v.Id == task.AttachmentId);
            var current = version == null ? null : currents.FirstOrDefault(c => c.GroupId == version.GroupId);
            if (current != null && !string.IsNullOrWhiteSpace(current.OriginalFileName))
                result[task.Id] = current.OriginalFileName;
        }
        return result;
    }

    #endregion
}
