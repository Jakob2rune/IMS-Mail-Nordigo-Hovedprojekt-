using Microsoft.Data.SqlClient;
using Serilog.Events;

namespace Nordigo.Jobs.EmailRoutingService;

public sealed class RoutingQueue(
    SqlConnection connection, 
    HttpClient graph, 
    HttpClient webservices,
    string clientId, 
    string clientSecret, 
    string appId, 
    string? fromAddress)
{
    private string? authenticatedTenant;

    internal Dictionary<int, int> Events { get; } = new() { [90] = 0, [91] = 0 };
    internal int SubscriptionsRenewed { get; private set; }
    internal int DeferredOrSkipped { get; private set; }
    internal int Failed { get; private set; }

    public async Task<bool> ProcessAsync()
    {
        var renewal = new SubscriptionRenewal(connection, graph, AuthenticateAsync);
        var failed = !await renewal.RenewAsync();
        SubscriptionsRenewed = renewal.Renewed;
        for (var i = 0; i < 1000; i++)
        {
            using var transaction = connection.BeginTransaction();
            var item = await ReadNextAsync(transaction);
            if (item == null)
                break;

            var processor = new RoutingEventProcessor(connection, graph, webservices,
                AuthenticateAsync, appId, fromAddress, item);
            try
            {
                var processed = await processor.ProcessAsync(transaction);
                if (transaction.Connection != null)
                    transaction.Commit();
                if (processed)
                    Events[item.Type]++;
                else
                    DeferredOrSkipped++;
            }
            catch (Exception ex)
            {
                Failed++;
                failed = true;
                try
                {
                    if (transaction.Connection != null)
                        transaction.Rollback();
                    if (!await processor.HandleFailureAsync(ex))
                        return false;
                }
                catch (Exception recoveryError)
                {
                    RoutingLog.Write(LogEventLevel.Fatal, "Failed to recover routing event. Stopping for review.", recoveryError, item: item,
                        payload: new { EventType = item.Type, OriginalFailure = ex.GetType().Name });
                    return false;
                }
            }
        }
        return !failed;
    }

    private async Task<RoutingEvent?> ReadNextAsync(SqlTransaction transaction)
    {
        using var read = new SqlCommand("""
            SELECT TOP (1) eq.Id, eq.EventType, eq.Data, f.DB_Name
            FROM dbo.EventQueue eq WITH (UPDLOCK, READPAST, ROWLOCK)
            JOIN dbo.tblFirma f ON f.ID = eq.ProfileId
            WHERE eq.EventType IN (90, 91) AND eq.ProcessingDate <= GETDATE() AND f.InUse = 1
            ORDER BY eq.Id
            """, connection, transaction);
        using var reader = await read.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;
        return new RoutingEvent(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3));
    }

    private async Task AuthenticateAsync(string tenant)
    {
        if (authenticatedTenant == tenant)
            return;
        await Program.AuthenticateAsync(graph, tenant, clientId, clientSecret);
        authenticatedTenant = tenant;
    }
}

internal sealed record RoutingEvent(int Id, int Type, string Data, string Company);
