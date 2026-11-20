export const orderStatuses = ["Nháp", "Chờ duyệt", "Đã phát hành", "Đã gửi NCC", "Nhận một phần", "Đã đóng"] as const;
export type OrderStatus = (typeof orderStatuses)[number];

export type PurchaseOrder = {
  id: string;
  requestId: string;
  orderDate: string;
  createdBy: string;
  description: string;
  supplier: string;
  amount: number;
  invoiced: number;
  department: string;
  status: OrderStatus;
  syncStatus: "Đã đồng bộ" | "Chờ đồng bộ";
  lineCount: number;
};
