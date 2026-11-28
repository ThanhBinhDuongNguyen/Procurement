# Triển khai backend .NET cho Procurement

Repo đích: E:\7 Project\prototypes\01-procurement\Procurement

## Cách làm việc bắt buộc

Bạn là kỹ sư backend thực hiện module được chỉ định trong repo hiện có của Bình. Giao tiếp bằng tiếng Việt. Trước khi viết hoặc sửa code, đọc AGENTS.md, khảo sát git status và nguồn liên quan, trình bày plan theo thứ tự, lý do, file sẽ đổi và trade-off, rồi CHỜ Bình xác nhận. Prompt này không thay thế bước duyệt plan. Sau khi được duyệt, thực hiện và kiểm tra đầy đủ phạm vi đã chốt; không dừng ở scaffold/CRUD mẫu.

Giữ nguyên mọi thay đổi có sẵn. Không reset/clean database, xóa migration, git add -A, commit, push, tạo remote hoặc sửa sibling repo. Chỉ đề xuất tách thêm repo/package nếu Bình yêu cầu. Nếu nguồn tham chiếu không truy cập được, ghi rõ phần thiếu trong plan, không tự bịa đã đọc.

## Nguồn và mẫu phải đọc

- Finance tham khảo: E:\7 Project\prototypes\06-finance\Finanace. Đọc backend/Finance.Api/Program.cs, backend/Finance.Api/Security/CurrentActor.cs, backend/Finance.Application/Imports/ImportBatchService.cs, backend/Finance.Infrastructure/Persistence/FinanceDbContext.cs, tests/Finance.Tests/FinanceApiTests.cs và docs/IMPLEMENTATION_STATUS.md.
- WMS tham khảo: E:\7 Project\prototypes\04-wms-rma\WMS - Warehouse Management System. Đọc backend/NexusOms.WmsRma.Api/Program.cs, backend/NexusOms.WmsRma.Api/Data/WmsDbContext.cs, backend/NexusOms.WmsRma.Api/Services/WmsService.cs, backend/NexusOms.WmsRma.Api/Controllers/WmsController.cs và tests/NexusOms.WmsRma.Tests/ReplenishmentFlowTests.cs.
- Yêu cầu chung: E:\7 Project\docs\NexusOMS_6_Phan_He_Build (4)\00_Pham_Vi_Build_Theo_Kenh.md; 00_Hop_dong_chung.xlsx các sheet State Map, Quy uoc payload, RBAC shop, Semantic contract, UAT r2; contracts/README.md; samples/README.md; samples/data_dictionary.csv.
- Đọc workbook riêng của module nêu bên dưới: MoSCoW build, BR, Handoff, UAT r2, Quyen so huu. Lập bảng requirement ID → endpoint/service → test → trạng thái thực tế. JSON Schema là nguồn cấu trúc envelope; workbook là nguồn ngữ nghĩa. Nếu xung đột, chỉ rõ cả hai nguồn trước khi chọn cách xử lý.
- Giao diện: E:\7 Project\design-system\README.md. Dùng các bản sao token/font/helper trong frontend repo; runtime không được phụ thuộc đường dẫn ngoài repo.

## Kiến trúc đề xuất và giới hạn sao chép

Mẫu tham khảo đang target net8.0, ASP.NET Core, EF Core SQLite, Swagger và xUnit. Kiểm tra dotnet --info và package đã có trước khi chọn phiên bản. Không tự nâng cấp toàn workspace. Mặc định đề xuất bốn project Module.Domain, Module.Application, Module.Infrastructure, Module.Api và một project test như Finance để tách quy tắc khỏi HTTP/persistence. Nếu khảo sát cho thấy một API project với các folder tương ứng như WMS đủ dùng, trình bày trade-off trong plan rồi chốt cùng Bình. Không thêm MediatR, AutoMapper, generic repository, message broker hoặc microservice framework chỉ để dựng bộ khung.

Mỗi module có database, migrations, cấu hình và seed riêng. Không reference project/DLL, import code trực tiếp hoặc truy vấn database WMS/Finance/PIM khác repo. Unique constraint phải chứa scope nghiệp vụ. Seed chỉ chạy trong môi trường được cho phép, có kiểm tra chống lặp và không ghi đè dữ liệu hiện có. Giữ tên/ID seed để nối frontend, nhưng không sao chép credential thật. Không dùng EnsureDeleted trong startup hoặc test trên DB người phát triển.

Tái sử dụng cách tách DTO/service, migration và relational test của mẫu. Cải thiện các chỗ chưa đủ: policy phân quyền rõ theo action thay vì suy role từ chuỗi URL; audit cùng transaction với thay đổi; không coi custom header là danh tính; không mặc định toàn bộ cổng Hxx đã tồn tại trong WMS/Finance.

## Hợp đồng kỹ thuật và tính đúng

1. DTO riêng, JSON camelCase, enum có giá trị wire ổn định và adapter dịch nhãn ở frontend. Không trả entity EF trực tiếp. Validation 400, chưa đăng nhập 401, sai scope/quyền 403, không thấy tài nguyên trong scope 404, xung đột version/idempotency 409; business hold theo hợp đồng có reasonCode. REST lỗi dùng ProblemDetails có code/correlationId; contract ACK phải đúng schema riêng, không ép ACK vào REST error DTO.
2. Actor, roles, legalEntity/shop/warehouse scope từ principal đã xác thực. Không tin role demo, actor/approvedBy/scope client tự gửi. Kiểm scope ở query, command, download/export và worker. Sử dụng policy theo tài nguyên. Khi cần maker/checker, cùng người không được tự duyệt.
3. Với web hiện có, đề xuất cookie auth cùng origin qua /api và proxy; cookie mỗi module có tên riêng vì cookie localhost không phân biệt theo cổng. Thiết kế CSRF thực sự cho cookie auth, CORS từ allowlist cấu hình, không AllowAnyOrigin kèm credentials. Demo account chỉ Development/test, config không chứa secret thật. Swagger không phải cơ chế phân quyền.
4. ID nguồn là chuỗi; timestamp UTC có Z và giữ riêng occurredAt/recordedAt. Contract tiền là integer amountMinor + currency, VND có đơn vị đồng; quantity contract là chuỗi decimal và domain dùng decimal. Không dùng double cho tiền. Quy định rounding/FX rõ, không cộng khác currency hoặc đoán đơn vị tiền của seed cũ; frontend number vượt safe integer phải qua adapter dạng chuỗi.
5. Command ghi có idempotency key và canonical payload hash phía server. Cùng key/cùng payload trả kết quả cũ; khác payload trả conflict. Thêm business unique keys, transaction và xử lý hai request cạnh tranh; SELECT trước INSERT một mình không đủ.
6. Optimistic concurrency bằng version do server quản lý và expectedVersion/If-Match có quy ước rõ. SQLite không có SQL Server rowversion tự tăng: dùng token/version application-managed được cập nhật nguyên tử. Không cho request thua ghi đè state mới.
7. Domain state, audit và outbox được ghi trong một transaction khi có sự kiện. Inbox unique theo nguồn/message/scope; consumer replay không tác động lần hai. BackgroundService với outbox trong SQLite là đủ cho bản đầu; retry/backoff, trạng thái lỗi và API tra cứu. Không giữ DB transaction trong lúc gọi HTTP xa. Timeout là kết quả chưa biết, phải query hoặc retry cùng key.
8. Contract Hxx schemaVersion=2, đúng kind COMMAND/EVENT theo file schema, đủ correlationId/source/target/legalEntityId và các field bắt buộc. ACCEPTED không đồng nghĩa APPLIED. Copy schema/fixture liên quan vào repo để chạy độc lập; có test ngữ nghĩa ngoài schema. Endpoint transport nội bộ là đề xuất cần chốt trong plan, không khẳng định sibling API đang hỗ trợ.
9. Import preview không ghi nghiệp vụ; server xác định checksum. Commit bám phiên bản preview, kiểm lại quyền và dữ liệu liên quan. Phân loại accepted/duplicate/rejected/pending theo module; tổng phải đối chiếu được. Correction tạo bản ghi mới tham chiếu gốc, không sửa raw evidence; không commit nửa một business aggregate nhiều dòng. CSV export trung hòa formula injection ở text, giữ amountMinor âm hợp lệ là số.
10. Standalone và Connected có single writer theo resource/scope. Cutover có freeze, drain, ID/mapping/open-work manifest, checkpoint, reconciliation, phê duyệt, khóa writer cũ và rollback guard. Không chỉ đổi một boolean ở UI. Có thể dùng adapter giả lập trong test; phải phân biệt contract-test đạt và tích hợp thật đã chạy.
11. Yêu cầu pháp lý trong workbook là input có phạm vi cần chủ nghiệp vụ xác minh, không là kết luận pháp lý đã được kiểm chứng. Dùng policy versioned cho trường bắt buộc, nội dung/consent và quyền; ghi phần chưa được xác nhận, không tự hardcode điều luật/thời điểm mới.

## Nối frontend và kiểm thử

Giữ UI NexusOMS và framework đang có. Gọi HTTP tập trung trong service/adapter; không rải fetch ở component. Có chế độ API và demo rõ ràng; lỗi API không được âm thầm hiện seed rồi báo thao tác thành công. Validation ở UI hỗ trợ người dùng nhưng server là nơi quyết định. Khi bật API, dữ liệu phải tồn tại sau reload/restart, version/conflict phải hiện đúng. Không lấy state Redux/localStorage hoặc dữ liệu role demo làm nguồn có thẩm quyền.

Chạy dotnet build, dotnet test, frontend lint/build và test trình duyệt phù hợp. Integration test dùng WebApplicationFactory và SQLite thật tạm riêng hoặc in-memory connection được giữ mở, có migrations; không thay bằng EF InMemory cho constraint/transaction. Test cả 401/403, sai scope, invalid input, replay, same-key-different-payload, stale version, cạnh tranh thực sự bằng connection/DbContext riêng và restart persistence. Fixture không chứa PII thật. Postman collection + environment mẫu không có secret phải bao phủ happy/error/duplicate/conflict; dùng Postman CLI hoặc Newman nếu có, không tuyên bố đã chạy khi chưa có log.

Bàn giao README chạy độc lập, .env.example/appsettings cấu hình an toàn, migrations/seed, OpenAPI, bảng chuyển trạng thái, ma trận quyền, requirement-to-test map và IMPLEMENTATION_STATUS. Tách rõ Implemented, Tested, Blocked, Deferred; không đánh dấu toàn bộ nghiệp vụ đạt chỉ vì build xanh. Ghi lệnh và kết quả thực tế, cách chạy lại, trạng thái kết nối thật. Trong plan đề xuất API/DTO dưới đây rồi điều chỉnh có lý do khi phát hiện code/schema khác; không coi tên endpoint gợi ý là nguồn nghiệp vụ cao hơn workbook.

## Hiện trạng và mục tiêu module

Repo được phép sửa: E:\7 Project\prototypes\01-procurement\Procurement. Frontend là Next.js 16/React/TypeScript, backend đang trống. Đọc frontend/src/features/procurement/types, data, components, app/procurement, app/store.ts và providers.tsx. Các thao tác đang dùng seed/useState/Redux; không coi thông báo thành công mock là nghiệp vụ đã được lưu.

Workbook riêng: E:\7 Project\docs\NexusOMS_6_Phan_He_Build (4)\01_Procurement.xlsx, đặc biệt BR PROC, MoSCoW build, UAT r2. Mục tiêu bản đầu: PROC-F01/F02/F04/F05/F07/F08/F09 và các luồng vận hành import, exception, access, source switch tối thiểu theo UAT. RFQ/TCO, forecast, scorecard và OTB nâng cao thuộc Should/Could: lập backlog, không tự mở rộng toàn bộ chỉ vì đã có tab demo.

Đề xuất namespace Procurement.*; API /api/procurement; backend localhost 5111, frontend đang được xem ở 3211. Đây là cấu hình đề xuất, kiểm tra cổng thật trước khi chạy. Không đổi các đường dẫn frontend hiện hữu.

## Entity và workflow cần thực hiện

- Supplier, supplier version/verification/blocking và PaymentAccountChangeProposal với maker/checker; code và tax identity chuẩn hóa theo pháp nhân/quốc gia, không chỉ unique theo tên.
- PurchaseRequest/Line và immutable approval revision; Requester, Buyer, Approver, Warehouse/QC, AP, Admin là vai trò nghiệp vụ gợi ý, phải lập matrix theo workbook. Creator không được duyệt cuối yêu cầu của mình.
- BudgetPolicy, BudgetCommitment và approval decision. Khóa scope legalEntity/costCenter/period/currency. Kiểm phần còn lại gồm cam kết chưa tất toán ngay transaction ghi, không chỉ kiểm lúc mở màn hình. Hủy chỉ giải phóng phần chưa thực hiện. Có demand/group reference để phát hiện/chặn chia PR né cấp duyệt theo policy; không bịa một heuristic rồi tuyên bố đầy đủ.
- PurchaseOrder/Line với revision, issue decision và các lượng approved/ordered/count/accepted/rejected/returned/open phân biệt. Giữ code PO/PR seed; primary ID và code hiển thị có adapter rõ.
- Receipt/QCLine/Serial và evidence reference; SupplierInvoice/Line, ReceiptInvoiceAllocation, MatchCase, ReplacementClaim, SupplierReturn, CreditNoteReference.
- ImportBatch/Row, ExceptionCase/Activity, SourceAuthority/Checkpoint, Audit, Inbox/Outbox và idempotency record theo nhu cầu thực sự của luồng.

Mã trạng thái API ổn định, nhãn tiếng Việt map ở frontend. State machine PR/PO/Receipt riêng, có expectedVersion, reason/evidence cho reject/cancel/amend/short-close. Không dùng một field status để đại diện cả PO đã đặt, đã đếm, QC đạt và đã thanh toán.

## Quy tắc server và ranh giới authority

- PROC-BR001–010: supplier/SKU/UOM hợp lệ; qty dương và đúng bước đơn vị; PR đủ cost center, need date, dòng và giá/currency hoặc ngoại lệ được duyệt; reject/resubmit tạo revision.
- PROC-BR016–025: duyệt theo tổng cam kết, SoD và budget atomic; PO chỉ issue với supplier đang active/verified và nguồn đã duyệt; tổng đặt từ PR không vượt lượng approved; thay đổi giá/qty/vendor/điều khoản trọng yếu phải duyệt lại.
- PROC-BR031–035: receipt tham chiếu dòng PO còn mở; kiểm dung sai; accepted + rejected không vượt counted, serial đủ/hợp lệ khi required. Tác động GRN/QC một lần, correction tham chiếu gốc. Không dùng counted thay accepted để giảm nghĩa vụ NCC.
- PROC-BR036–045: không tái dùng phần GRN đã phân bổ invoice; không trùng hóa đơn theo vendor/pháp nhân/định danh; lệch ngoài dung sai HOLD; ứng trước theo điều khoản/phê duyệt; PO đóng khi lượng mở được xử lý và không còn case chặn. Supplier return có receipt gốc, qty lũy kế không vượt đủ điều kiện; không trừ stock chỉ vì đã tạo phiếu trả.
- Procurement quản lý cam kết và chứng từ mua, không tự post journal, trả tiền, xác nhận bank hoặc sửa stock WMS. Standalone có thể ghi nhận receipt/QC với evidence theo quyền để theo dõi nghĩa vụ; không tạo thêm một Inventory Authority ngầm. Connected nhận chứng cứ vật lý/QC từ owner WMS.
- Quyết định đối soát Finance H10/H11 là projection/evidence theo version. Matching local có thể tính eligible/variance và HOLD để làm bằng chứng, nhưng không tự tuyên bố Finance đã áp dụng hoặc nghĩa vụ tiền đã tất toán.

## API gợi ý và nối màn hình

GET/POST suppliers; GET/PATCH suppliers/{id}; POST suppliers/{id}/verify, /block, /payment-account-proposals và proposal/{id}/approve.
GET/POST requests; GET/PATCH requests/{id}; POST requests/{id}/submit, /approve, /reject, /cancel.
GET/POST orders; GET/PATCH orders/{id}; POST orders/{id}/issue, /amend, /cancel-open, /close.
GET/POST receipts; GET receipts/{id}; POST receipts/{id}/qc-confirm, /corrections. Lệnh xác nhận phải kiểm actor/source mode, không cho client gán trực tiếp Accepted.
GET/POST invoices; GET match-cases; POST matching/preview; GET/POST claims, supplier-returns; chỉ các command được quyền mới đổi state.
GET/POST imports/preview; POST imports/{id}/commit; GET imports/{id}/rows và error-file; GET/POST exceptions cùng transition có evidence; GET reports/summary, reports/export; GET/POST policies và source-mode proposal/review theo quyền.

Đề xuất pagination/filter theo trạng thái/date/supplier/scope; giữ DTO adapter cho PurchaseOrder, Receipt, ProcurementRequest, LineItem hiện có. Tách server IDs và display codes trong route adapter. Tạo HTTP layer tập trung; Redux giữ UI/draft/cache, không là database. Nối đủ create/detail/approval/receipt/matching/claim/import core, cùng loading/error/conflict/permission states. Tab Should chưa có API phải hiển thị đúng giới hạn, không giả lưu vào server.

## Handoff và integration

H01 PurchaseOrderIssued outbound: kind COMMAND, key nghiệp vụ poId + poVersion + warehouseId, ghi outbox cùng issue. H01 receiver không được lộ expected qty/giá trên blind-count view.
H02 GoodsReceiptQCConfirmed inbound EVENT: grnId + qcId, quantity invariant và correction; duplicate không giảm open qty lần hai.
H10 MatchDecision và H11 VendorAdjustmentOutcome inbound EVENT: kiểm schema/status/scope/version, không cấn trùng credit note, APPLIED có approval và nghĩa vụ còn mở.

H09 ReturnQCDisposition inbound EVENT có thể mở/cập nhật vendor claim theo ranh giới chung: khi defectParty là NCC phải có vendorId/poLineId và evidence; thiếu thì giữ case chờ, không tự debit hay sửa stock.

Đọc đúng request/response schemas H01/H02/H09/H10/H11, viết consumer/producer + inbox/outbox và test fixture. Hai backend mẫu chưa chắc có route nhận/gửi tương ứng: triển khai adapter có hợp đồng rõ và test stand-in; không sửa sibling repo hoặc giả báo tích hợp thật hoàn tất.

## Test nghiệm thu cụ thể

1. PROC-SA/IT-05: PO100, counted98, accepted96 → nghĩa vụ4; receipt bù accepted2 → còn2; replay cả GRN/QC không đổi lần nữa. Qty lỗi không tự thành đạt.
2. Hai approver cùng chốt PR trên budget hạn chế không được double reserve; hai request PO dùng cùng PR line không vượt approvedQty. Dùng hai DbContext/connection thật.
3. Self-approval, supplier chưa xác minh/bị khóa, invoice trùng, tái dùng GRN allocation, over-receipt/return đều bị server chặn, không có partial write.
4. PROC-IM: preview không mutation; file valid/invalid/duplicate cho kết quả đối chiếu được; replay same key trả cũ, khác payload conflict.
5. PROC-EX: gửi ticket chưa phải verified outcome, vẫn WaitingExternal. PROC-SC chặn cross-scope cả list/detail/export. PROC-SW giữ ID/open claims, khóa writer cũ và không nhân đôi receipt.
6. Trình duyệt: tạo PR → gửi/duyệt khác actor → issue PO → nhận/QC → nghĩa vụ/claim cập nhật từ API; reload vẫn còn; lỗi/conflict hiển thị thật. Xác minh UI giữ theme và bố cục desktop/mobile.

Trước khi bắt đầu code hãy trả plan có bảng tính năng bản đầu/backlog, entity/state diagram gọn, ma trận quyền, API/DTO dự kiến, migration/seed và test theo các ID trên, rồi chờ Bình xác nhận.
