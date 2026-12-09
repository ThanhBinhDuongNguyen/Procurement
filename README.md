## Chay local voi du lieu demo

Xem [LOCAL-DEMO.md](LOCAL-DEMO.md). Chay `START-LOCAL.cmd` de mo FE/BE voi dung cong va nap demo mot lan.

# Procurement prototype

Prototype Procurement: Next.js/React/TypeScript frontend và ASP.NET Core 8/EF Core SQLite backend.

- [Chạy và kiểm thử](docs/RUN_AND_TEST.md)
- [Trạng thái triển khai và phần còn thiếu](docs/IMPLEMENTATION_STATUS.md)
- [Quyền và chuyển trạng thái](docs/WORKFLOW_AND_ACCESS.md)
- [Hợp đồng và cấu hình backend](backend/README.md)

Chế độ `demo` dùng dữ liệu mẫu. Chế độ `api` dùng dữ liệu SQLite qua HTTP, không thay lỗi API bằng thành công giả.

## Chạy bằng container

Chạy `docker compose up --build` từ thư mục gốc. Frontend ở `http://127.0.0.1:3211`, API ở `http://127.0.0.1:5111`, SQLite nằm trong volume `procurement-data`. Đặt các biến `DevelopmentAccounts__...` trong `.env.procurement.local` ở thư mục gốc để Compose nạp riêng vào container backend. Dùng các tên biến và quyền kho trong [hướng dẫn chạy](docs/RUN_AND_TEST.md). File này được Git bỏ qua.
