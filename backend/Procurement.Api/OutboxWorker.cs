using Procurement.Infrastructure;

namespace Procurement.Api;

public sealed class OutboxWorker(IServiceScopeFactory scopes, IConfiguration configuration, IHttpClientFactory clients, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("Outbox:Enabled")) return;
        var address = configuration["Outbox:H01Endpoint"];
        var token = configuration["Outbox:BearerToken"];
        var entities = configuration.GetSection("Outbox:LegalEntities").Get<string[]>() ?? [];
        var connectedWarehouse = configuration["Outbox:ConnectedWarehouseId"];
        var changesEndpoint = ConnectedPurchaseOrders.Endpoint(configuration);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) || string.IsNullOrWhiteSpace(token) || entities.Length == 0 || (endpoint.Scheme != "https" && !(endpoint.Scheme == "http" && endpoint.IsLoopback))) throw new InvalidOperationException("Outbox endpoint/token/legal entities are required.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ProcurementDbContext>();
                await new OutboxDelivery(db, clients.CreateClient("contracts")).DeliverOneAsync(endpoint, token, entities, stoppingToken, connectedWarehouse);
                if (changesEndpoint is not null && !string.IsNullOrWhiteSpace(connectedWarehouse))
                    await new WarehouseChangeDelivery(db, clients.CreateClient("contracts")).DeliverOneAsync(
                        changesEndpoint, token, entities, connectedWarehouse, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "Outbox delivery failed; retry on next tick."); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
