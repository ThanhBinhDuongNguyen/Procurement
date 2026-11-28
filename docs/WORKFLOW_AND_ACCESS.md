# Quyền và trạng thái triển khai

Danh tính, role và legalEntity đều lấy từ principal server. Role wire là `Ap` (phân biệt chữ hoa/thường), `WarehouseQc`, `Requester`, `Buyer`, `Approver`, `Admin`. Dropdown demo không có hiệu lực với API.

Quyền kho cũng lấy từ principal server, không mặc định mở nếu thiếu. Grant `*` chỉ cho toàn bộ kho trong pháp nhân đã được cấp; Admin vẫn chịu giới hạn kho. Lịch sử, raw/error-file import, report/export và lệnh ghi đều kiểm scope. Các phép tính cap PR/budget tính toàn bộ nghĩa vụ liên quan để không vượt cam kết qua kho khác. Xem LOCAL_FEATURES_AND_UAT.md.

Lệnh nội bộ mới: chấp nhận lý do chưa có giá cần Approver độc lập; phê duyệt policy dung sai matching cần Approver; ghi nhận nguyên nhân/cách ly/trả QC lỗi cần WarehouseQc đúng kho; lịch sử snapshot NCC cần Buyer/Approver/Admin đúng pháp nhân. Tất cả dùng version/evidence, cookie CSRF và Idempotency-Key theo quy tắc chung.

| Lệnh | Role | Ràng buộc thêm |
|---|---|---|
| Supplier create/verify/block | Buyer hoặc Admin | Đúng pháp nhân, expectedVersion ở transition |
| Đề xuất / duyệt tài khoản NCC | Buyer/Admin / Approver/Admin | Người duyệt khác maker, supplier version không đổi |
| PR create/edit/submit | Requester hoặc Buyer | Edit/submit chỉ owner; catalog hợp lệ |
| PR approve/reject | Approver | Không tự duyệt, expectedVersion, ngân sách đủ |
| PR cancel | Requester hoặc Buyer | Owner hoặc Buyer; chỉ release phần chưa thực hiện |
| PO create/issue/close | Buyer | PR approved, NCC verified, lượng nguồn đủ; close cần invoice match và không còn case chặn |
| Receipt local / import | WarehouseQc | Standalone writer, QC/evidence/serial hợp lệ |
| Invoice / allocation | Ap | Cùng PO; không vượt lượng hóa đơn hoặc QC đạt chưa phân bổ |
| Claim / ETA | Buyer | Nghĩa vụ còn mở, version và evidence |
| Return proposal | Buyer hoặc WarehouseQc | Có receipt gốc, không vượt lượng đủ điều kiện, không sửa tồn |
| Exception create | Buyer, Ap hoặc Admin | Owner, evidence, mã lý do, tham chiếu |
| Exception transition | Buyer, Ap, Approver hoặc Admin | Evidence; đóng cần kết quả xác minh và checker độc lập |
| Exception assign | Admin | ExpectedVersion, owner, due date và evidence |
| Catalog / budget / initialize source / cutover prepare | Admin | Scope pháp nhân; source phải theo từng kho |
| Cutover approve | Approver | Khác maker, đầy đủ drain/reconcile, manifest không đổi |
| List/detail/report/export | Người đã đăng nhập | Query lọc legalEntity từ principal; không suy quyền từ đường dẫn |
| H02/H09 | WMS connector | Bearer riêng, source/legalEntity/warehouse, schema và source authority |
| H10/H11 / payable evidence | FIN connector | Bearer riêng, source/legalEntity, version, mapping, caps |

HTTP ghi `/api/procurement` yêu cầu CSRF cho cookie và `Idempotency-Key`. Cùng key/payload trả lại kết quả cũ; khác payload trả 409. `expectedVersion` thất bại phải tải lại dữ liệu trước khi quyết định lại. Không tự gửi lại bằng key mới khi chưa biết command trước đã thành công hay chưa.

| Aggregate | Chuyển trạng thái đã có |
|---|---|
| Supplier | Draft → Verified → Blocked |
| PR | Draft → Submitted → Approved; Submitted → Rejected → edit/resubmit; cancel có kiểm release |
| PO | Draft → Issued → PartiallyReceived/Open → Closed khi đủ điều kiện |
| Receipt | QC command hợp lệ → QcConfirmed; replay không phát sinh chứng từ mới |
| Exception | Open → WaitingExternal hoặc PendingClosure → Closed qua checker |
| Source switch | Standalone → Frozen → Drained → Reconciled → Approved/Connected WMS |
| Outbox | Pending/Retry → leased attempt → Acknowledged hoặc Rejected/DeadLetter |

Đã có amendment/cancel-open duyệt độc lập, correction receipt liên kết bản gốc, ghi nhận giao trả Standalone và phân bổ lại invoice có audit. Các nhánh Connected, correction/return có serial và đối soát chứng từ đã trả vẫn giữ chờ đúng proof/tracking tương ứng. Không suy ra thao tác đã được áp dụng chỉ từ enum hoặc nút demo.

Ứng trước cần allowsAdvance và điều khoản PO, proposal riêng, checker khác maker và tier duyệt theo snapshot PR. Số đã chi/đã cấn trừ/đóng authorization là projection chỉ từ FIN bearer adapter. Duyệt đề nghị không tạo thanh toán; PO chưa thể đóng/hủy nếu còn phần ứng trước chưa cấn trừ hoặc authorization mở.

Import phân quyền theo kind: Sku → Admin; PurchaseOrder → Buyer; Receipt → WarehouseQc. Correction batch phải có quyền với cả loại dữ liệu gốc và bản sửa, scope đúng và expectedVersion. Raw evidence không được sửa/xóa. Chỉ batch Previewed đang hiệu lực được commit; Superseded không được ghi nghiệp vụ. Batch đã commit phải dùng correction workflow nghiệp vụ.

ACCEPTED/Acknowledged không phải APPLIED. Local MATCHED không thay thế quyết định Finance, không phát sinh thanh toán/journal.

H09 thiếu mapping có luồng bổ sung bằng chứng từ đúng WMS connector gốc, kiểm kho và source authority. Bản gốc bất biến; PO đã đóng được mở lại khi nhận hồ sơ hợp lệ. Ghi có H11 gắn đúng hồ sơ/PO/invoice có cap và chỉ giải quyết nghĩa vụ khi đủ giá trị cùng kiểm duyệt ngoại lệ độc lập. Xem [H09_MAPPING_AND_CREDIT.md](H09_MAPPING_AND_CREDIT.md).

Cookie phát triển có dấu phiên gắn cấu hình tài khoản server. Thay role, pháp nhân, kho, mật khẩu hoặc vô hiệu tài khoản làm phiên cũ bị từ chối ở request kế tiếp và phải đăng nhập lại. Cookie cũ trước thay đổi này cũng cần đăng nhập lại. Đây là cơ chế tài khoản local Development, chưa thay thế production IdP.
