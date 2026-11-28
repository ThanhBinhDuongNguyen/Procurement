# H09: mapping bổ sung và ghi có

Luồng này dùng dữ liệu thực từ API. Các endpoint adapter dưới đây cần được WMS/Finance đăng ký trước khi nghiệm thu tích hợp thật.

## Mapping từ WMS

1. `POST /internal/contracts/H09/events` giữ nguyên schema v2. Sự kiện lỗi NCC thiếu `vendorId`/`poLineId` được lưu `WaitingEvidence` và mở ngoại lệ `WAITING_VENDOR_MAPPING`.
2. Adapter bổ sung: `POST /internal/contracts/H09/cases/{caseId}/mapping`, body gồm `expectedOrderVersion`, `purchaseOrderLineId`, `vendorId`, `evidenceReference`.
3. Chỉ bearer WMS đã gửi sự kiện gốc được bổ sung mapping. Pháp nhân, kho, NCC, SKU, source authority Connected/WMS và version PO đều được kiểm tra. Kho bị thu hồi không được replay mapping cũ.
4. Tổng lượng đã gắn hồ sơ không vượt lượng QC đạt của dòng PO. Mapping đã có không được thay thế. Cùng command trả lại kết quả cũ, khác command trả 409.
5. Sự kiện gốc, status gốc, payload và thời điểm nguồn giữ nguyên. Mapping là bản ghi bất biến riêng; PO tăng version và được mở lại nếu trước đó đã đóng. Ngoại lệ mapping chuyển `PendingClosure`, tham chiếu đúng mapping để người duyệt độc lập kiểm tra.

Mapping chưa chứng minh NCC đã hoàn thành nghĩa vụ. PO còn bị chặn đóng khi hồ sơ lỗi còn mở.

## Ghi có từ Finance

H11 có thể dùng ID hồ sơ H09 đã mapping làm `sourceCaseId`. Chứng từ payable phải thuộc hóa đơn đúng PO/NCC/currency và hóa đơn phải có dòng PO tương ứng. Giữ các điều kiện H11 hiện có: phải có APPROVED trước APPLIED, không vượt phần phải trả, không tái dùng memo hoặc thay thông tin memo.

Tổng APPLIED gắn hồ sơ không vượt `quantity × unitPriceMinor` của dòng nguồn. Ghi có một phần chưa đóng hồ sơ. Chỉ khi đã ghi có đủ và tất cả ngoại lệ của hồ sơ được duyệt đóng, projection mới là `ResolvedByCredit`. Procurement không phát sinh thanh toán, journal hay điều chỉnh tồn kho.

`GET /api/procurement/vendor-defects?legalEntityId=...` trả bằng chứng gốc, mapping, PO/kho, lượng, nghĩa vụ/ghi có dưới dạng chuỗi, memo và ngoại lệ liên quan. Trang **Giao bù NCC → Hồ sơ lỗi nhà cung cấp từ WMS** hiển thị projection này. Trạng thái projection không sửa status sự kiện nguồn.

## Bằng chứng kiểm tra

`VendorDefectMappingTests` kiểm tra HTTP: nguồn khác/Finance/sai kho/version/NCC, quyền kho bị thu hồi, replay, nguyên trạng payload, cap lượng kể cả hồ sơ đã mapping, ghi có từng phần/vượt nghĩa vụ, checker và điều kiện đóng PO. Test migration nâng từ `ImportCorrectionChain` sang migration mapping bảo toàn hồ sơ H09 cũ.

Browser production đã hiển thị hồ sơ ghi có đủ, hai memo, ngoại lệ Closed và hồ sơ khác chờ mapping; console error/warn không có bản ghi trong luồng kiểm tra.

## Phần còn mở

- Nhánh thay thế hàng cho H09 cần liên kết receipt/return/serial và thời điểm nguồn đủ để chứng minh hàng thay thế; hiện chưa coi receipt cũ là bằng chứng hoàn thành.
- Sự kiện chưa mapping vẫn là ngoại lệ chờ nguồn, chưa thể suy ra nó thuộc PO nào. Mapping sai hoặc lượng không phù hợp cần nguồn đối soát; không có nút đóng giả hồ sơ.
- Chưa nghiệm thu các adapter này với WMS/Finance thật.
