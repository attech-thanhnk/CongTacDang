using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CongTacDang.Application.DTOs;
using CongTacDang.Domain.Entities;

namespace CongTacDang.Infrastructure.Documents.Forms;

/// <summary>Báo cáo kết quả đánh giá: số liệu mục I/II tính từ kết quả kỳ, phần nhập tay lấy từ bản nháp.</summary>
public sealed class Mau16Data
{
    public const string TemplateFileName = "Mau_16_BaoCaoKetQuaDanhGia.docx";

    [TemplateField("PARTY_PARENT")] public string? PartyParent { get; init; }
    [TemplateField("PARTY_ORG")] public string? PartyOrganization { get; init; }

    /// <summary>Lần lưu bản nháp gần nhất; chưa lưu → giữ dòng chấm.</summary>
    [TemplateField("DATE_LINE")] public string? DateLine { get; init; }

    [TemplateField("DOC_NUMBER")] public string? DocumentNumber { get; init; }

    /// <summary>Chỗ điền liền với chữ trước nên giá trị có khoảng trắng đầu.</summary>
    [TemplateField("QUARTER")] public string? Quarter { get; init; }
    [TemplateField("YEAR")] public string? Year { get; init; }

    [TemplateField("RECIPIENT")] public string? Recipient { get; init; }

    [TemplateField("WORKING_RULES")] public string? WorkingRules { get; init; }

    /// <summary>"Ngày…, ……. đã tổ chức Hội nghị …".</summary>
    [TemplateField("MEETING_DATE")] public string? MeetingDate { get; init; }
    [TemplateField("ORGANIZER")] public string? Organizer { get; init; }

    /// <summary>Mục I: đảng ủy, chi ủy cơ sở quyết định; dòng cuối "Tổng cộng".</summary>
    [TemplateCollection("BASE_ROWS")] public List<Mau16BaseRow> BaseRows { get; init; } = new();

    /// <summary>Mục II: Ban Thường vụ Đảng ủy cấp trên quyết định; dòng cuối "Tổng cộng".</summary>
    [TemplateCollection("SUPERIOR_ROWS")] public List<Mau16SuperiorRow> SuperiorRows { get; init; } = new();

    [TemplateField("PROPOSER")] public string? Proposer { get; init; }
    [TemplateField("PROPOSAL_1")] public string? Proposal1 { get; init; }
    [TemplateField("PROPOSAL_2")] public string? Proposal2 { get; init; }
    [TemplateField("PROPOSAL_3")] public string? Proposal3 { get; init; }
    [TemplateField("SIGNER_NAME")] public string? SignerName { get; init; }

    /// <summary>Chức danh ô ký khi Phó Bí thư ký thay; Bí thư ký hoặc người ký nhập tay → giữ "BÍ THƯ".</summary>
    [TemplateField("SIGNER_TITLE")] public string? SignerTitle { get; init; }

    /// <summary>Đảng ủy cơ sở ở mục III.1 khi chưa nhập đề xuất.</summary>
    [TemplateField("BASE_COMMITTEE")] public string? BaseCommittee { get; init; }

    /// <summary>Khối "Nơi nhận" (<see cref="DefaultReceivers"/>); chưa xác định nơi gửi → giữ chữ mẫu.</summary>
    [TemplateField("RECEIVERS")] public string? Receivers { get; init; }

    /// <summary>"T/M ĐẢNG ỦY" / "T/M CHI BỘ".</summary>
    [TemplateField("SIGN_ON_BEHALF")] public string? SignOnBehalf { get; init; }

    /// <summary>
    /// Trường trống → nơi nhận, đảng ủy cơ sở lấy theo cấp tổ chức (<paramref name="recipient"/>, <paramref name="baseCommittee"/>);
    /// người ký là Bí thư của tổ chức (<paramref name="secretary"/>);
    /// còn lại giữ chữ của biểu mẫu hoặc dòng chấm.
    /// </summary>
    public static Mau16Data From(EvaluationPeriod period, PartyHeader header, Form16DraftDto draft,
        string? recipient = null, string? baseCommittee = null, string? secretary = null, bool baseLevel = false,
        string? secretarySignTitle = null)
    {
        var c = draft.Content;
        string? Numbered(string number, string? text) => FormText.OrNull(text) is { } t ? number + ". " + t.Trim() : null;
        return new Mau16Data
        {
            PartyParent = PartyHeader.Lines(header.Parent),
            PartyOrganization = PartyHeader.Lines(header.Organization),
            DateLine = CollectiveFormText.DateLine(draft.UpdatedAt),
            DocumentNumber = FormText.OrNull(c.DocumentNumber),
            Quarter = " " + CollectiveFormText.RomanQuarter(period.Quarter),
            Year = " " + FormText.Year(period.Year),
            Recipient = FormText.OrNull(c.Recipient) ?? FormText.OrNull(recipient?.Trim()),
            WorkingRules = Mau12Data.WorkingRulesText(c.WorkingRules, header.UnitName, period.Year),
            MeetingDate = CollectiveFormText.Spaced(c.MeetingDate ?? draft.SuggestedMeetingDate),
            // Hội nghị, đề xuất là của cấp ủy ("Đảng ủy …"), không phải "Đảng bộ …".
            Organizer = FormText.OrNull(c.Organizer) ?? CollectiveFormText.CommitteeInSentence(header.UnitName),
            BaseRows = draft.BaseRows.Select((r, i) => new Mau16BaseRow(Cells(r, i, draft.BaseRows.Count))).ToList(),
            SuperiorRows = draft.SuperiorRows.Select((r, i) => new Mau16SuperiorRow(Cells(r, i, draft.SuperiorRows.Count))).ToList(),
            Proposer = FormText.OrNull(c.Proposer) ?? CollectiveFormText.CommitteeInSentence(header.UnitName),
            Proposal1 = Numbered("1", c.Proposal1),
            Proposal2 = Numbered("2", c.Proposal2),
            Proposal3 = Numbered("3", c.Proposal3),
            SignerName = FormText.OrNull(c.SignerName) ?? FormText.OrNull(secretary?.Trim()),
            SignerTitle = FormText.OrNull(c.SignerName) == null && FormText.OrNull(secretary?.Trim()) != null
                ? FormText.OrNull(secretarySignTitle?.Trim()) : null,
            BaseCommittee = FormText.OrNull(baseCommittee?.Trim()),
            Receivers = DefaultReceivers(recipient, header.Organization, baseLevel),
            SignOnBehalf = CollectiveFormText.SignOnBehalf(header.Organization)
        };
    }

    /// <summary>
    /// Nơi nhận mặc định: cấp nhận báo cáo (<paramref name="recipient"/>), cấp ủy viên của tổ chức, lưu;
    /// Đảng bộ cơ sở lưu tại Văn phòng Đảng ủy.
    /// </summary>
    public static string? DefaultReceivers(string? recipient, string? organization, bool baseLevel)
    {
        if (FormText.OrNull(recipient?.Trim()) is not { } to)
            return null;
        var members = organization?.StartsWith("CHI BỘ", System.StringComparison.Ordinal) == true ? "Các Chi ủy viên" : "Các Ủy viên BCH";
        return $"- {to};\n- {members};\n- " + (baseLevel ? "Lưu Văn phòng Đảng ủy." : "Lưu.");
    }

    /// <summary>10 cột của một dòng; dòng cuối "Tổng cộng" không đánh số.</summary>
    private static string?[] Cells(Form16SummaryRowDto row, int index, int count)
    {
        static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
        var isTotal = index == count - 1;
        return new[]
        {
            isTotal ? string.Empty : N(index + 1),
            row.Subject,
            N(row.Total), N(row.Excellent), N(row.Good), N(row.Satisfactory), N(row.Unsatisfactory), N(row.NotRated),
            row.ExcellentPercent.HasValue ? FormText.Number(row.ExcellentPercent.Value, 1) + "%" : string.Empty,
            row.StatCode ?? string.Empty
        };
    }
}

public sealed class Mau16BaseRow
{
    public Mau16BaseRow() { }

    internal Mau16BaseRow(string?[] v)
    {
        (Order, Subject, Total, Excellent, Good, Satisfactory, Unsatisfactory, NotRated, Percent, Note) =
            (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9]);
    }

    [TemplateField("B_STT")] public string? Order { get; init; }
    [TemplateField("B_SUBJECT")] public string? Subject { get; init; }
    [TemplateField("B_TOTAL")] public string? Total { get; init; }
    [TemplateField("B_EXC")] public string? Excellent { get; init; }
    [TemplateField("B_GOOD")] public string? Good { get; init; }
    [TemplateField("B_SAT")] public string? Satisfactory { get; init; }
    [TemplateField("B_UNSAT")] public string? Unsatisfactory { get; init; }
    [TemplateField("B_NONE")] public string? NotRated { get; init; }
    [TemplateField("B_PCT")] public string? Percent { get; init; }
    [TemplateField("B_NOTE")] public string? Note { get; init; }
}

public sealed class Mau16SuperiorRow
{
    public Mau16SuperiorRow() { }

    internal Mau16SuperiorRow(string?[] v)
    {
        (Order, Subject, Total, Excellent, Good, Satisfactory, Unsatisfactory, NotRated, Percent, Note) =
            (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9]);
    }

    [TemplateField("S_STT")] public string? Order { get; init; }
    [TemplateField("S_SUBJECT")] public string? Subject { get; init; }
    [TemplateField("S_TOTAL")] public string? Total { get; init; }
    [TemplateField("S_EXC")] public string? Excellent { get; init; }
    [TemplateField("S_GOOD")] public string? Good { get; init; }
    [TemplateField("S_SAT")] public string? Satisfactory { get; init; }
    [TemplateField("S_UNSAT")] public string? Unsatisfactory { get; init; }
    [TemplateField("S_NONE")] public string? NotRated { get; init; }
    [TemplateField("S_PCT")] public string? Percent { get; init; }
    [TemplateField("S_NOTE")] public string? Note { get; init; }
}
