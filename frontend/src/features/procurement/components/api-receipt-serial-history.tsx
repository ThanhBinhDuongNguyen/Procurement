import type { ReceiptDetail } from "@/lib/procurement-api/receipt-queries";

export function ApiReceiptSerialHistory({ receipt }: { receipt: ReceiptDetail }) {
  return <details className="mt-5 rounded-xl border border-line bg-white p-5">
    <summary className="cursor-pointer font-bold">Lịch sử serial và lượng đã trả</summary>
    <p className="mt-3 text-sm text-muted">Bản ghi gốc được giữ nguyên. Serial đã trả hoặc đã thay thế vẫn có bằng chứng; chỉ serial đang hiệu lực bị khóa trùng khi nhận hàng.</p>
    {receipt.lines.map(line => <section key={line.id} className="mt-4 rounded-lg bg-slate-50 p-4 text-sm">
      <h3 className="font-semibold">{line.skuId}{line.superseded ? " · Phiếu gốc đã được thay thế" : ""}</h3>
      <p className="mt-2">Đã trả từ QC đạt: {line.returnedAcceptedQty} · Đã trả từ QC lỗi: {line.returnedRejectedQty} · QC đạt còn đủ điều kiện: {line.eligibleAcceptedQty}</p>
      <p className="mt-2 break-all">Serial đang hiệu lực: {line.activeSerials.join(", ") || "Không có"}</p>
      {line.serialHistory.map(serial => <div key={serial.id} className="mt-3 border-t border-line pt-3">
        <p className="break-all font-medium">{serial.value} · {serial.isActive ? "Đang hiệu lực" : serial.disposition?.supplierReturnId ? "Đã giao trả" : "Đã thay thế qua correction"}</p>
        {serial.disposition && <><p className="mt-1 break-all">{serial.disposition.supplierReturnId ? "Phiếu giao trả" : "Hồ sơ correction"}: {serial.disposition.supplierReturnId ?? serial.disposition.receiptCorrectionId}</p><p className="mt-1 break-all text-muted">{serial.disposition.evidenceReference} · {serial.disposition.recordedBy} · {new Date(serial.disposition.recordedAtUtc).toLocaleString("vi-VN")}</p></>}
      </div>)}
    </section>)}
  </details>;
}
