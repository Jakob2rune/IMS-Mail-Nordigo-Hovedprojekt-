using Microsoft.Data.SqlClient;
using Serilog.Events;
using System.Data;
using System.Net.Http.Json;
using System.Text.Json;

namespace Nordigo.Jobs.EmailRoutingService;

internal sealed class SubscriptionRenewal(SqlConnection connection, HttpClient graph, Func<string, Task> authenticate)
{
    internal int Renewed { get; private set; }

    public async Task<bool> RenewAsync()
    {
        var companies = new List<(int Id, string Database)>();
        using (var read = new SqlCommand("SELECT ID, DB_Name FROM dbo.tblFirma WHERE InUse = 1 AND DB_Name IS NOT NULL", connection))
        using (var reader = await read.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                companies.Add((reader.GetInt32(0), reader.GetString(1)));
        }

        var success = true;
        foreach (var company in companies)
        {
            string failure = "Failed to read Graph subscription settings.";
            try
            {

                var settings = await ReadSettingsAsync(company.Database);
                if (settings == null)
                    continue;
                failure = "Microsoft Graph authentication failed.";
                await authenticate(settings.Value.TenantId.ToString());
                failure = "Microsoft Graph subscription renewal failed.";
                var expiry = await RenewSubscriptionAsync(graph, settings.Value.SubscriptionId, DateTimeOffset.UtcNow);
                if (expiry.HasValue)
                {
                    Renewed++;
                    RoutingLog.Write(LogEventLevel.Information, "Microsoft Graph subscription renewed.", profile: company.Database, payload: new { ExpirationDateTime = expiry.Value });
                }
            }
            catch (Exception ex)
            {
                success = false;
                if (ex is ExpiredSubscriptionException)
                    RoutingLog.Write(LogEventLevel.Fatal, "Microsoft Graph subscription expired. Replacement required.", ex, company.Database);
                else
                    RoutingLog.Write(LogEventLevel.Error, failure, ex, company.Database);
            }
        }
        return success;
    }

    private async Task<(Guid TenantId, Guid SubscriptionId)?> ReadSettingsAsync(string company)
    {
        var database = "[" + company.Replace("]", "]]") + "]";
        // Separate batches so SQL Server never compiles column references for an unmigrated company.
        using (var schema = new SqlCommand("""
            SELECT COL_LENGTH(@configTable, 'EmailRoutingTenantId'),
                   COL_LENGTH(@configTable, 'EmailRoutingSubscriptionId');
            """, connection))
        {
            schema.Parameters.Add("@configTable", SqlDbType.NVarChar, 776).Value = database + ".dbo.FirmaConfig";
            using var columns = await schema.ExecuteReaderAsync();
            if (!await columns.ReadAsync() || columns.IsDBNull(0) || columns.IsDBNull(1))
                return null;
        }
        using var read = new SqlCommand($"SELECT EmailRoutingTenantId, EmailRoutingSubscriptionId FROM {database}.dbo.FirmaConfig;", connection);
        using var reader = await read.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        var tenant = reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0);
        var subscription = reader.IsDBNull(1) ? Guid.Empty : reader.GetGuid(1);

        if (await reader.ReadAsync())
            throw new InvalidOperationException("FirmaConfig is ambiguous.");

        if (subscription == Guid.Empty)
            return null;

        if (tenant == Guid.Empty)
            throw new InvalidOperationException("Subscription has no Microsoft tenant configured.");

        return (tenant, subscription);
    }

    private sealed class ExpiredSubscriptionException() : InvalidOperationException("Expired subscription requires replacement.");

    internal static async Task<DateTimeOffset?> RenewSubscriptionAsync(HttpClient graph, Guid subscriptionId, DateTimeOffset now)
    {
        var url = $"https://graph.microsoft.com/v1.0/subscriptions/{subscriptionId:D}";

        using var current = await graph.GetAsync(url);

        current.EnsureSuccessStatusCode();

        using var subscription = JsonDocument.Parse(await current.Content.ReadAsStringAsync());

        var expiry = subscription.RootElement.GetProperty("expirationDateTime").GetDateTimeOffset();
        if (expiry <= now)
            throw new ExpiredSubscriptionException();

        if (expiry >= now.AddDays(6))
            return null;

        // Stay below Graph's seven-day limit and above the six-day renewal threshold.
        using var renewed = await graph.PatchAsJsonAsync(url, new { expirationDateTime = now.AddDays(6).AddHours(23) });

        renewed.EnsureSuccessStatusCode();

        using var result = JsonDocument.Parse(await renewed.Content.ReadAsStringAsync());
        var renewedExpiry = result.RootElement.GetProperty("expirationDateTime").GetDateTimeOffset();

        if (result.RootElement.GetProperty("id").GetGuid() != subscriptionId || renewedExpiry <= now.AddDays(6))
            throw new InvalidOperationException("Unexpected subscription renewal response.");

        return renewedExpiry;
    }
}
