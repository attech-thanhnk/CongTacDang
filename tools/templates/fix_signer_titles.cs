#:package DocumentFormat.OpenXml@3.5.1
// Chức danh ô ký theo người ký: Mẫu 06 "THỦ TRƯỞNG ĐƠN VỊ" thành HEAD_SIGN_TITLE, "BÍ THƯ" thành SECRETARY_TITLE;
// Mẫu 16 "BÍ THƯ" thành SIGNER_TITLE. Không điền thì giữ chữ của mẫu gốc (cấp trưởng ký).
// Cách chạy: dotnet run tools/templates/fix_signer_titles.cs -- <thư mục Templates/Word>. Chạy lại an toàn (đã sửa thì bỏ qua).
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

var dir = args[0];
var nextId = 941000;

Edit("Mau_06_BaoCaoKetQuaTapThe.docx", body =>
{
    WrapLine(body, "T/M TẬP THỂ LÃNH ĐẠO ĐƠN VỊ", "THỦ TRƯỞNG ĐƠN VỊ", "HEAD_SIGN_TITLE");
    WrapLine(body, "T/M ĐẢNG ỦY / CHI BỘ", "BÍ THƯ", "SECRETARY_TITLE");
}, "HEAD_SIGN_TITLE");

Edit("Mau_16_BaoCaoKetQuaDanhGia.docx", body => WrapLine(body, "T/M ĐẢNG ỦY (CHI BỘ)", "BÍ THƯ", "SIGNER_TITLE"), "SIGNER_TITLE");

void Edit(string file, Action<Body> change, string marker)
{
    using var doc = WordprocessingDocument.Open(Path.Combine(dir, file), true);
    var body = doc.MainDocumentPart!.Document!.Body!;
    if (body.Descendants<SdtElement>().Any(s => s.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value == marker))
    {
        Console.WriteLine(file + ": đã sửa — bỏ qua.");
        return;
    }
    change(body);
    doc.MainDocumentPart.Document.Save();
    Console.WriteLine(file + ": đã sửa.");
}

// Dòng chức danh trong ô ký là một run "ngắt dòng + chữ": tách ngắt dòng ra run riêng (máy điền chỉ giữ chữ), bọc phần chữ trong control có Tag.
void WrapLine(Body body, string paragraphText, string target, string tag)
{
    // Chức danh cùng đoạn với dòng "T/M …" (Mẫu 06) hoặc ở đoạn ngay sau (Mẫu 16).
    var paragraph = body.Descendants<Paragraph>().Single(p => p.InnerText.Contains(paragraphText, StringComparison.Ordinal));
    var run = new[] { paragraph, paragraph.NextSibling<Paragraph>() }
        .SelectMany(p => p?.Elements<Run>() ?? Enumerable.Empty<Run>())
        .Single(r => r.InnerText == target);
    var properties = run.RunProperties?.CloneNode(true);
    var hasBreak = run.Elements<Break>().Any();

    var textRun = new Run(new Text(target) { Space = SpaceProcessingModeValues.Preserve });
    if (properties != null)
        textRun.PrependChild(properties.CloneNode(true));
    var sdt = new SdtRun(
        new SdtProperties(new SdtAlias { Val = tag }, new Tag { Val = tag }, new SdtId { Val = nextId++ }),
        new SdtContentRun(textRun));

    if (hasBreak)
    {
        var breakRun = new Run(new Break());
        if (properties != null)
            breakRun.PrependChild(properties.CloneNode(true));
        run.InsertBeforeSelf(breakRun);
    }
    run.InsertBeforeSelf(sdt);
    run.Remove();
}
