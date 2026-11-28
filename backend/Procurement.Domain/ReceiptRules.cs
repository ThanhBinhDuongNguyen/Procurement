namespace Procurement.Domain;

public static class ReceiptRules
{
    public static void Validate(PurchaseOrder order, IReadOnlyList<(Guid LineId, decimal Counted, decimal Accepted, decimal Rejected, string? Evidence)> lines)
    {
        if (order.Status is not (OrderStatus.Issued or OrderStatus.Open or OrderStatus.PartiallyReceived)) throw new ArgumentException("PO chưa phát hành hoặc đã đóng.");
        if (lines.Count == 0 || lines.Select(x => x.LineId).Distinct().Count() != lines.Count) throw new ArgumentException("Receipt phải có dòng PO duy nhất.");
        foreach (var input in lines)
        {
            if (input.Counted <= 0 || input.Accepted < 0 || input.Rejected < 0 || input.Accepted + input.Rejected > input.Counted || string.IsNullOrWhiteSpace(input.Evidence)) throw new ArgumentException("Số lượng QC hoặc evidence không hợp lệ.");
            var line = order.Lines.SingleOrDefault(x => x.Id == input.LineId);
            if (line is null || line.NetAcceptedQuantity + input.Accepted > line.EffectiveOrderedQuantity) throw new ArgumentException("Nhận vượt nghĩa vụ PO.");
        }
    }
}
