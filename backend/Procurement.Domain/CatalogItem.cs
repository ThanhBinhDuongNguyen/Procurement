namespace Procurement.Domain;

public sealed class CatalogItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string LegalEntityId { get; init; }
    public required string SkuId { get; init; }
    public required string Name { get; set; }
    public required string Uom { get; init; }
    public decimal QuantityStep { get; init; }
    public bool Purchasable { get; set; } = true;
    public bool SerialRequired { get; init; }
    public int Version { get; set; } = 1;

    public bool Accepts(string uom, decimal quantity) => Purchasable && Uom == uom && QuantityStep > 0 && quantity > 0 && quantity % QuantityStep == 0;
}
