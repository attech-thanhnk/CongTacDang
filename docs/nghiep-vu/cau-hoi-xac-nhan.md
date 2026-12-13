# Câu hỏi nghiệp vụ cần xác nhận — Hệ thống đánh giá cán bộ Đảng bộ ATTECH

Lập ngày 29/9/2026, rút gọn ngày 13/12/2026. Gửi: Phòng TCCB-LĐ, Văn phòng Đảng ủy (trình Thường trực Đảng ủy khi cần).

Bản đầu có hơn 50 câu, lập khi hệ thống chưa chạy thật. Bản này chỉ giữ:

1. **6 câu cần nghiệp vụ trả lời.** Văn bản không quy định hoặc mâu thuẫn, và câu trả lời ảnh hưởng đến kết quả xếp loại hoặc số liệu báo cáo.
2. **Danh sách rà cấu hình trước khi mở kỳ.** Hệ thống đã có sẵn cấu hình mặc định. Người quản lý tự chỉnh trên giao diện, không cần trả lời bằng văn bản và không cần đội phát triển.
3. **Các câu đã trả lời hoặc đã đóng**, ghi lại để tra cứu.

Bản đầy đủ (căn cứ, phương án khác của từng câu) xem trong lịch sử git của tệp này, bản trước ngày 13/12/2026.
Tệp `Phieu-xac-nhan-nghiep-vu.docx` lập theo bản đầy đủ nên đã cũ.

"tr." là số trang của file PDF Hướng dẫn 03-HD/TVĐU (trang 1 là phiếu chỉ đạo của văn phòng điện tử).

---

## 1. Câu cần nghiệp vụ trả lời

**Cách trả lời.** Ghi ngay dưới mỗi câu: **Đồng ý** (giữ cách hệ thống đang làm) hoặc **Phương án khác: …**, kèm căn cứ (nếu có).

### Câu 1. Quy tắc biểu quyết khi kiểm phiếu (mã cũ D8)
- **Câu hỏi:** Mức đề xuất của tập thể lãnh đạo (Bước 3a) và mức quyết định (Bước 4) được thông qua theo tỷ lệ nào?
- **Căn cứ:** Mục IV.3a, IV.4 và Mẫu 13. Hướng dẫn không quy định tỷ lệ thông qua, cũng không quy định số người tối thiểu phải có mặt.
- **Hệ thống đang làm:**
  - Bước 3a: mức ghi nhận là mức cao nhất mà số phiếu cộng dồn (từ mức cao xuống) vượt quá nửa số người có mặt. Chưa ghi số người có mặt thì tính trên tổng số phiếu. Không mức nào đạt thì không ghi nhận được, phải kiểm lại hoặc biểu quyết lại.
  - Bước 4: không đối chiếu tỷ lệ, chỉ kiểm tra tổng số phiếu không vượt số người có mặt.
- **Phương án khác:** quá nửa tính trên số phiếu hợp lệ; không cộng dồn (mỗi mức phải tự đạt quá nửa); áp dụng cả cho Bước 4.
- **Nếu đổi:** cần sửa phần mềm.

### Câu 2. Sàn thành phần Chất lượng/An toàn (mã cũ E13)
- **Câu hỏi:** Có áp sàn cho thành phần B (Chất lượng/An toàn) không? Cụ thể: B dưới 80% thì cán bộ chỉ được xếp tối đa mức Hoàn thành nhiệm vụ?
- **Căn cứ:** Mục III.3 (tr.11–14) và Phụ lục II (tr.26–28, 35). Điều kiện này chỉ xuất hiện trong ví dụ, không có trong thân văn bản.
- **Hệ thống đang làm:** chưa áp sàn. Các phần khác của cách chấm sản phẩm giữ nguyên: 3–7 sản phẩm, tổng trọng số 70, 4 khung tỷ trọng, thang quy đổi liên tục, mức Xuất sắc cần ít nhất 30% sản phẩm vượt chuẩn.
- **Phương án khác:** áp sàn B và điều kiện an toàn (chặn, hoặc chỉ cảnh báo như các điều kiện xếp loại khác).
- **Nếu đổi:** cần sửa phần mềm.

### Câu 3. Liên kết kết quả tập thể với người đứng đầu (mã cũ E11)
- **Câu hỏi:** Hệ thống có cần tự áp hai quy tắc sau không?
  - Tập thể hoàn thành dưới 70% nhiệm vụ thì người đứng đầu xếp "Không hoàn thành nhiệm vụ".
  - Người đứng đầu không được xếp cao hơn tập thể.
- **Căn cứ:** Mục III.7 (tr.16). Văn bản quy định rõ hai quy tắc này.
- **Hệ thống đang làm:** không tự áp, người thẩm định và người quyết định tự xét. Hồ sơ tập thể chưa liên kết với hồ sơ cá nhân.
- **Phương án khác:** cảnh báo khi mức của người đứng đầu trái quy tắc (giống các điều kiện xếp loại khác, xem mục 3); hoặc chặn không cho lưu.
- **Nếu đổi:** cần sửa phần mềm.

### Câu 4. Chủ tịch, Giám đốc Công ty thống kê vào mã nào? (mã cũ C2)
- **Câu hỏi:** Trên Mẫu 15A, Chủ tịch và Giám đốc ATTECH thống kê vào mã M14 ("Phó Trưởng Ban, Phó Giám đốc") hay mã khác?
- **Căn cứ:** Bảng I.5 dòng 10 ghi "Phó Giám đốc trở lên" (tr.6). Mẫu 15A (tr.73) không có mã riêng cho Chủ tịch, Giám đốc công ty con.
- **Hệ thống đang làm:** Chủ tịch, Giám đốc, Phó Giám đốc đều mã M14, do BTV Đảng ủy Tổng công ty quyết định.
- **Phương án khác:** thống kê theo chức vụ Đảng đứng trước (ví dụ M8 khi kiêm Bí thư Đảng ủy); ghi riêng ngoài bảng.
- **Nếu đổi:** sửa trên giao diện (Danh mục chức vụ).

### Câu 5. Kế toán trưởng ATTECH (mã cũ C3)
- **Câu hỏi:** Kế toán trưởng ATTECH có thuộc diện đánh giá hằng quý không? Nếu có thì mã thống kê và cấp quyết định là gì?
- **Căn cứ:** Mục IV.3c dòng 2 (tr.19) và mã M13 chỉ nói Kế toán trưởng Tổng công ty.
- **Hệ thống đang làm:** chức vụ "Kế toán trưởng" không có mã, không có cấp quyết định riêng. Nếu không kiêm chức vụ khác, người này thuộc diện Đảng ủy cơ sở và không có mã thống kê.
- **Phương án khác:** tương đương Trưởng phòng (M26, Đảng ủy cơ sở quyết định); hoặc M13, BTV Đảng ủy Tổng công ty quyết định.
- **Nếu đổi:** sửa trên giao diện (Danh mục chức vụ).

### Câu 6. Cách chấm tiêu chí chung (mã cũ E2)
- **Câu hỏi:** Mỗi tiêu chí con chấm "Đảm bảo = điểm tối đa / Không đảm bảo = 0", hay cho điểm lẻ theo mức độ?
- **Căn cứ:** Văn bản có hai câu trái nhau. Phiếu tự chấm (tr.54) ghi "chấm tối đa nếu đảm bảo; chấm 0 nếu không đảm bảo". Thân văn bản (tr.10) ghi "không áp dụng cơ học có/không… mỗi khoản giảm từ 1 điểm trở lên phải nêu căn cứ".
- **Hệ thống đang làm:** chấm Đảm bảo/Không đảm bảo; khoản giảm từ 1 điểm phải ghi căn cứ.
- **Phương án khác:** cho điểm lẻ từ 0 tới tối đa, bắt buộc ghi căn cứ khi giảm.
- **Nếu đổi:** sửa trên giao diện (Bộ tiêu chí, chọn được cho từng nhóm; nhân bản, sửa, xuất bản trước khi mở kỳ).

---

## 2. Rà cấu hình trước khi mở kỳ

Không cần trả lời bằng văn bản. Trước khi mở mỗi kỳ, người quản lý kỳ (Phòng TCCB-LĐ) và Văn phòng Đảng ủy xem lại các mục dưới đây trên giao diện và sửa nếu khác thực tế.
Bộ tiêu chí đã xuất bản thì không sửa trực tiếp được: nhân bản, sửa, rồi xuất bản lại. Kỳ đã mở thì không đổi được bộ tiêu chí và các bước, chỉ đổi được thời hạn.

### Vai trò và phân công (trang Vai trò, trang chi tiết tài khoản)

| Mã cũ | Nội dung | Mặc định |
|---|---|---|
| B1 | Bộ vai trò | 11 vai trò: Người được đánh giá, Lãnh đạo đơn vị, Thư ký hội nghị, Phó Giám đốc phụ trách, Chi bộ, Cơ quan thẩm định, Cấp trực tiếp sử dụng, Cấp ủy viên, Cơ quan chuyên môn, Văn phòng Đảng ủy, Quản trị hệ thống |
| B2 | Xác nhận phiếu tự chấm của Chi bộ | Vai trò "Chi bộ", gán theo từng Chi bộ, được xác nhận hoặc trả lại (bắt buộc lý do) |
| B3 | Nhập kết quả kiểm phiếu Bước 3a | Thư ký hội nghị (gán theo Phòng; thư ký tập thể lãnh đạo Công ty gán toàn công ty) |
| B4 | Ghi nhận kết quả do cấp trên thực hiện | Văn phòng Đảng ủy nhập cả ba: thẩm định của Ban Tổ chức, nhận xét của Hội đồng thành viên, quyết định của BTV |
| B5 | Ghi quyết định, công bố, mở lại hồ sơ | Văn phòng Đảng ủy, toàn công ty |
| B6 | Ai xem chi tiết hồ sơ của người khác | Lãnh đạo đơn vị, Thư ký: trong đơn vị; Chi bộ: trong Chi bộ; Cơ quan thẩm định, Cấp trực tiếp sử dụng, Cấp ủy viên, Văn phòng Đảng ủy: toàn công ty |
| H2 | Phạm vi công khai kết quả | Theo phạm vi gán vai trò "Người được đánh giá" |
| H4 | Xử lý kiến nghị | Văn phòng Đảng ủy; người đã làm bước bị kiến nghị không được xử lý |
| H5 | Lập, duyệt Mẫu 17 | Lãnh đạo đơn vị và Cấp trực tiếp sử dụng; người duyệt khác người lập |

### Tổ chức và chức vụ (trang Danh mục tổ chức)

| Mã cũ | Nội dung | Mặc định |
|---|---|---|
| A1 | Chức vụ thuộc diện đánh giá | Lãnh đạo Công ty, Trưởng/Phó phòng và tương đương, Bí thư/Phó Bí thư Chi bộ |
| C1 | Mã thống kê M1–M26 và cấp quyết định | M1–M16 do BTV Đảng ủy Tổng công ty quyết định; M17–M26 do Đảng ủy cơ sở quyết định |
| C4 | Chi ủy viên | Không có mã; chỉ đánh giá khi giữ thêm chức vụ thuộc diện đánh giá |
| C5 | Kiêm nhiệm hai cấp | Có một chức vụ diện cấp trên thì cả hồ sơ đi luồng cấp trên; đặt tay được từng người (bắt buộc lý do) |
| E10 | Người đứng đầu (không tính vào trần Xuất sắc) | Đánh dấu trên danh mục chức vụ |

### Kỳ đánh giá (trang Kỳ đánh giá, thẻ Diện quyết định)

| Mã cũ | Nội dung | Mặc định |
|---|---|---|
| D1 | Bốn diện quyết định | Đảng ủy cơ sở; BTV Đảng ủy Tổng công ty; Bí thư/Phó Bí thư Chi bộ là nhân viên; Phó Giám đốc |
| D3 | Bước 3a phiếu kín | Xuất phiếu Mẫu 11 để bỏ phiếu giấy; thư ký nhập số phiếu từng mức |
| D4 | Diện BTV: Chi bộ xác nhận và tập thể lãnh đạo Công ty bỏ phiếu | Làm trong hệ thống |
| D5 | Hạn từng bước | Tự điền theo kế hoạch quý của Phòng TCCB-LĐ; sửa được cả khi kỳ đã mở |
| D6 | Chặn khi quá hạn | Không chặn; đánh dấu quá hạn, nhắc trước 2 ngày |

### Bộ tiêu chí (trang Bộ tiêu chí)

| Mã cũ | Nội dung | Mặc định |
|---|---|---|
| E1 | Tiêu chí chung | 30 điểm, 3 nhóm 18/4/8, 17 tiêu chí con; ngưỡng mức 90/70/50 |
| E3 | Tiêu chí "Không áp dụng" (K/AD) | Bắt buộc lý do; bỏ khỏi mẫu số rồi quy đổi về thang 30 |
| E5 | Làm tròn | 1 chữ số thập phân, từ 5 làm tròn lên (khớp ví dụ của văn bản: 67,6 và 97,6) |
| E8 | Ngưỡng giải trình | Chênh lệch từ 5 điểm hoặc làm đổi mức |
| C7 | Khung tỷ trọng mặc định | Khung 2 (15/50/15/20%) |
| F1 | Biểu mẫu cá nhân áp dụng | 01, 02, 09A, 09C, 9D, 10 |
| F4 | Mẫu 09C | Không bắt buộc; tối đa 6.000 ký tự |
| H1 | Công khai kết quả | Chỉ công khai mức, không kèm điểm |
| H6 | Mẫu 17 bắt buộc | Mức C, D; nhắc trong 90 ngày sau khi đóng kỳ |

### Thông tin đơn vị (trang Hệ thống → Thông tin đơn vị)

| Mã cũ | Nội dung | Mặc định |
|---|---|---|
| I1, F5 | Tên Đảng bộ, cấp trên, công ty, chủ quản, tên viết tắt, địa danh; số và ngày văn bản hướng dẫn | Theo ATTECH; 03-HD/TVĐU ngày 10/09/2026 |

---

## 3. Đã trả lời hoặc đã đóng

### Nghiệp vụ đã trả lời

| Mã cũ | Nội dung | Kết luận |
|---|---|---|
| A2 | Người "Chưa xếp loại" | 03/11/2026: đánh dấu kèm lý do ngay từ đầu, bỏ qua các bước |
| D7 | Trưởng phòng đề xuất cho Bí thư Chi bộ là nhân viên | 04/11/2026: đề xuất ở bước 3a, không họp bỏ phiếu; bỏ bước 3c |
| — | Thẩm định trả lại thì hồ sơ đi lại từ đâu | 23/10/2026: đi lại từ Chi bộ |
| — | Chủ hồ sơ xem mức, nhận xét các bước sau trước khi công bố | 23/10/2026: được xem |
| E6 | Điều kiện kèm theo của các mức | 03/11/2026: chỉ cảnh báo, người quyết định chọn mức |
| E7 | Trần tỷ lệ Xuất sắc | Đã thống nhất: tính trên số "Hoàn thành tốt", theo nhóm chức danh trong từng cấp quyết định; chỉ cảnh báo |
| E9 | Điều kiện Hoàn thành tốt "từ 20%" | 11/11/2026: văn bản viết nhầm, hiểu là "dưới 20%" |
| E10 | Người đứng đầu và trần 25% | Đã thống nhất: người đứng đầu không tính vào trần; tỷ lệ 20–25% áp cho cả kỳ |
| F2 | Bản Excel Mẫu 01, 02, 09A, 9D, 10 | 03/11/2026: cần |
| F3 | Mẫu 10: chấm thẩm định | 03/11/2026: chọn được chấm theo nhóm hoặc từng tiêu chí con |
| F5a | Người ký "Người quản lý trực tiếp" trên Mẫu 01 | 03/11/2026: người duyệt danh mục |
| G1 | Đếm Mẫu 15A, 15B, 16 khi chưa có quyết định | 03/11/2026: theo mức đề xuất gần nhất |
| I2 | Cá nhân gỡ tệp minh chứng | 15/10/2026: được gỡ (xóa mềm, giữ phiên bản và nhật ký) |

### Giữ cách hệ thống đang làm, không hỏi nữa

Văn bản không quy định, cách đang làm hợp lý, và đổi về sau không ảnh hưởng dữ liệu đã có. Khi nghiệp vụ có yêu cầu khác thì làm thêm.

| Mã cũ | Nội dung | Cách đang làm |
|---|---|---|
| A3 | Chuyển đơn vị, đổi chức vụ trong quý | Giữ theo lúc đưa vào kỳ; người quản lý kỳ sửa được (bắt buộc lý do) |
| B7 | Xung đột lợi ích | Chặn mọi bước trên hồ sơ của chính mình; kiến nghị chặn thêm người đã làm bước bị kiến nghị |
| C6 | Chức vụ khi lập báo cáo | Kỳ đã kết thúc: tại ngày cuối kỳ; chưa kết thúc: tại lúc xuất |
| D9 | Kết quả của cấp trên | Bắt buộc mức; điểm, văn bản không bắt buộc |
| D10 | Mở kỳ khi có bước chưa ai đủ quyền | Chặn, trừ khi "mở bắt buộc" có lý do |
| D11 | Bước được trả lại hồ sơ | Duyệt danh mục, Chi bộ xác nhận, thẩm định |
| D12 | Mở lại hồ sơ sau công bố | Bắt buộc lý do, giữ lịch sử; kỳ đã đóng thì về "Khóa dữ liệu" |
| E12 | Ngưỡng xếp loại tập thể | Tập thể tự chọn mức |
| F6 | Tên tệp xuất | Đúng quy cách mục V.1, không dấu |
| F7 | Số hóa Mẫu 03, 06, 19, 20 | Đã số hóa; Mẫu 18 lập ngoài hệ thống |
| H3 | Hạn gửi, trả lời kiến nghị | Không có hạn |
| I3 | Thời hạn lưu trữ | Lưu vô thời hạn |
| I4 | Tập thể tự đánh giá trước cá nhân | Theo dõi, cảnh báo quá hạn; không chặn cá nhân |
| H7 | "Tối đa 03 ưu tiên phát triển" | Chưa có; là yêu cầu chức năng mới, làm khi nghiệp vụ đặt hàng |
| D2, E4 | Bật/tắt bước, trục không có nhiệm vụ | Không còn áp dụng (đã bỏ cách chấm theo trục) |
