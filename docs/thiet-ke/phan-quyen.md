# Thiết kế phân quyền động có phạm vi

> **Trạng thái:** thiết kế kỹ thuật đã chốt để triển khai (task 07, 09, 11, 12, 13).
> Phần **cấu hình mặc định** (mục 6) là đề xuất theo bản trích xuất HD03 **chưa xác nhận** — nghiệp vụ duyệt và sửa được qua giao diện, không cần sửa code.

## 1. Nguyên tắc

1. **Code không biết tên vai trò.** Mọi kiểm tra quyền dùng *mã quyền* (permission code). Không còn `IsInRole(...)`, `HasRole(...)`, `AppRoles.*` trong logic (backend lẫn frontend). Ngoại lệ duy nhất: seeder tạo vai trò quản trị ban đầu.
2. **Mã quyền do code định nghĩa** (danh mục cố định, mục 3) vì mỗi quyền phải có code thực thi. **Vai trò, quyền của vai trò, gán vai trò cho người** do quản trị cấu hình trong CSDL.
3. **Mỗi lần gán vai trò có phạm vi và thời hạn:** ai — vai trò gì — ở đâu (toàn công ty / một Phòng / một Chi bộ) — từ ngày, đến ngày.
4. **Quyền được tính lại ở mỗi request** từ CSDL (có cache, xóa cache khi thay đổi). JWT chỉ chứa danh tính, không chứa vai trò/quyền → thay đổi có hiệu lực ngay ở request kế tiếp.
5. **Mọi kiểm tra quyền theo đối tượng đi qua một chỗ** (`IAuthorizationGuard`). Truy vấn danh sách dùng bộ lọc phạm vi của guard, không tự viết điều kiện.
6. **Giao diện chỉ cho chọn nơi được làm:** ô chọn đơn vị / tổ chức Đảng / "toàn công ty" lấy phạm vi từ `GET /api/auth/scope?permission=<mã>` (`IsGlobal`, `DepartmentIds`, `PartyCellIds` đã gồm cấp dưới — cùng bộ lọc của guard), để người không đủ phạm vi không chọn được rồi mới bị máy chủ từ chối. Máy chủ vẫn kiểm tra lại.
7. **Quản trị kỹ thuật tách khỏi nghiệp vụ:** vai trò quản trị mặc định không có quyền xem nội dung đánh giá (Mẫu 18: IT là đầu mối quản trị dữ liệu).

## 2. Mô hình dữ liệu

| Bảng | Trường chính | Ghi chú |
|---|---|---|
| `permissions` | `Code` (unique), `Name`, `Module`, `Description`, `SortOrder` | Seed từ `PermissionCodes`; quản trị không thêm/xóa được. Mã có trong CSDL nhưng không còn trong code → bỏ qua khi tính quyền, ghi log cảnh báo. |
| `roles` | `Id`, `Name` (unique trong bản ghi chưa xóa), `Description`, `IsProtected`, audit, xóa mềm | **Bỏ cột `Code` khỏi logic** (giữ cột nếu cần cho seed, không dùng để phân quyền). `IsProtected`: không xóa được, không gỡ được quyền `system.roles.manage`/`system.assignments.manage`. |
| `role_permissions` | `RoleId`, `PermissionId` | Nhiều-nhiều. |
| `user_role_assignments` | `Id`, `UserId`, `RoleId`, `ScopeType`, `ScopeId?`, `ValidFrom`, `ValidTo?`, `Note`, audit, xóa mềm | **Thay bảng nhiều-nhiều user↔role hiện tại.** `ScopeType ∈ {Global, Department, PartyCell}`; `ScopeId` bắt buộc khi khác `Global`, null khi `Global`. |

Trường bổ sung (task 07, sửa ở task 14):
- `PartyMemberProfile.ApprovalAuthority` (enum `ApprovalAuthority { CoSo = 1, CapTren = 2 }`) — cấp có thẩm quyền quyết định xếp loại
  **đang áp dụng** = `ApprovalAuthorityOverride` (đặt tay, bắt buộc `ApprovalAuthorityOverrideReason`) nếu có, ngược lại suy ra từ chức vụ
  đang hiệu lực (`member_positions` → `positions.DefaultApprovalAuthority`): `CapTren` khi có ít nhất một chức vụ `CapTren` (HD03 tr.6).
- `EvaluationRecord.ApprovalAuthority` — ảnh chụp từ hồ sơ khi tạo hồ sơ đánh giá (cùng kiểu với `PartyCellId`, `DepartmentId` đã có); dùng để chọn diện quyết định mặc định (`WorkflowProfileCode`), không dùng trong guard.
- `PartyMemberProfile.SecurityStamp` (string, đổi khi đổi/đặt lại mật khẩu, khóa, xóa) — task 08 dùng.

## 3. Danh mục mã quyền (`Application/Common/Security/PermissionCodes.cs`)

| Mã | Tên hiển thị | Áp dụng phạm vi | Ghi chú |
|---|---|---|---|
| `system.users.read` | Xem tài khoản, hồ sơ cán bộ | có | Không gồm hồ sơ đánh giá |
| `system.users.manage` | Quản lý tài khoản | có | Tạo, sửa, khóa/mở, xóa, đặt lại mật khẩu, mở khóa đăng nhập |
| `system.roles.manage` | Quản lý vai trò | không | Tạo/sửa/xóa vai trò, chọn quyền cho vai trò |
| `system.assignments.manage` | Gán vai trò | không | Gán/thu hồi vai trò kèm phạm vi, thời hạn |
| `system.audit.read` | Xem nhật ký | không | Nhật ký thao tác + nhật ký đăng nhập |
| `system.settings.manage` | Quản lý thông tin đơn vị | không | Sửa tên Đảng bộ, tổ chức Đảng cấp trên, tên công ty, tên viết tắt, địa danh, tên hệ thống dùng trên biểu mẫu/báo cáo/giao diện. **Xem**: mọi người đã đăng nhập; phần tên hiển thị công khai trước đăng nhập |
| `system.templates.manage` | Quản lý file mẫu biểu mẫu | không | Tải lên phiên bản file mẫu Word mới (kiểm tra tag), kích hoạt lại phiên bản cũ, về file gốc, tải file, xem lịch sử |
| `system.import` | Nhập dữ liệu từ Excel | không | Mở chức năng nhập dữ liệu (`docs/nhap-du-lieu.md`); mỗi loại nhập còn cần quyền dữ liệu: `catalog.manage` (đơn vị, tổ chức Đảng), `system.users.manage` trong phạm vi (cán bộ), `system.assignments.manage` (gán vai trò) |
| `catalog.manage` | Quản lý danh mục | không | Đơn vị chính quyền, tổ chức Đảng (cây), loại đơn vị, chức vụ. **Xem** danh mục: mọi người đã đăng nhập |
| `period.manage` | Quản lý kỳ đánh giá | không | Tạo kỳ, cấu hình diện quyết định (chế độ bước, quyền thực hiện, thời hạn)/tham số, danh sách người được đánh giá và diện quyết định của từng người, kiểm tra kẹt luồng, mở/khóa kỳ; **chọn bộ tiêu chí đã xuất bản** cho kỳ (khi Dự thảo) và xem danh sách bộ tiêu chí; ở phạm vi Toàn công ty được sửa danh mục ngày nghỉ |
| `criteria.manage` | Quản lý bộ tiêu chí | không | Tạo, nhân bản, sửa bản nháp, xuất bản, lưu trữ, xóa bản nháp bộ tiêu chí và thang điểm (tiêu chí chung, trục kết quả, khung tỷ trọng, thang quy đổi, mức xếp loại, tham số). Danh sách khung tỷ trọng (chọn khung mặc định cho cán bộ): mọi người đã đăng nhập |
| `evaluation.self` | Tham gia đánh giá (bản thân) | chủ hồ sơ | Đăng ký sản phẩm, tự chấm, giải trình, nộp minh chứng — **chỉ trên hồ sơ của mình** |
| `evaluation.read` | Xem hồ sơ đánh giá | có | Chủ hồ sơ **luôn** xem được hồ sơ của mình (HD03: quyền được biết) |
| `evaluation.tasks.forward` | Gửi danh mục sản phẩm của đơn vị (B1, Trưởng đơn vị) | có | |
| `evaluation.tasks.review` | Rà soát, trình duyệt danh mục sản phẩm (B1, cơ quan tổ chức cán bộ) | có | |
| `evaluation.tasks.approve` | Duyệt danh mục sản phẩm (B1) | có | |
| `evaluation.tasks.proxy` | Cập nhật danh mục sản phẩm theo kết quả cấp trên duyệt: khi `B1_APPROVE` của diện quyết định là Cấp trên thực hiện — sửa danh mục lúc chờ duyệt (`POST …/tasks/update`, không chuyển bước) và ghi điều chỉnh việc đã được cấp trên phê duyệt (Mẫu 04/05, áp dụng ngay). Chủ hồ sơ làm được trên hồ sơ của mình bằng `evaluation.self`. Không dùng làm quyền thực hiện bước | có | xung đột lợi ích |
| `evaluation.cell.confirm` | Chi bộ xác nhận phiếu tự chấm (B2) | có | |
| `evaluation.collective.record` | Ghi nhận đề xuất của tập thể lãnh đạo (B3a) | có | Ghi kết quả kiểm phiếu, không ghi phiếu từng người |
| `evaluation.appraise` | Thẩm định (B3b) | có | |
| `evaluation.director.review` | Cấp trực tiếp sử dụng: duyệt danh mục, nhận xét | có | Quyền mặc định của B3c và duyệt danh mục |
| `evaluation.unit.review` | Lãnh đạo đơn vị đề xuất | có | Trưởng bộ phận/đơn vị đề xuất mức trên cơ sở ý kiến các Phó, không họp bỏ phiếu — đặt làm quyền thực hiện B3a trong diện quyết định được cấu hình (diện `bi-thu-nhan-vien`, PL III ví dụ 3); B3a có quyền này thì không nhận biên bản, kiểm phiếu |
| `evaluation.decide` | Ghi nhận quyết định của Đảng ủy cơ sở (B4) | có | Quyền mặc định của B4 khi diện quyết định đặt B4 "Nội bộ" |
| `evaluation.external.record` | Ghi nhận kết quả của cấp trên | có | Ghi nhận kết quả mọi bước diện quyết định đặt "Cấp trên thực hiện" (thẩm định, nhận xét, quyết định…): cơ quan, số/ngày văn bản, nhận xét, mức, điểm, văn bản đính kèm; sửa/thay văn bản đính kèm đó |
| `evaluation.publish` | Công bố và lưu trữ kết quả (B5) | có | |
| `evaluation.reopen` | Mở lại hồ sơ đã khóa để đính chính | có | Bắt buộc lý do |
| `evaluation.results.view` | Xem kết quả đánh giá đã công bố | có | Task 20: danh sách họ tên, chức danh, đơn vị, mức chính thức (điểm khi bộ tiêu chí bật `publishScores`) — không chi tiết hồ sơ, minh chứng, ý kiến (HD03 II.2). Phạm vi công khai = phạm vi bản gán; chủ hồ sơ luôn thấy kết quả của mình |
| `evaluation.appeal.submit` | Gửi kiến nghị về kết quả | chủ hồ sơ | Task 20: chỉ trên hồ sơ của mình, sau công bố, không trùng khi đang xử lý (PL II III.2) |
| `evaluation.appeal.resolve` | Xử lý kiến nghị về kết quả | có | Task 20: nhận xem xét, trả lời bắt buộc căn cứ; không xử lý kiến nghị của mình hoặc kiến nghị liên quan tới bước mình đã thực hiện trên hồ sơ |
| `evaluation.improvement.manage` | Lập kế hoạch khắc phục 30-60-90 ngày | có | Lập, sửa khi đang lập, ghi kết quả mốc Mẫu 17 (người quản lý trực tiếp); không trên hồ sơ của mình |
| `evaluation.improvement.approve` | Duyệt kế hoạch khắc phục 30-60-90 ngày | có | Duyệt Mẫu 17 (thủ trưởng đơn vị), khác người lập; không còn ai ngoài chủ hồ sơ có quyền lập thì lập thay; không trên hồ sơ của mình |
| `evaluation.crosscheck.request` | Yêu cầu xác nhận số liệu | có | Trên hồ sơ cần đối soát; yêu cầu, nhập dòng đối soát, hủy (có lý do); không trên hồ sơ của mình |
| `evaluation.crosscheck.respond` | Lập phiếu xác nhận số liệu | có | Phạm vi kiểm tra = **đơn vị đối soát** của phiếu (không phải đơn vị của hồ sơ); không cần `evaluation.read` |
| `evaluation.crosscheck.confirm` | Xác nhận phiếu xác nhận số liệu | có | Phạm vi = đơn vị đối soát; khác người lập. Phiếu cơ quan ngoài hệ thống (người yêu cầu nhập thay) kiểm tra trên đơn vị của hồ sơ, nên cần bản gán bao trùm đơn vị đó (mặc định Văn phòng Đảng ủy, Toàn công ty) |
| `evaluation.calibration.manage` | Lập biên bản hiệu chuẩn (Mẫu 20) | có | Kiểm tra trên từng hồ sơ trong biên bản; không trên hồ sơ của mình |
| `evaluation.calibration.conclude` | Chốt biên bản hiệu chuẩn | có | Chốt/mở lại (lý do bắt buộc khi mở lại); khác người lập |
| `evaluation.control.perform` | Lập phiếu kiểm soát (Mẫu 19) | có | Kiểm tra trên từng hồ sơ trong phiếu; không trên hồ sơ của mình |
| `evaluation.control.confirm` | Xác nhận phiếu kiểm soát | có | Khác người lập; Mẫu 19 chỉ xác nhận khi cổng hiệu chuẩn Required đã đạt |
| `evaluation.opinion.record` | Ghi ý kiến trước phê duyệt | có | Họp rà soát danh mục, rà soát hợp lệ, Phó Giám đốc phụ trách; không ghi trên hồ sơ của mình, không chặn bước nào; vai mặc định "Phó Giám đốc phụ trách" gán theo đơn vị |
| `collective.manage` | Lập hồ sơ tự đánh giá tập thể (Mẫu 06–08) | có | Xuất Mẫu 07, 08 (Word, Excel) của hồ sơ trong phạm vi (hoặc `evaluation.read`) |
| `meeting.read` | Xem biên bản hội nghị, kiểm phiếu (Mẫu 12–13) | có | Xuất Mẫu 12, 13 theo từng biên bản trên đơn vị của biên bản (hoặc `meeting.manage`) |
| `meeting.manage` | Lập biên bản hội nghị, kiểm phiếu | có | |
| `report.export` | Xuất báo cáo tổng hợp | có | Mẫu 14, 15A, 15B, 16 (kèm bản nháp), báo cáo nội bộ, danh sách cán bộ — lọc theo phạm vi tổ chức Đảng |

Không có mã quyền riêng cho tệp: hệ thống không lưu văn bản dùng chung (văn bản hướng dẫn phát qua văn phòng điện tử); mọi tệp gắn với một đối tượng và quyền trên tệp suy ra từ quyền trên đối tượng (mục 4).

"Áp dụng phạm vi = không": quyền chỉ có nghĩa khi được gán phạm vi `Global`; gán phạm vi khác → API từ chối (400).

## 4. Luật tính quyền (`IAuthorizationGuard`)

Đối tượng cần kiểm tra được mô tả bằng `AccessTarget`:
```
OwnerId?          // chủ hồ sơ (người được đánh giá / người tải tệp)
DepartmentId?     // đơn vị chính quyền của hồ sơ (ảnh chụp trên EvaluationRecord)
PartyCellId?      // tổ chức Đảng của hồ sơ
```

Người dùng **được** thực hiện quyền `P` trên đối tượng `T` khi:
1. Tài khoản đang hoạt động, chưa xóa, không trong trạng thái bắt buộc đổi mật khẩu (task 08 chặn trước ở middleware); **và**
2. Có ít nhất một bản gán vai trò **đang hiệu lực** (`ValidFrom ≤ now < ValidTo` hoặc `ValidTo` null, vai trò chưa xóa) mà vai trò đó có `P`, và phạm vi bao trùm `T`:
   - `Global` → mọi đối tượng;
   - `Department(d)` (tên hiển thị "Đơn vị chính quyền") → `T.DepartmentId` là `d` **hoặc một đơn vị con cháu của `d`** trong cây đơn vị chính quyền;
   - `PartyCell(c)` (tên hiển thị "Tổ chức Đảng") → `T.PartyCellId` là `c` **hoặc một tổ chức con cháu của `c`** trong cây tổ chức Đảng;
   - không lan sang nhánh anh em hay lên cấp trên (gán ở Phòng → không có quyền ở Công ty).
   - **Đọc** (mặc định): đối tượng gắn cả đơn vị chính quyền và tổ chức Đảng chỉ cần **một** trong hai nằm trong phạm vi.
   - **Ghi** (`AccessTarget.ForWrite()` / `AccessTarget.ForUnitsWrite(...)`, cờ `RequireAllUnits`): khi tạo/sửa đối tượng gắn nhiều đơn vị,
     **mọi** đơn vị khác null phải nằm trong phạm vi (có thể do hai bản gán khác nhau bao trùm); không gắn đơn vị nào → chỉ `Global`.
     Áp dụng: tạo/sửa hồ sơ tập thể (Mẫu 06–08) và phụ lục của nó, tạo/sửa biên bản (Mẫu 12–13), tạo/sửa/chuyển tài khoản (kể cả
     nhập Excel, chức vụ, kiểu trình bày), cờ `canManage` của tài khoản. Bước đánh giá trên hồ sơ cá nhân giữ luật đọc (quyền thực hiện
     bước gắn với một cây).
   
   **và**
3. Luật riêng theo mã (cố định trong code, lấy từ HD03):
   - `evaluation.self`, `evaluation.appeal.submit`: chỉ khi `T.OwnerId == user.Id` (phạm vi bỏ qua).
   - `evaluation.read`: luôn đúng khi `T.OwnerId == user.Id`.
   - **Xung đột lợi ích** (HD03 tr.4): các quyền duyệt/xác nhận/ghi nhận/thẩm định/nhận xét/đề xuất/quyết định/công bố/mở lại (`evaluation.tasks.forward`, `tasks.review`, `tasks.approve`, `tasks.proxy`, `cell.confirm`, `collective.record`, `appraise`, `director.review`, `unit.review`, `decide`, `external.record`, `publish`, `reopen`, `appeal.resolve`, `improvement.manage`, `improvement.approve`, `crosscheck.request`, `calibration.manage`, `calibration.conclude`, `control.perform`, `control.confirm`) **không** áp dụng khi `T.OwnerId == user.Id`; `crosscheck.respond`/`confirm` kiểm tra trên đơn vị đối soát của phiếu nên COI theo hồ sơ của phiếu do service phiếu kiểm tra. Riêng kiến nghị: người đã thực hiện bước mà kiến nghị liên quan tới (chủ hồ sơ chọn khi gửi) cũng không xử lý được (service kiến nghị kiểm tra).
   - Guard **không** xét cấp quyết định (`ApprovalAuthority`). Bước nào làm trong hệ thống ("Nội bộ", với quyền thực hiện cấu hình được), bước nào do cấp trên thực hiện (ghi nhận bằng `evaluation.external.record`) hay không áp dụng là cấu hình **diện quyết định** của hồ sơ (`docs/thiet-ke/luong-danh-gia.md`); service luồng kiểm tra chế độ bước (sai → 409) rồi mới gọi guard với quyền thực hiện của bước. Cấp quyết định chỉ dùng để chọn diện quyết định mặc định khi thêm người vào kỳ.
   - Tệp đính kèm: mọi tệp gắn với một đối tượng (hồ sơ đánh giá, nhiệm vụ, kết quả bước do cấp trên thực hiện); không có tệp dùng chung, không có trang danh sách tệp riêng — tệp được nộp/xem ngay trong hồ sơ.
     - Xem/tải: `evaluation.read` trên hồ sơ gắn tệp (chủ hồ sơ luôn xem được); tệp kèm kiến nghị thêm người có `evaluation.appeal.resolve` trong phạm vi hồ sơ.
     - Tải phiên bản mới: tệp của chủ hồ sơ theo `evaluation.self`; văn bản của cấp trên theo `evaluation.external.record`.
     - Gỡ tệp (`DELETE /attachments/{id}`, xóa mềm cả nhóm phiên bản, ghi nhật ký): chỉ minh chứng chủ hồ sơ tự đính kèm vào hồ sơ của mình; tệp gắn nhiệm vụ / văn bản của cấp trên / tệp kèm kiến nghị không gỡ qua đường này.
     - **Minh chứng của chủ hồ sơ theo giai đoạn** (`EvidenceRules`, kiểm tra sau quyền; sai → 409): trước khi nộp phiếu tự chấm
       (`AwaitingRegistration`, `AwaitingTaskApproval`, `AwaitingSelfScore` — kể cả khi hồ sơ được trả lại / mở lại về các bước này) — thêm,
       thay, gỡ tự do; đã nộp, chưa công bố — **chỉ bổ sung tệp mới**, không thay, không gỡ tệp đã nộp; hồ sơ `Published` hoặc kỳ không
       `Open` (Dự thảo, Khóa dữ liệu, Đã đóng) — khóa (không thêm, thay, gỡ). Minh chứng bổ sung sau công bố gắn vào **kiến nghị**
       (`ownerType` = `EvaluationAppeal`): chủ hồ sơ (`evaluation.self`) thêm tệp khi kiến nghị còn xử lý (`Submitted`/`UnderReview`), không
       thay, không gỡ. Văn bản của cấp trên (người có `evaluation.external.record`) không theo luật này.
       `GET /attachments/evidence-rights?recordId=` trả `{ stage, canAdd, canReplace, canRemove, reason }` cho người đang xem — giao diện hiện
       nút theo các cờ này.
     - Tải lên: gắn đối tượng ngay (`ownerType` = `EvaluationRecord` | `EvaluationTask`) cần `evaluation.self` trên hồ sơ; hoặc tải lên trước rồi gắn qua `AttachmentId` của nhiệm vụ / kết quả của cấp trên — cần `evaluation.self` hoặc `evaluation.external.record`, tệp **chưa gắn** chỉ người tải lên thấy tới khi được gắn; khi gắn, service kiểm tra người gắn có quyền sửa tệp.
     - Phiếu Mẫu 03, 19 và biên bản Mẫu 20 có loại chủ tệp riêng (`ExpertCrosscheck`, `ControlCheck`, `CalibrationSession`); quyền tệp suy từ quyền trên phiếu và chỉ cho client truyền `ownerType` này khi service phiếu tương ứng có quy tắc phạm vi.
     - Phụ lục, báo cáo kèm hồ sơ tập thể (`ownerType` = `CollectiveEvaluationRecord`, Mẫu 06/07/08): tệp thuộc tập thể. Xem/tải — `evaluation.read` hoặc `collective.manage` trên tổ chức của hồ sơ (đơn vị / tổ chức Đảng); tải lên, thay bản mới, gỡ — `collective.manage` trên tổ chức đó và kỳ chưa đóng (không giới hạn người tải lên). Không gắn sang hồ sơ cá nhân qua `AttachmentId`.
     - Căn cứ, minh chứng kèm phiếu đối soát (Mẫu 03), phiếu kiểm soát (Mẫu 19), biên bản hiệu chuẩn (Mẫu 20) (`ownerType` = `ExpertCrosscheck` | `ControlCheck` | `CalibrationSession`): tệp thuộc phiếu/biên bản, quyền tính trên phiếu chứ không trên hồ sơ cá nhân. Xem/tải — cùng quy tắc xem phiếu (đối soát: `evaluation.read` hoặc quyền yêu cầu/lập/xác nhận đối soát; kiểm soát và hiệu chuẩn: quyền lập, xác nhận/chốt hoặc `evaluation.read` theo đơn vị của phiếu); chủ của bất kỳ hồ sơ nào trong phiếu bị chặn như khi xem phiếu. Tải lên, thay bản mới, gỡ — người sửa được phiếu (đối soát: `evaluation.crosscheck.request` trên hồ sơ, hoặc `evaluation.crosscheck.respond` ở đơn vị đối soát; kiểm soát: `evaluation.control.perform` trên mọi hồ sơ trong phiếu; hiệu chuẩn: `evaluation.calibration.manage` trên đơn vị của biên bản), chỉ khi phiếu còn sửa được (đối soát: Chờ lập/Đang lập; kiểm soát và hiệu chuẩn: Đang soạn) và kỳ đang mở; ngoài điều kiện này trả 409. Phiếu trả cờ `canAttach` cho giao diện. Không gắn sang hồ sơ cá nhân qua `AttachmentId`.

Guard cung cấp:
- `bool Can(string permission, AccessTarget target)` và `void Ensure(...)` (ném `ForbiddenException` → 403);
- `bool HasAny(string permission)` — có quyền ở bất kỳ phạm vi nào (dùng cho policy ở controller và menu);
- `ScopeFilter GetScope(string permission)` — trả `{ IsGlobal, DepartmentIds[], PartyCellIds[] }` để service dựng điều kiện `WHERE` cho truy vấn danh sách (kèm điều kiện chủ hồ sơ khi mã là `evaluation.read`).

Controller dùng `[RequirePermission(PermissionCodes.X)]` = "có X ở phạm vi nào đó"; service **bắt buộc** gọi `Ensure`/`GetScope` trên đối tượng cụ thể.

### 4.1 Phạm vi bao trùm cây con (task 14)

- Mỗi bên (đơn vị chính quyền `administrative_departments`, tổ chức Đảng `party_cells`) là một cây: `ParentId` (null = gốc) và
  đường dẫn vật hóa `Path = /<id gốc>/…/<id nút>/`, tính lại cho cả cây mỗi khi đổi cấu trúc (tạo, đổi cha, xóa); tạo vòng → 400.
- **Cách tính:** resolver (`PermissionResolver`, qua `RoleAssignmentRepository.GetAccessSnapshotAsync`) mở rộng mỗi bản gán
  `Department(d)`/`PartyCell(c)` thành danh sách Id = nút được gán + mọi nút có `Path` chứa `/<id>/`
  (`PermissionGrant.CoveredScopeIds`). `Can` kiểm tra `T.DepartmentId`/`T.PartyCellId` thuộc danh sách; `GetScope` trả danh sách đã mở rộng
  (`ScopeFilter.DepartmentIds`/`PartyCellIds`).
- **Lý do chọn mở rộng danh sách Id thay vì điều kiện `LIKE` theo `Path`:** hồ sơ đánh giá, hồ sơ tập thể, biên bản, tài khoản chỉ lưu Id
  đơn vị (ảnh chụp), nên mọi truy vấn danh sách hiện có giữ nguyên dạng `WHERE DepartmentId IN (...)` — không phải join bảng đơn vị ở từng
  service. Cây nhỏ (vài chục – vài trăm nút), danh sách được tính một lần khi nạp quyền và nằm trong cache quyền theo người dùng (TTL 5 phút).
- **Làm mới:** mọi thay đổi cấu trúc cây (thêm/đổi cha/xóa đơn vị) xóa **toàn bộ** cache quyền (sau commit) → phạm vi mới
  có hiệu lực ở request kế tiếp.
- Tra cứu "người X làm được gì" và danh sách `grants` của phiên hiển thị nút được gán (không liệt kê từng nút con).

### 4.2 Giao việc cho cấp gần nhất

- Áp dụng cho hoàn thành / trả lại ở bước **Nội bộ** (không phải bước của chủ hồ sơ) với quyền thực hiện của bước trong diện quyết định.
  Không áp dụng cho ghi nhận kết quả của cấp trên, mở lại, thu hồi duyệt, quyền xem và ghi ý kiến.
- Quy tắc chỉ quyết định **việc giao cho ai**, không giới hạn ai được làm: mọi người có quyền bao trùm hồ sơ theo guard (trừ chủ hồ sơ và
  các loại trừ xung đột lợi ích) đều thấy nút trong API `actions` và thực hiện được bước; lịch sử hồ sơ ghi tên người đã làm.
- Người được giao = trong tập trên, chỉ giữ người có bản gán **gần hồ sơ nhất**: khoảng cách = số cấp từ nút được gán xuống đơn vị của
  hồ sơ (0 = gán đúng đơn vị), `Global` xa nhất; người nhiều bản gán lấy bản gần nhất; cùng khoảng cách thì đều được giao.
- Một chỗ tính: `IStepPerformers` (`StepPerformerRule` cho thuật toán), cache theo request; dùng cho việc cần xử lý (và số việc trên trang
  chủ/menu), tên người chờ ở tiến độ, việc duyệt điều chỉnh việc trong quý và màn hình Người thực hiện (`isNearest = false`: cấp trên).
  Kiểm tra kẹt luồng tính theo toàn bộ người có quyền.
- Người gần nhất vắng: người ở cấp trên mở hồ sơ và thực hiện bước.

## 5. Chốt chặn quản trị

| Chốt | Hành vi |
|---|---|
| Không tự nâng quyền | Không tạo/sửa/thu hồi bản gán vai trò của chính mình; không sửa quyền của vai trò mình đang được gán (API 403, thông báo rõ) |
| Không tự khóa | Không khóa/xóa chính mình |
| Luôn còn quản trị | Luôn còn ≥ 1 tài khoản hoạt động có `system.roles.manage` **và** ≥ 1 có `system.assignments.manage` (phạm vi Global, đang hiệu lực). Thao tác làm vi phạm (xóa vai trò, gỡ quyền, thu hồi gán, khóa/xóa người) → 409 |
| Vai trò bảo vệ | Vai trò `IsProtected` không xóa được, không gỡ được 2 quyền quản trị nói trên |
| Kiểm tra phạm vi hợp lệ | Quyền "không áp dụng phạm vi" chỉ nằm trong vai trò được gán `Global`; `ScopeId` phải tồn tại và đang hoạt động |
| Lưu vết | Mọi thay đổi vai trò/quyền/gán ghi audit (tự động qua DbContext) với trước–sau |
| Tra cứu | API "người X làm được gì": danh sách quyền kèm phạm vi và bản gán nguồn |
| Người thực hiện theo đơn vị | `GET /api/admin/performers?departmentId=` \| `?partyCellId=` (bỏ trống = Toàn công ty; `&periodId=` chọn kỳ, bỏ trống = các kỳ dự thảo, đang mở, khóa dữ liệu), quyền `system.assignments.manage` (Global): với mỗi bước không phải của chủ hồ sơ, theo quyền thực hiện của bước trong diện quyết định của kỳ (`PerformerService.BuildJobs`; ví dụ duyệt danh mục theo quyền nhận xét; bước không diện nào dùng thì hiện quyền mặc định, nhãn "Kỳ hiện tại không dùng"; thêm việc ghi nhận kết quả của cấp trên) trả người làm được việc đó tại đơn vị — tài khoản đang hoạt động, bản gán hiệu lực, phạm vi bao trùm đơn vị. Tính bằng resolver + `AuthorizationGuard.Evaluate` trên đối tượng "hồ sơ bất kỳ của đơn vị" (không có chủ hồ sơ), cùng luật với kiểm tra thiếu người thực hiện của kỳ; gán ở cây tổ chức Đảng không tính cho đơn vị chính quyền và ngược lại. Kèm danh sách vai trò chứa quyền và gán được tại đơn vị (cùng chốt "kiểm tra phạm vi hợp lệ"). Thêm/gỡ người dùng API bản gán sẵn có (giữ mọi chốt trên); màn hình chỉ cho gỡ bản gán đặt tại đúng đơn vị đang xem |

## 6. Cấu hình mặc định (seed khi CSDL chưa có vai trò nào — ĐỀ XUẤT, rà trước khi mở kỳ theo `docs/nghiep-vu/cau-hoi-xac-nhan.md` mục 2)

| Vai trò | Quyền | Phạm vi gán điển hình | Căn cứ HD03 (bản trích xuất) |
|---|---|---|---|
| Người được đánh giá | `evaluation.self`, `evaluation.results.view`, `evaluation.appeal.submit` | Global (phạm vi của bản gán = phạm vi công khai kết quả) | IV.1, IV.2; Bước 5; PL II III.2 |
| Lãnh đạo đơn vị | `evaluation.read`, `evaluation.tasks.forward`, `evaluation.tasks.approve`, `evaluation.unit.review`, `evaluation.improvement.manage`, `evaluation.opinion.record` | Department | IV.1; PL II mục II; PL III ví dụ 3; Mẫu 17 |
| Thư ký hội nghị | `evaluation.read`, `evaluation.collective.record`, `meeting.read`, `meeting.manage`, `evaluation.opinion.record` | Department hoặc Global (cấp Công ty) | IV.3a; Mẫu 11–13 |
| Phó Giám đốc phụ trách (`PHO_GIAM_DOC_PHU_TRACH`) | `evaluation.read`, `evaluation.opinion.record` | Department (đơn vị phụ trách) | Ý kiến trước phê duyệt |
| Chi bộ | `evaluation.read`, `evaluation.cell.confirm`, `collective.manage`, `meeting.read` | PartyCell | Mẫu 09A–9D "xác nhận của Chi bộ"; Mẫu 07 |
| Cơ quan thẩm định | `evaluation.read`, `evaluation.tasks.review`, `evaluation.appraise`, `evaluation.tasks.proxy`, `period.manage`, `criteria.manage`, `report.export`, `system.users.read`, `evaluation.crosscheck.request`, `evaluation.calibration.manage`, `evaluation.control.perform`, `evaluation.opinion.record` | Global | IV.1 (rà soát), IV.3b |
| Cán bộ giúp việc đánh giá (`CAN_BO_GIUP_VIEC`) | `evaluation.read`, `evaluation.tasks.review`, `evaluation.appraise`, `evaluation.tasks.proxy`, `evaluation.collective.record`, `meeting.read`, `meeting.manage`, `evaluation.results.view`, `report.export`, `system.users.read`, `evaluation.crosscheck.request`, `evaluation.calibration.manage`, `evaluation.control.perform`, `evaluation.opinion.record` | Global (nhân viên Phòng TCCB-LĐ được phân công) | IV.1 (rà soát), IV.3a (thư ký họp tập thể cấp Công ty), IV.3b; không quản lý kỳ, bộ tiêu chí |
| Cán bộ giúp việc Đảng ủy (`CAN_BO_GIUP_VIEC_DANG_UY`) | `evaluation.read`, `evaluation.appraise`, `evaluation.tasks.proxy`, `collective.manage`, `evaluation.collective.record`, `meeting.read`, `meeting.manage`, `evaluation.results.view`, `report.export`, `system.users.read`, `evaluation.crosscheck.request`, `evaluation.calibration.manage`, `evaluation.control.perform`, `evaluation.opinion.record` | Global (nhân viên công tác Đảng ở Văn phòng Công ty được phân công) | IV.2 (Mẫu 06, 07, 08), IV.3a (thư ký họp tập thể cấp Công ty), IV.3b (phối hợp); không rà soát danh mục (bước 1 là việc của Phòng TCCB-LĐ) |
| Cấp trực tiếp sử dụng | `evaluation.read`, `evaluation.director.review`, `report.export`, `evaluation.improvement.approve` | Global | IV.3c; Mẫu 17 |
| Cấp ủy viên | `evaluation.read`, `meeting.read`, `report.export` | Global | IV.4; Mẫu 18 |
| Cơ quan chuyên môn | `evaluation.crosscheck.respond`, `evaluation.crosscheck.confirm` | Department (phòng, đơn vị chuyên môn của ATTECH) | Mẫu 03, 18 |
| Văn phòng Đảng ủy | `evaluation.read`, `evaluation.decide`, `evaluation.external.record`, `evaluation.tasks.proxy`, `evaluation.publish`, `evaluation.reopen`, `meeting.read`, `meeting.manage`, `report.export`, `evaluation.appeal.resolve`, `evaluation.control.confirm`, `evaluation.calibration.conclude`, `evaluation.crosscheck.confirm` | Global | IV.4, IV.5; PL II III.2; Mẫu 19, 20; Mẫu 03 (cơ quan ngoài hệ thống) |
| Quản trị hệ thống (`IsProtected`) | `system.*` (gồm `system.settings.manage`, `system.templates.manage`, `system.import`), `catalog.manage` | Global | Mẫu 18 (đầu mối IT) |

Vai trò "Cơ quan chuyên môn" (mã `CO_QUAN_CHUYEN_MON`) chỉ được tạo khi CSDL chưa có vai trò mang mã đó (kể cả đã xóa); trên CSDL đã có, mã quyền mới được thêm một lần vào vai trò mặc định có sẵn và quản trị tự tạo vai trò mới qua giao diện. Vai trò quản trị hệ thống không có các quyền Mẫu 03, 19, 20.

Phạm vi `Department`/`PartyCell` trong bảng hiển thị là "Đơn vị chính quyền"/"Tổ chức Đảng" và bao trùm mọi đơn vị cấp dưới của nút được gán (mục 4.1).

Dữ liệu mẫu (khi `SeedSampleData=true`) chỉ được tạo trên CSDL chưa có tài khoản, đơn vị, kỳ nào; gán vai trò cho tài khoản mẫu theo bảng trên (xem `docs/deployment.md`). Seeder không bao giờ gán lại vai trò cho người đã có (T-46).

## 7. Hiệu năng và triển khai
- Một instance API (on-premise). Cache quyền trong bộ nhớ theo `UserId`, TTL 5 phút, **xóa ngay** khi: sửa vai trò/quyền của vai trò (xóa toàn bộ), sửa bản gán của người (xóa người đó), khóa/xóa/đổi mật khẩu (task 08). Chạy nhiều instance cần cache phân tán — ngoài phạm vi, ghi trong `docs/deployment.md`.
- Mỗi request chỉ tốn 1 lần tra cache; lỡ cache: 1 truy vấn nạp bản gán + quyền của người dùng.
