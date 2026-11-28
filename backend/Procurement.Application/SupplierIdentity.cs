using System.Text;

namespace Procurement.Application;

public static class SupplierIdentity
{
    // Canonical identifier only; this is not a legal/tax verification decision.
    public static string NormalizeTax(string value) => new(value.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
