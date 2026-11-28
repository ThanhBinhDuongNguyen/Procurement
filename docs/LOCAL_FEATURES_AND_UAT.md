# Tính năng nội bộ Procurement và cách kiểm tra

Phạm vi hiện tại theo Bình: hoàn thiện Procurement trước; chưa triển khai liên kết hệ thống khác. Giữ các ranh giới hiện có: không ghi tồn kho, không trả tiền và không dựng quyết định Finance giả.

## Quyền kho

Server cấu hình `DevelopmentAccounts__<user>__Warehouses__0=<warehouseId>`; `*` là quyền toàn bộ kho trong pháp nhân đã cấp, không vượt pháp nhân. Không khai báo nghĩa là không được xem chứng từ theo kho. Role Admin không tự bỏ qua giới hạn kho.

PO, receipt, invoice, amendment/cancellation/advance history, claim/return, mapped vendor defects, source metadata và report được lọc trước khi trả dữ liệu. Lệnh ngoài kho trả 404 hoặc 403 theo loại truy cập. Report chọn kho không có quyền trả 403; export không chọn kho chỉ xuất phần được cấp. Ngoại lệ tham chiếu chứng từ theo quyền chứng từ, không chỉ theo người sở hữu. Ngoại lệ chưa gắn chứng từ chỉ hiển thị cho owner hoặc người có quyền toàn kho. Artifact import kiểm lại quyền theo từng dòng khi đọc metadata/raw/error-file/commit/revalidate; chứng cứ chưa mapping chỉ người tạo hoặc người có toàn quyền kho được đọc. Source-switch manifest chứa dữ liệu toàn pháp nhân được ẩn với người bị giới hạn kho; chuyển nguồn giữ yêu cầu quyền toàn kho. Không mở thêm chức năng tích hợp.

Phép tính cap PR/ngân sách vẫn tính cả PO ở kho khác. Giới hạn giao diện không được biến thành cách đặt vượt tổng PR.

`WarehouseScopeTests` kiểm tra HTTP hai kho cùng pháp nhân, body giả mạo quyền, tài khoản không có kho, list/detail/export, lệnh ghi, import artifacts và cap PR xuyên kho.

## PR chưa có giá

Giá 0 là chưa xác định. PR cần `unknownPriceReason` để gửi duyệt. Người lập không được tự chấp nhận lý do.

`POST /api/procurement/requests/{id}/accept-price-exception` nhận `expectedVersion`, `evidenceReference`; cần Approver khác người lập. Lưu quyết định bất biến gắn revision đã trình, chuyển sang `PriceClarification`. Không giữ ngân sách 0 và không tạo quyền đặt PO. Người lập sửa giá đã xác nhận, gửi phiên bản mới và trải qua duyệt ngân sách thông thường. Bản trình và quyết định cũ giữ nguyên.

UI: Yêu cầu mua → lý do chưa xác định giá → gửi duyệt → người khác chấp nhận lý do → người lập xác nhận giá → trình và duyệt lại. `UnknownPriceTests` kiểm SoD, version, evidence, ngân sách và lịch sử.

## QC lỗi

Receipt gốc vẫn giữ nguyên counted/accepted/rejected. `GET/POST /api/procurement/receipts/{id}/defect-dispositions` xem/ghi hồ sơ bổ sung. POST cần WarehouseQc, đúng kho, `expectedOrderVersion`, `receiptLineId`, `reasonCode`, `disposition` (`Quarantine` hoặc `ReturnToSupplier`) và bằng chứng xử lý.

Quarantine là bằng chứng ghi nhận cách ly cục bộ. ReturnToSupplier là hướng xử lý, chưa phải giao trả. Đóng PO bị chặn khi còn lượng lỗi chưa phân loại, hoặc đã chọn trả nhưng chưa ghi nhận giao trả thực tế. Dòng bị correction thay thế không dùng hồ sơ cũ để xác nhận bản mới. Các hồ sơ phân loại bất biến; không chỉnh số tồn. UI: Phiếu nhận → chọn phiếu → Nguyên nhân và xử lý QC lỗi. `ReceiptDefectTests` kiểm cả hai hướng và điều kiện đóng PO.

## Dung sai đối chiếu giá

`GET/POST /api/procurement/policies/matching-tolerance`. POST cần Approver và đúng pháp nhân, gồm currency, expectedPolicyVersion, unitPriceBasisPoints, invoiceVarianceMinor dạng chuỗi và evidenceReference. Mỗi lần phê duyệt tạo phiên bản bất biến. 100 basis point = 1%; mặc định dung sai 0.

Local matching kiểm đồng thời chênh lệch từng đơn giá theo basis points và tổng chênh lệch tuyệt đối của hóa đơn theo hạn mức minor. Phân bổ lượng phải đủ và không vượt QC đạt đủ điều kiện. Returned/superseded QC vẫn HOLD. Mỗi assessment lưu policy/version và kết quả tại thời điểm đánh giá. Policy mới không sửa lịch sử. Đây là bằng chứng nội bộ, không phải kết quả Finance.

UI: Cấu hình → Dung sai đối chiếu nội bộ; Hóa đơn & đối chiếu hiển thị policy và mức chênh lệch. `MatchingToleranceTests` kiểm currency, cap đơn giá/tổng, thay policy và returned allocation.

### Duyệt nội bộ để đóng PO Standalone

Sau phân bổ đủ lượng QC, Ap lưu đánh giá MATCHED. Người Approver khác cả người lập hóa đơn lẫn người lập đánh giá dùng `POST /invoices/{invoiceId}/assessments/{assessmentId}/approve-local` với expectedVersion của hóa đơn và evidenceReference. Server kiểm lại kết quả/policy/phiên bản và yêu cầu đánh giá mới nếu có correction hoặc trả phần QC đạt sau lần đánh giá.

Quyết định bất biến này cho phép đóng hồ sơ Procurement Standalone khi các điều kiện lượng, ngoại lệ, ứng trước và QC lỗi đều đã đạt. Nếu đã nhận quyết định Finance, luồng nội bộ không được ghi đè; Finance HOLD vẫn chặn đóng. Không tạo Finance projection, journal hoặc thanh toán. Giao diện Lịch sử đánh giá hiển thị riêng người duyệt và bằng chứng. Đăng nhập có danh tính chuẩn từ cấu hình server, nên đổi chữ hoa/thường tên đăng nhập không lách kiểm tra tự duyệt. Cookie trước chuẩn hóa cần đăng nhập lại.

`LocalMatchApprovalTests` kiểm hai nhánh độc lập/Finance HOLD. Bộ Newman hiện có 62 request, 70 assertion, đã đi tới PO Closed sau duyệt độc lập và xác nhận financeStatus vẫn null.

Dung sai nhận hàng vượt lượng PO vẫn bằng 0; chưa có quy trình duyệt bổ sung lượng/cam kết để nhận vượt. Không dùng dung sai matching giá để nới số lượng receipt hoặc cap PR.

## Nhà cung cấp

Chuẩn hóa mã thuế bằng Unicode NFKC, giữ chữ/số, bỏ dấu trình bày và viết hoa; kiểm trùng trong pháp nhân/quốc gia, kể cả dữ liệu cũ còn cách trình bày khác. Đây là chuẩn hóa định danh, không phải xác nhận pháp lý. Trường hợp trùng vẫn bị giữ; chưa có quy trình phê duyệt tái sử dụng mã thuế.

Tạo/xác minh/khóa/duyệt tài khoản ghi bản chụp bất biến cùng phiên bản và audit. `GET /suppliers/{id}/history` yêu cầu Buyer/Approver/Admin đúng pháp nhân. UI: Nhà cung cấp → Chi tiết → Lịch sử hồ sơ NCC. Không dựng lại lịch sử cho hồ sơ cũ trước khi có tính năng. `SupplierHistoryTests` kiểm chuẩn hóa, trùng định dạng và bất biến.

## Chọn chứng từ

Receipt entry, nguồn giao bù/trả và phân bổ hóa đơn dùng bộ chọn PO/receipt thay nhập GUID. PO tìm theo mã trên server và phân trang; receipt lọc theo PO đang chọn và phân trang. Hóa đơn hỗ trợ nhiều dòng và gửi amountMinor nguyên chuỗi. Một số màn hình nâng cao vẫn còn thao tác bằng ID, tiếp tục nằm trong bảng nghiệm thu.

## Kiểm tra cuối

Chạy `dotnet test backend/Procurement.slnx`, frontend `npm run lint` và `npm run build`. Newman chạy trên DB .uat riêng, có cấu hình quyền kho như RUN_AND_TEST. Raw report chứa token nên gitignore. Browser UAT cho nhóm tính năng mới vẫn cần chạy khi có quyền truy cập trình duyệt; build/test HTTP không thay browser acceptance.
