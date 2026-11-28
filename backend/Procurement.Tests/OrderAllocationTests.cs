using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class OrderAllocationTests
{
    [Fact]
    public async Task PO_cannot_exceed_approved_request_or_change_approved_price()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var supplier = new Supplier { LegalEntityId = "LE", Code = "S", Name = "Supplier", CountryCode = "VN", TaxIdentity = "T", Status = SupplierStatus.Verified };
        var request = new PurchaseRequest { LegalEntityId = "LE", Code = "PR", CostCenter = "CC", Currency = "VND", CreatedBy = "requester", Status = RequestStatus.Approved };
        var line = new PurchaseRequestLine { PurchaseRequestId = request.Id, SkuId = "SKU", Uom = "EA", RequestedQuantity = 100, EstimatedUnitPriceMinor = 10 };
        request.Lines.Add(line); db.Suppliers.Add(supplier); db.PurchaseRequests.Add(request); await db.SaveChangesAsync();
        var controller = new OrdersController(db, new Buyer()) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        CreateOrder Command(string code, decimal quantity, long price = 10) => new("LE", code, supplier.Id, "WH", "VND", new[] { new CreateOrderLine("SKU", "EA", quantity, price, line.Id) });
        Assert.IsType<ConflictObjectResult>(await controller.Create(Command("PO-price", 10, 11)));
        Assert.IsType<CreatedResult>(await controller.Create(Command("PO-1", 60)));
        Assert.IsType<ConflictObjectResult>(await controller.Create(Command("PO-over", 41)));
        Assert.IsType<CreatedResult>(await controller.Create(Command("PO-2", 40)));
        Assert.Equal(2, await db.PurchaseOrders.CountAsync());
        Assert.Equal(100m, (await db.PurchaseOrderLines.ToListAsync()).Sum(x => x.OrderedQuantity));
    }
    private sealed class Buyer : ICurrentActor
    {
        public string UserId => "buyer";
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
