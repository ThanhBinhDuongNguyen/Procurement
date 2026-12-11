# Triển khai độc lập Procurement

## Cấu hình

- Cấp cấu hình backend qua `APP_CONFIG_ENV_FILE`, mặc định `.env.production.local` đã được bỏ qua trong Git. Khi triển khai qua công cụ quản lý container, cấp các khóa tương đương từ kho bí mật.
- Tài khoản và phạm vi ban đầu cần `OperatorAccounts__0__Username`, `OperatorAccounts__0__PasswordHash`, `OperatorAccounts__0__Roles__0=Admin`, `OperatorAccounts__0__LegalEntity`, `OperatorAccounts__0__Warehouse`. Tăng chỉ số `__0__` để bổ sung tài khoản.
- `PasswordHash` dùng định dạng ASP.NET Core Identity PasswordHasher V3. Tạo hash bằng `new PasswordHasher<string>().HashPassword(username, password)` trong một công cụ nội bộ có nhập mật khẩu ẩn. Chỉ cấp hash qua cấu hình backend.
- Đặt `APP_TLS_CERT_FILE` trỏ tới chứng chỉ backend PKCS12 trên host. Cấp `Kestrel__Certificates__Default__Password` trong cấu hình backend. Đặt reverse proxy HTTPS chuyển `/api/` tới cổng TLS backend `5411` và các tuyến khác tới frontend. Giữ nguyên host công khai khi proxy và xác minh chứng chỉ backend. Cả hai cổng bind loopback mặc định.
- Dùng một replica backend với volume bền vững `/app/data`. Lưu cùng volume cả dữ liệu và khóa phiên. Sao lưu trước khi cập nhật, và khôi phục thử vào volume riêng. Nếu sao lưu ở mức file, dừng backend trước khi sao chép toàn bộ volume để giữ nhất quán các file SQLite.

```powershell
docker compose -f docker-compose.yml -f compose.production.yaml config --quiet
docker compose -f docker-compose.yml -f compose.production.yaml up -d --build --wait
docker compose -f docker-compose.yml -f compose.production.yaml ps
```

## Nghiệm thu

Kiểm tra endpoint backend `/health` trả 200. Mở frontend qua HTTPS. Kiểm tra đăng nhập thành công với tài khoản đã cấp, đăng nhập sai bị từ chối, và dữ liệu vẫn còn sau khi khởi động lại backend.

Cấp tài khoản riêng cho người mua, phê duyệt, nhận hàng và kế toán theo quyền. Dùng màn Đăng nhập API. Tạo nhà cung cấp xác minh, xử lý yêu cầu mua, báo giá, đơn mua, nhận hàng và đối chiếu hóa đơn.

## Phần cần cấu hình thêm

Chứng từ PDF, PNG hoặc JPG được lưu cùng báo giá trong SQLite và có trong bản sao lưu dữ liệu. Gửi email nhà cung cấp và chuyển dữ liệu nhận hàng sang WMS cần cấu hình tích hợp.

Để chạy kết nối WMS, cấp `Outbox__Enabled=true`, `Outbox__H01Endpoint` trỏ tới `/internal/contracts/H01/commands` của WMS, `Outbox__BearerToken`, `Outbox__LegalEntities__0` và `Outbox__ConnectedWarehouseId`. Cấp connector riêng cho H02 với `IntegrationClients__wms__Token`, `IntegrationClients__wms__Source=WMS`, `IntegrationClients__wms__LegalEntities__0` và `IntegrationClients__wms__Warehouses__0`. Dùng token khác nhau cho hai hướng. Nghiệm thu và phê duyệt chuyển kho sang nguồn Connected theo quy trình nguồn trước khi phát hành PO mới. Worker chỉ bàn giao PO của kho được khai báo sau khi WMS là nguồn nhận hàng đã phê duyệt.

Để bật sửa hoặc hủy PO đã bàn giao, đặt thêm `Outbox__H01ChangesEndpoint` tới `/internal/contracts/H01/changes` của WMS. Triển khai bản WMS hỗ trợ tuyến này trước khi bật. Người mua gửi đề nghị từ màn PO và người duyệt độc lập xác nhận. Trạng thái `PendingWarehouse` chờ kho đối chiếu, còn `PendingWarehouseCommit` chờ kho áp dụng sau khi Procurement đã ghi thay đổi. Theo dõi phản hồi, lý do từ chối và lần gửi lại trong outbox `H01-CHANGE`. Giữ cấu hình kết nối đến khi các đề nghị đang xử lý kết thúc.
