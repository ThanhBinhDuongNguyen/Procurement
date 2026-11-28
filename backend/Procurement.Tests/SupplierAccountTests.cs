using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class SupplierAccountTests
{
    [Fact]
    public async Task Account_change_requires_independent_review_and_current_supplier_version()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var supplier = new Supplier { LegalEntityId = "LE", Code = "SUP", Name = "Test", CountryCode = "VN", TaxIdentity = "TEST", Status = SupplierStatus.Verified, PaymentAccountReference = "original" };
        db.Suppliers.Add(supplier); await db.SaveChangesAsync();
        var maker = new SuppliersController(db, new Actor("maker"));
        var checker = new SuppliersController(db, new Actor("checker"));
        Assert.IsType<OkObjectResult>(await maker.ProposeAccount(supplier.Id, new AccountProposalCommand(1, "account-a", "proposal-evidence")));
        Assert.IsType<OkObjectResult>(await maker.ProposeAccount(supplier.Id, new AccountProposalCommand(1, "account-b", "other-evidence")));
        var proposals = (await db.PaymentAccountChangeProposals.ToListAsync()).OrderBy(x => x.ProposedAtUtc).ToList();
        Assert.Equal("original", supplier.PaymentAccountReference);
        Assert.IsType<ForbidResult>(await maker.ApproveAccount(proposals[0].Id, new AccountApprovalCommand(1, "review")));
        Assert.IsType<BadRequestObjectResult>(await checker.ApproveAccount(proposals[0].Id, new AccountApprovalCommand(1, "")));
        Assert.IsType<OkObjectResult>(await checker.ApproveAccount(proposals[0].Id, new AccountApprovalCommand(1, "independent-verification")));
        Assert.IsType<ConflictObjectResult>(await checker.ApproveAccount(proposals[1].Id, new AccountApprovalCommand(1, "verification")));
        Assert.Equal("account-a", supplier.PaymentAccountReference);
        Assert.Equal(2, supplier.Version);
        Assert.Equal(1, await db.PaymentAccountChangeProposals.CountAsync(x => x.ApprovedBy != null));
    }
    private sealed class Actor(string id) : ICurrentActor
    {
        public string UserId => id;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Buyer", "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string scope) { if (!LegalEntities.Contains(scope)) throw new UnauthorizedAccessException(); }
    }
}
