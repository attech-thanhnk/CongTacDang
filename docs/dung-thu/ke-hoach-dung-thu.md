# Kế hoạch dùng thử với người thật

Mục đích: một nhóm nhỏ dùng hệ thống đúng vai trò thật của mình, đi trọn một kỳ đánh giá, tìm chỗ khó dùng, sai, thiếu trước khi mở kỳ thật. Dữ liệu trong kỳ thử **không có giá trị** và được xóa khi thử xong.

## 1. Nhóm dùng thử

| Đơn vị | Người | Tài khoản | Thử vai trò |
|---|---|---|---|
| Ban Giám đốc | Lê Tiến Thịnh | `thinh.lt` | Chủ tịch: duyệt danh mục, nhận xét Phó Giám đốc |
| | Nguyễn Hoàng Giang | `giang.nh` | Giám đốc: duyệt danh mục, nhận xét Trưởng phòng |
| | Nguyễn Như Thành | `thanh.nn` | Phó Giám đốc: được đánh giá; ghi ý kiến Phó Giám đốc phụ trách |
| Phòng KH-KD | Lê Mai Duy | `duy.lm` | Trưởng phòng, Bí thư chi bộ: được đánh giá, duyệt danh mục Phó phòng, Chi bộ xác nhận |
| | Nguyễn Thị Anh Đào | `dao.nta` | Phó phòng, Phó Bí thư, thư ký phòng: được đánh giá, ghi đề xuất tập thể |
| | Nguyễn Bình Trung | `trung.nb` | Phó phòng: được đánh giá |
| TT Bảo đảm kỹ thuật | Nguyễn Minh Tuấn | `tuan.nm` | Phó Trưởng trung tâm phụ trách: gửi danh mục, đề xuất mức cho Đội trưởng |
| | Lâm Văn Hiển, Đỗ Hùng Vương | `hien.lv`, `vuong.dh` | Phó Trưởng trung tâm: được đánh giá |
| | Nguyễn Tuấn Cường | `cuong.nt` | Đội trưởng, Bí thư chi bộ: được đánh giá |
| | Nguyễn Xuân Hưng | `hung.nx` | Đội trưởng, Phó Bí thư chi bộ: Chi bộ xác nhận cho Đội trưởng Cường |
| Phòng TC-KT | Nguyễn Phạm Quỳnh Trang | `trang.npq` | Trưởng phòng, Bí thư chi bộ: Chi bộ xác nhận cho Phó Giám đốc Thành |
| | Uông Thị Thu Huyền | `huyen.utt` | Chi bộ: xác nhận cho Phó Giám đốc Thành |
| TT Huấn luyện CNS | Trần Thị Phương Loan | `loan.ttp` | Trưởng trung tâm: được đánh giá, gửi danh mục của cán bộ trung tâm |
| Phòng TCCB-LĐ | Chu Thị Phương Loan | `loan.ctp` | Phó Trưởng phòng phụ trách: gửi danh mục của cán bộ trong phòng; lập, mở kỳ; cập nhật danh mục hồ sơ do cấp trên duyệt; thẩm định (điều kiện Hoàn thành xuất sắc, khống chế mức); lập biên bản họp thống nhất, phiếu kiểm tra |
| Văn phòng | Đinh Thế Hùng, Nguyễn Chí Long, Nguyễn Thanh Thảo | `hung.dt`, `long.nc`, `thao.nt` | Văn phòng Đảng ủy: chốt biên bản, quyết định, công bố, báo cáo; thư ký hội nghị. Người được gán Cán bộ giúp việc Đảng ủy: thử thêm lập Mẫu 06, 07, 08 |
| CNTT | Quản trị | `quantri` | Cấp, mở khóa tài khoản; hỗ trợ người thử |

Mỗi người đọc **hướng dẫn theo vai trò** của mình trước khi bắt đầu: tìm tên mình trong [bảng "tôi là ai, đọc tệp nào"](README.md).

## 2. Lịch đề xuất (khoảng 2 tuần)

| Đợt | Việc | Ai làm |
|---|---|---|
| Chuẩn bị (1–2 ngày) | Quản trị cấp mật khẩu tạm cho nhóm thử; Phòng TCCB-LĐ tạo kỳ thử, thêm người, mở kỳ (`powershell -File scripts/tao-ky-dung-thu.ps1 -NgayBatDau <ngày đầu tuần 1>`); gửi hướng dẫn và phiếu góp ý | Quản trị, Phòng TCCB-LĐ |
| Tuần 1 | Đăng ký sản phẩm → duyệt danh mục → điều chỉnh việc (thử) → tự chấm, đính kèm minh chứng → Chi bộ xác nhận | Mọi người được đánh giá, lãnh đạo đơn vị, Chi bộ |
| Tuần 2 | Tập thể đề xuất, Trưởng trung tâm đề xuất → thẩm định → nhận xét → họp thống nhất, phiếu kiểm tra → quyết định → công bố → kiến nghị, kế hoạch khắc phục | Thư ký, Phòng TCCB-LĐ, Giám đốc, Chủ tịch, Văn phòng |
| Tổng kết (1 buổi) | Gom phiếu góp ý, thống nhất việc phải sửa trước khi mở kỳ thật | Phòng TCCB-LĐ, Văn phòng, CNTT |

Hạn các bước trong kỳ thử đặt theo lịch trên, không theo hạn thật của quý.

### Kịch bản cần thử thêm

| Kịch bản | Ai làm | Làm gì | Đạt khi |
|---|---|---|---|
| Cập nhật danh mục hồ sơ do cấp trên duyệt | Phòng TCCB-LĐ hoặc Văn phòng Đảng ủy, trên hồ sơ Chủ tịch hoặc Giám đốc | Khi hồ sơ chờ duyệt danh mục: **Cập nhật danh mục** → sửa một sản phẩm → **Lưu danh mục**, rồi ghi nhận kết quả của cấp trên. Sau khi duyệt: **Ghi điều chỉnh đã duyệt** với số, ngày văn bản | Danh mục đổi đúng; lịch sử ghi người cập nhật; điều chỉnh có nhãn **Đã duyệt**, Mẫu 04/05 in số, ngày văn bản. Không thấy nút trên hồ sơ của chính mình |
| Giải trình của cá nhân | Một cán bộ có điểm thẩm định khác điểm tự chấm | Sau thẩm định, mở hồ sơ → **Ghi giải trình** → **Lưu** | Giải trình hiện trên hồ sơ, người duyệt đọc được, in ở Mẫu 10. Sau khi có quyết định thì không ghi thêm được |
| Điều kiện Xuất sắc và khống chế mức | Cán bộ tự chấm; Phòng TCCB-LĐ thẩm định | Cán bộ tích ô cam kết không bị khống chế, đề xuất **Hoàn thành xuất sắc**. Khi thẩm định: xem bảng 6 điều kiện, chọn điều kiện (i); thử chọn **Có, tối đa …** kèm lý do | Bảng điều kiện có kết quả tính sẵn; chọn khống chế mà mức đề xuất cao hơn thì có cảnh báo; Mẫu 10 in đúng điều kiện và khống chế. Hồ sơ do cấp trên thẩm định không có Mẫu 10 |
| In Quyết định và Mẫu 14 | Văn phòng Đảng ủy | Menu **Báo cáo**: tải **Quyết định** khi ô phạm vi là một chi bộ và khi là **Toàn Đảng bộ**; tải **Mẫu 14** theo từng chi bộ | Quyết định luôn là bản đầy đủ của Đảng ủy Công ty, tiêu đề **ĐẢNG ỦY …**; Mẫu 14 chỉ có người của chi bộ đã chọn. Cán bộ diện Trưởng đơn vị đề xuất có mức ở cột 10 |

## 3. Đăng nhập lần đầu

1. Mở địa chỉ hệ thống do Quản trị gửi.
2. Đăng nhập bằng tài khoản ở bảng trên và mật khẩu tạm.
3. Hệ thống yêu cầu đổi mật khẩu: đặt mật khẩu mới của riêng mình.
4. Quên mật khẩu hoặc bị khóa: báo Quản trị.

## 4. Góp ý

- Dùng **phiếu góp ý** (`phieu-gop-y.xlsx` trong thư mục này): mỗi vấn đề một dòng, ghi vai trò, màn hình, việc đang làm, điều gặp phải, kèm ảnh chụp màn hình nếu có.
- Cuối mỗi tuần, mỗi đơn vị gửi phiếu cho đầu mối tổng hợp (Phòng TCCB-LĐ).
- Lỗi chặn không làm tiếp được: báo ngay đầu mối, không chờ cuối tuần.

## 5. Sau khi thử xong

1. Sửa các lỗi, góp ý đã thống nhất; cập nhật hướng dẫn.
2. Xóa toàn bộ dữ liệu thử trên máy chủ (kỳ, hồ sơ, biên bản, phiếu, tệp đính kèm). Tài khoản, vai trò, danh mục giữ nguyên.
3. Quản trị đặt lại mật khẩu tạm cho mọi cán bộ trước khi mở kỳ thật.
