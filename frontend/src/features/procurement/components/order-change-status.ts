export const orderChangeStatus: Readonly<Record<string, string>> = {
  PendingApproval: "Chờ duyệt",
  PendingWarehouse: "Chờ WMS đối chiếu",
  PendingWarehouseCommit: "Chờ WMS áp dụng",
  WarehouseRejected: "Không thể áp dụng tại kho",
  Approved: "Đã duyệt",
  Rejected: "Từ chối duyệt",
};
