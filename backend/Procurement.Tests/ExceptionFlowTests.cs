using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Controllers;
using Procurement.Application;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class ExceptionFlowTests
{
    [Fact]
    public async Task PROC_EX_requires_outcome_and_independent_review()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options;
        await using var db = new ProcurementDbContext(options);
        await db.Database.MigrateAsync();
        var item = new ExceptionCase { LegalEntityId = "LE", Owner = "maker", ReferenceId = "INV1", ReasonCode = "QTY" };
        db.ExceptionCases.Add(item); await db.SaveChangesAsync();
        var maker = new ExceptionsController(db, new Actor("maker"));
        var checker = new ExceptionsController(db, new Actor("checker"));
        Assert.IsType<ConflictObjectResult>(await checker.ApproveClosure(item.Id, new Transition(1, "ticket", true, "outcome")));
        Assert.IsType<OkObjectResult>(await maker.WaitExternal(item.Id, new Transition(1, "ticket", false)));
        Assert.IsType<UnprocessableEntityObjectResult>(await maker.RequestClosure(item.Id, new Transition(2, "ticket", false)));
        Assert.Equal(ExceptionStatus.WaitingExternal, item.Status);
        Assert.IsType<OkObjectResult>(await maker.RequestClosure(item.Id, new Transition(2, "credit-note", true, "verified-credit1")));
        Assert.IsType<ForbidResult>(await maker.ApproveClosure(item.Id, new Transition(3, "review", true, "verified-credit1")));
        Assert.IsType<ConflictObjectResult>(await checker.ApproveClosure(item.Id, new Transition(3, "review", true, "different")));
        Assert.IsType<OkObjectResult>(await checker.ApproveClosure(item.Id, new Transition(3, "review", true, "verified-credit1")));
        Assert.Equal(ExceptionStatus.Closed, item.Status);
        Assert.Equal(3, await db.ExceptionActivities.CountAsync());
        Assert.Equal(3, await db.AuditEvents.CountAsync());
    }

    private sealed class Actor(string name) : ICurrentActor
    {
        public string UserId => name;
        public IReadOnlySet<string> Roles => new HashSet<string> { "Approver" };
        public IReadOnlySet<string> Warehouses => new HashSet<string> { "*" };
        public IReadOnlySet<string> LegalEntities => new HashSet<string> { "LE" };
        public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException(); }
        public void RequireLegalEntity(string id) { if (!LegalEntities.Contains(id)) throw new UnauthorizedAccessException(); }
    }
}
