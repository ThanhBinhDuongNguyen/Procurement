export const procurementStatuses = ["Nháp", "Chờ duyệt", "Đã phát hành", "Nhận một phần", "Chờ giao bù"] as const;
export type ProcurementStatus = (typeof procurementStatuses)[number];
export type ProcurementRequest = {
  id: string; description: string; createdAt: string; itemCount: number; amount: number;
  supplier: string; department: string; requester: string; requesterInitials: string; status: ProcurementStatus;
};
