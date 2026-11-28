using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Procurement.Domain;
using Procurement.Infrastructure;

namespace Procurement.Tests;

public sealed class OutboxTests
{
    [Fact]
    public async Task H01_retry_preserves_payload_key_and_ack_is_not_business_applied()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new ProcurementDbContext(new DbContextOptionsBuilder<ProcurementDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var message = new OutboxMessage { LegalEntityId = "LE", ContractId = "H01", BusinessKey = "PO:2:WH", PayloadJson = "{\"correlationId\":\"corr-1\"}" };
        db.OutboxMessages.Add(message); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var handler = new Receiver(); using var client = new HttpClient(handler);
        var delivery = new OutboxDelivery(db, client);
        Assert.False(await delivery.DeliverOneAsync(new Uri("http://localhost/standin"), "test-token", new[] { "OTHER" }, default));
        Assert.True(await delivery.DeliverOneAsync(new Uri("http://localhost/standin"), "test-token", new[] { "LE" }, default));
        var first = await db.OutboxMessages.SingleAsync(); Assert.Equal("Retry", first.DeliveryStatus); Assert.Null(first.PublishedAtUtc);
        first.NextAttemptTicks = 0; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.True(await delivery.DeliverOneAsync(new Uri("http://localhost/standin"), "test-token", new[] { "LE" }, default));
        var second = await db.OutboxMessages.SingleAsync(); Assert.Equal("Acknowledged", second.DeliveryStatus); Assert.Equal(2, second.Attempts); Assert.NotNull(second.AcknowledgementJson);
        Assert.False(await delivery.DeliverOneAsync(new Uri("http://localhost/standin"), "test-token", new[] { "LE" }, default));
        Assert.Equal(handler.Payloads[0], handler.Payloads[1]); Assert.All(handler.Keys, key => Assert.Equal("PO:2:WH", key));
    }
    private sealed class Receiver : HttpMessageHandler
    {
        public List<string> Payloads { get; } = [];
        public List<string> Keys { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Payloads.Add(await request.Content!.ReadAsStringAsync(cancellationToken)); Keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            if (Payloads.Count == 1) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var ack = new { messageId = "ack-1", contractId = "H01", schemaVersion = 2, correlationId = "corr-1", processedAt = "2026-11-27T00:00:00Z", outcome = "ACCEPTED", data = new { receivingPlanId = "plan-1" } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(ack), Encoding.UTF8, "application/json") };
        }
    }
}
