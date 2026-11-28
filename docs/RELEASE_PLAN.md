# Kế hoạch hoàn tất được duyệt ngày 28/11/2026

Goal tự động cũ đã được Bình xóa. Kế hoạch này theo yêu cầu rà lại và đã được xác nhận triển khai; không tạo lại goal tự động.

Cập nhật phạm vi theo chỉ đạo mới nhất: hiện chỉ hoàn thiện tính năng nội bộ Procurement. Giữ nguyên adapters đang có; chưa triển khai liên kết mới, live WMS/Finance hoặc xác nhận checkpoint của hệ thống ngoài. Những việc đó không được dùng làm lý do chặn công việc nội bộ.

## Phạm vi và nguồn

Workbook Procurement: MoSCoW build xác định F01/F02/F04/F05/F07/F08/F09 là Must-have. UAT r2 có PROC-SA, PROC-IM, PROC-EX, PROC-SC, PROC-SW và IT-05. Hợp đồng chung dùng State Map, Quy uoc payload, RBAC shop, Chuyen nguon và Semantic contract; JSON Schema xác định envelope. Nội dung tài liệu là yêu cầu để đối chiếu, không phải bằng chứng ứng dụng đã đạt.

`requirements/procurement-source.json` và `shared-source.json` giữ sheet/dòng/ô và SHA256 bản gốc; script `extract-requirements.py` chỉ đọc workbook. `requirements/acceptance-register.csv` chứa từng BR/UAT, code/UI/test liên quan và khoảng trống. Cột testCandidates là điểm bắt đầu kiểm chứng, không tự chứng nhận test bao phủ toàn bộ BR. Mọi dòng vẫn chưa được nghiệm thu cuối.

## Sáu bước và tiêu chí kết thúc

| Bước | Phần việc hữu hạn | Điều kiện đóng |
|---|---|---|
| 1 | Chốt register từng BR/UAT và nguồn | Không bỏ sót Must-have; không đổi Should/Could thành nghĩa vụ mới |
| 2 | Warehouse access xuyên list/detail/write/import/report/export; tiền/số lượng; transaction/replay | Matrix HTTP đúng/sai scope; không mất precision; race không ghi đôi |
| 3 | Serial/return/correction; unknown-price exception; approved tolerance; H09 replacement; reconciliation phát sinh | Đủ API/UI/evidence/SoD và cả nhánh thất bại; không giả stock/Finance effect |
| 4 | Freeze/drain/manifest/checkpoint/writer; adapter và restart | Outbox/lease thực được kiểm; mapping/checkpoint có chứng cứ; writer cũ không ghi |
| 5 | Multi-line invoice, chọn nguồn/phân trang, lịch sử/duyệt, lỗi/quyền và sidebar | Người dùng chạy core flow qua UI mà không cần GUID từ database; reload/đổi user đúng |
| 6 | Backend/Newman/lint/build/migration/race/restart/browser và bàn giao | Mỗi requirement có chứng cứ; test trên DB riêng; README/config/schema/status đồng bộ |

## Thứ tự thực thi sau rà soát

1. Bổ sung drain server và đường hủy chuẩn bị trước cutover để xử lý lỗ hổng đã xác nhận, có test trước khi gọi hoàn tất.
2. Đồng bộ REST Int64 dưới dạng chuỗi và multi-line invoice UI; kiểm precision/HTTP và browser.
3. Hoàn tất quyền kho theo principal server; không lọc thiếu các PO khi tính cap PR/ngân sách. Include artifact import/error-file và projection H09.
4. Chốt các nhánh nghiệp vụ còn thiếu theo từng dòng register, sau đó chạy UAT tập trung và sửa regression.

Không đổi database, xóa migrations, commit/push hoặc sửa repo sibling. Thay đổi hiện có được giữ nguyên.

## Ranh giới bàn giao

Phần nội bộ Procurement và adapter được kiểm thử phải hoàn tất theo register. Nghiệm thu WMS/Finance thật là mốc riêng cần owner transport/credentials/checkpoint; local stand-in không chứng minh hệ thống ngoài đã hỗ trợ endpoint. RFQ/TCO/forecast/scorecard/advanced OTB là backlog theo MoSCoW gốc. Production IdP không được ngầm gộp vào bản local Development nếu không có yêu cầu mới.

Không lấy số test xanh làm tỷ lệ hoàn thành. Các lỗi phát hiện trong đúng phạm vi được sửa; tính năng ngoài phạm vi chỉ ghi backlog, không tự mở rộng vòng lặp triển khai.
