export type ReceiptStatus = "Nháp" | "Chờ QC" | "Đã xác nhận" | "Nhận một phần";

export type Receipt = {
  id: string;
  poId: string;
  supplier: string;
  receiptDate: string;
  createdAt: string;
  createdBy: string;
  quantity: number;
  status: ReceiptStatus;
  syncStatus: "Đã đồng bộ" | "Chờ đồng bộ";
  packingNumber: string;
  department: string;
  shippingDate: string;
};
