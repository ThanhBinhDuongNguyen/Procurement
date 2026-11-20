import type { ProcurementRequest } from "../types/procurement";

export const procurementRequests: ProcurementRequest[] = [
  { id: "PO-1042", description: "Bổ sung vật tư đóng gói tháng 11", createdAt: "05 thg 11, 2026", itemCount: 4, amount: 20_800_000, supplier: "Bao Bì Việt", department: "Vận hành", requester: "Minh Anh", requesterInitials: "MA", status: "Nhận một phần" },
  { id: "PR-201", description: "Đề nghị mua nhãn nhiệt kho HCM", createdAt: "04 thg 11, 2026", itemCount: 2, amount: 4_560_000, supplier: "", department: "Kho vận", requester: "Quang Huy", requesterInitials: "QH", status: "Chờ duyệt" },
  { id: "PO-1041", description: "Nhập bổ sung SKU GT-01", createdAt: "03 thg 11, 2026", itemCount: 1, amount: 20_000_000, supplier: "NCC Gia Thành", department: "Kinh doanh", requester: "Thanh Hà", requesterInitials: "TH", status: "Chờ giao bù" },
  { id: "PR-200", description: "Mua thiết bị quét mã vạch", createdAt: "02 thg 11, 2026", itemCount: 3, amount: 8_950_000, supplier: "Thiết bị An Phát", department: "Kho vận", requester: "Hải Đăng", requesterInitials: "HĐ", status: "Đã phát hành" },
  { id: "PR-199", description: "Bổ sung thùng carton size M", createdAt: "01 thg 11, 2026", itemCount: 2, amount: 6_720_000, supplier: "", department: "Vận hành", requester: "Minh Anh", requesterInitials: "MA", status: "Nháp" },
  { id: "PO-1040", description: "Mua đồng phục kho đợt 4", createdAt: "31 thg 10, 2026", itemCount: 5, amount: 15_400_000, supplier: "May Việt Nam", department: "Nhân sự", requester: "Ngọc Linh", requesterInitials: "NL", status: "Đã phát hành" },
  { id: "PR-198", description: "Vật tư văn phòng quý IV", createdAt: "30 thg 10, 2026", itemCount: 6, amount: 3_250_000, supplier: "Văn phòng phẩm 247", department: "Tài chính", requester: "Bảo Trân", requesterInitials: "BT", status: "Nháp" },
];
