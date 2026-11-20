import type { PurchaseOrder } from "../types/order";

export const purchaseOrders: PurchaseOrder[] = [
  { id: "PO-1042", requestId: "PR-201", orderDate: "05 thg 11, 2026", createdBy: "Nguyễn Bình", description: "Bổ sung vật tư đóng gói tháng 11", supplier: "Bao Bì Việt", amount: 20_800_000, invoiced: 0, department: "Vận hành", status: "Nhận một phần", syncStatus: "Đã đồng bộ", lineCount: 4 },
  { id: "PO-1041", requestId: "PR-200", orderDate: "03 thg 11, 2026", createdBy: "Thanh Hà", description: "Nhập bổ sung SKU GT-01", supplier: "NCC Gia Thành", amount: 20_000_000, invoiced: 0, department: "Kinh doanh", status: "Đã gửi NCC", syncStatus: "Đã đồng bộ", lineCount: 1 },
  { id: "PO-1040", requestId: "PR-197", orderDate: "31 thg 10, 2026", createdBy: "Ngọc Linh", description: "Mua đồng phục kho đợt 4", supplier: "May Việt Nam", amount: 15_400_000, invoiced: 5_000_000, department: "Nhân sự", status: "Đã phát hành", syncStatus: "Đã đồng bộ", lineCount: 5 },
  { id: "PO-1039", requestId: "PR-196", orderDate: "30 thg 10, 2026", createdBy: "Minh Anh", description: "Bổ sung thùng carton size M", supplier: "Bao Bì Việt", amount: 6_720_000, invoiced: 0, department: "Vận hành", status: "Nháp", syncStatus: "Chờ đồng bộ", lineCount: 2 },
  { id: "PO-1038", requestId: "PR-195", orderDate: "29 thg 10, 2026", createdBy: "Bảo Trân", description: "Vật tư văn phòng quý IV", supplier: "Văn phòng phẩm 247", amount: 3_250_000, invoiced: 0, department: "Tài chính", status: "Chờ duyệt", syncStatus: "Chờ đồng bộ", lineCount: 6 },
  { id: "PO-1037", requestId: "PR-194", orderDate: "28 thg 10, 2026", createdBy: "Hải Đăng", description: "Mua thiết bị quét mã vạch", supplier: "Thiết bị An Phát", amount: 8_950_000, invoiced: 8_950_000, department: "Kho vận", status: "Đã đóng", syncStatus: "Đã đồng bộ", lineCount: 3 },
];
