# Chạy và kiểm thử Procurement

Thư mục gốc: `E:\7 Project\prototypes\01-procurement\Procurement`.
Yêu cầu: .NET SDK hỗ trợ target net10.0, .NET 10 runtime, Node/npm. Newman đã có trên máy hiện tại. Không cần SQL Server.

## Backend

Mở terminal PowerShell tại thư mục gốc. Mật khẩu dưới đây phải thay bằng mật khẩu local của bạn, không commit vào repo.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DevelopmentAccounts__admin__Password = '<mat-khau-local>'
$env:DevelopmentAccounts__admin__Roles__0 = 'Admin'
$env:DevelopmentAccounts__admin__LegalEntities__0 = 'LE-01'
$env:DevelopmentAccounts__admin__Warehouses__0 = '*'
$env:DevelopmentAccounts__buyer__Password = '<mat-khau-local>'
$env:DevelopmentAccounts__buyer__Roles__0 = 'Buyer'
$env:DevelopmentAccounts__buyer__Roles__1 = 'Requester'
$env:DevelopmentAccounts__buyer__Roles__2 = 'WarehouseQc'
$env:DevelopmentAccounts__buyer__Roles__3 = 'Ap'
$env:DevelopmentAccounts__buyer__LegalEntities__0 = 'LE-01'
$env:DevelopmentAccounts__buyer__Warehouses__0 = '*'
$env:DevelopmentAccounts__reviewer__Password = '<mat-khau-local>'
$env:DevelopmentAccounts__reviewer__Roles__0 = 'Approver'
$env:DevelopmentAccounts__reviewer__LegalEntities__0 = 'LE-01'
$env:DevelopmentAccounts__reviewer__Warehouses__0 = '*'
dotnet run --project backend/Procurement.Api
```

API/Swagger: `http://localhost:5111/swagger`. Startup áp dụng migrations, không xóa hoặc reset database. SQLite mặc định ở thư mục API; có thể đặt `ConnectionStrings__ProcurementDb` thành `Data Source=<đường dẫn tuyệt đối tới DB riêng>` để tách UAT. Không dùng database đang làm việc cho kiểm thử phá dữ liệu.

Tài khoản nhiều vai trò `buyer` ở ví dụ phục vụ kiểm thử local. Production cần tài khoản và phân tách nhiệm vụ theo tổ chức. Login Development không bật trong Production. Chưa cấu hình production identity provider.

`Warehouses__0='*'` cấp tất cả kho trong các pháp nhân đã cấp, chỉ dùng khi đúng chủ đích. Để giới hạn, thay bằng mã kho thật và thêm `Warehouses__1` nếu cần. Không khai báo quyền kho thì danh sách chứng từ theo kho rỗng và chi tiết bị chặn. Quyền kho không lấy từ body đăng nhập. Đổi cấu hình quyền làm cookie cũ mất hiệu lực, cần đăng nhập lại.

## Frontend

Tạo `frontend/.env.local` từ `frontend/.env.example`, đặt:

```dotenv
NEXT_PUBLIC_PROCUREMENT_MODE=api
PROCUREMENT_API_ORIGIN=http://localhost:5111
```

Mở terminal thứ hai:

```powershell
cd frontend
npm install
npm run dev -- --port 3211
```

Mở `http://localhost:3211`, dùng Đăng nhập API trên header. Admin vào Cấu hình tạo SKU và budget cho đúng pháp nhân/cost center/tháng need-by/tiền tệ. Buyer tạo và xác minh NCC, tạo PR và gửi duyệt. Reviewer duyệt PR. Buyer tạo PO từ PR, phát hành, nhận/QC và theo dõi giao bù. Role `Ap` ghi hóa đơn và phân bổ QC đạt tại Đối chiếu. Nút Tải danh sách đọc lại dữ liệu server.

PO/receipt có ID server trong chi tiết để chọn chứng từ nguồn; mã hiển thị và ID server khác nhau. Không dùng các mã seed `PO-1042` làm GUID API. Kho Connected chặn ghi nhận QC local; cần đăng ký WMS connector trước.

## Chạy kiểm thử

Tại thư mục gốc:

```powershell
dotnet test backend/Procurement.slnx
```

Các test tạo SQLite riêng và chạy migrations. ProcurementUatTests khởi động host HTTP, đi qua chuỗi mua hàng rồi khởi động lại host để kiểm tra persistence.

```powershell
cd frontend
npm run lint
npm run build
```

Build lấy `NEXT_PUBLIC_PROCUREMENT_MODE` và cấu hình proxy tại thời điểm build; đổi cấu hình thì build/restart lại. Build API không phải bằng chứng đã kiểm thử trình duyệt.

## Postman / Newman

Import `docs/postman/procurement.collection.json` và `local.environment.example.json`. Điền mật khẩu trong environment local riêng; không lưu secret vào mẫu. Account admin/buyer/reviewer phải được cấu hình như ví dụ server. Collection tạo dữ liệu với run ID riêng, không dọn DB.

```powershell
newman run docs/postman/procurement.collection.json -e '<environment-local-rieng.json>' --reporters 'cli,json' --reporter-json-export docs/postman/results/latest.json --bail
```

Khi chạy lại collection trong Postman, xóa collection variable `runId` để tạo bộ dữ liệu mới; giữ nguyên runId khi chủ đích kiểm tra retry. Kết quả raw có cookie/token nên được gitignore. Collection được sinh lại bằng `python scripts/build-postman.py`; file mẫu không chứa mật khẩu.

Kết quả ngày 28/11/2026: bộ mở rộng 62 requests, 70 assertions, 0 failures trên port 5131 và DB UAT riêng; xUnit 97 passing tests; lint và production API build đạt. Newman đi hết PR/duyệt/PO/nhận-bù/QC lỗi/invoice/phân bổ/duyệt độc lập/đóng PO, không tạo Finance projection. UI mới chưa được nghiệm thu trình duyệt vì quyền truy cập trình duyệt không khả dụng trong chat khi thử lại. Cookie cũ cần đăng nhập lại sau chuẩn hóa danh tính; thay cấu hình tài khoản/quyền cũng làm hủy phiên. Xem LOCAL_FEATURES_AND_UAT và IMPLEMENTATION_STATUS để biết luồng mới và giới hạn còn lại.

Mẫu file tại `docs/samples`. Import SKU cần role Admin và bước số lượng được xác nhận. Import PO cần role Buyer, NCC đã xác minh, điều khoản và mapping `poLineId` nguồn sang ID dòng PR đã duyệt (ID có trong chi tiết PR). PO nhập luôn ở trạng thái nháp; phiên bản nguồn được giữ trong raw evidence. Receipt CSV dùng được mã dòng nguồn của PO đã import.

Trong Nhập dữ liệu, có thể tải lại batch bằng ID sau restart. Nếu bổ sung hồ sơ liên quan, dùng Kiểm tra lại bản gốc để revalidate mà không sửa raw. Nếu sửa CSV/mapping, dùng Chuẩn bị bản sửa file mới: batch thay thế có liên kết và lý do, bản cũ bị khóa commit. Batch đã commit phải sửa qua workflow PO/receipt/catalog tương ứng; không ghi đè raw bằng file mới.

## Kết nối ngoài

Outbox mặc định tắt. Không cấu hình token hoặc endpoint giả để báo tích hợp thành công. H01/H02/H09/H10/H11 có schema/fixture và stand-in tests; WMS/Finance thực tế chưa được đăng ký/nghiệm thu. Các biến cấu hình, mapping và giới hạn ACK nằm trong `backend/README.md`.
