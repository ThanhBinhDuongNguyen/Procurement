using Microsoft.VisualBasic.FileIO;

namespace Procurement.Application;

public sealed record ReceiptCsvRow(int RowNumber, string[] Fields);
public static class ReceiptCsvReader
{
    public static readonly string[] Headers = ["grnId", "qcId", "poId", "poLineId", "skuId", "countedQty", "acceptedQty", "rejectedQty", "evidenceRef"];
    public static IReadOnlyList<ReceiptCsvRow> Read(string text, string[]? expectedHeaders = null)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_000_000) throw new ArgumentException("CSV rỗng hoặc vượt giới hạn.");
        using var reader = new TextFieldParser(new StringReader(text.TrimStart('\uFEFF'))) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        reader.SetDelimiters(",");
        try
        {
            var headers = reader.ReadFields();
            var schema = expectedHeaders ?? Headers;
            if (headers is null || !headers.SequenceEqual(schema)) throw new ArgumentException("Header CSV không khớp schema: " + string.Join(',', schema));
            var result = new List<ReceiptCsvRow>();
            while (!reader.EndOfData)
            {
                if (result.Count >= 10000) throw new ArgumentException("CSV vượt 10.000 dòng.");
                var fields = reader.ReadFields() ?? [];
                if (fields.Length != schema.Length) throw new ArgumentException("Số cột CSV không hợp lệ.");
                result.Add(new ReceiptCsvRow(result.Count + 2, fields));
            }
            if (result.Count == 0) throw new ArgumentException("CSV không có dữ liệu.");
            return result;
        }
        catch (MalformedLineException) { throw new ArgumentException("CSV có quoted field không hợp lệ."); }
    }
}
