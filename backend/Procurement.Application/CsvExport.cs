using System.Globalization;

namespace Procurement.Application;

public static class CsvExport
{
    public static string Text(string? value)
    {
        value ??= "";
        var significant = value.TrimStart();
        if (significant.Length > 0 && "=+-@".Contains(significant[0]) || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    public static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
