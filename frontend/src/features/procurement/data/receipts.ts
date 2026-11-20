import type { Receipt } from "../types/receipt";

export const receipts: Receipt[] = [
  { id: "GRN-30001156", poId: "PO-1042", supplier: "Bao Bì Việt", receiptDate: "05 thg 11, 2026", createdAt: "05 thg 11, 2026", createdBy: "Nguyễn Bình", quantity: 100, status: "Nhận một phần", syncStatus: "Đã đồng bộ", packingNumber: "PK-342324", department: "Vận hành", shippingDate: "04 thg 11, 2026" },
  { id: "GRN-30001155", poId: "PO-1041", supplier: "NCC Gia Thành", receiptDate: "03 thg 11, 2026", createdAt: "03 thg 11, 2026", createdBy: "Thanh Hà", quantity: 50, status: "Chờ QC", syncStatus: "Đã đồng bộ", packingNumber: "PK-342322", department: "Kinh doanh", shippingDate: "02 thg 11, 2026" },
  { id: "GRN-30001154", poId: "PO-1040", supplier: "May Việt Nam", receiptDate: "01 thg 11, 2026", createdAt: "01 thg 11, 2026", createdBy: "Ngọc Linh", quantity: 80, status: "Đã xác nhận", syncStatus: "Đã đồng bộ", packingNumber: "PK-342319", department: "Nhân sự", shippingDate: "31 thg 10, 2026" },
  { id: "GRN-30001153", poId: "PO-1039", supplier: "Bao Bì Việt", receiptDate: "30 thg 10, 2026", createdAt: "30 thg 10, 2026", createdBy: "Minh Anh", quantity: 40, status: "Nháp", syncStatus: "Chờ đồng bộ", packingNumber: "PK-342300", department: "Vận hành", shippingDate: "29 thg 10, 2026" },
];
