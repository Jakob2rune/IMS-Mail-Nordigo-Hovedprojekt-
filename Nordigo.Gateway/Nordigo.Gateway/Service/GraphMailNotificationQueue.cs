using Nordigo.Gateway.Configurations;
using System.Data;
using System.Data.SqlClient;
using Config = Nordigo.GlobalConfigurationManager.ConfigurationManager;

namespace Nordigo.Gateway.Service;

public static class GraphMailNotificationQueue
{
    public static async Task<GraphMailNotificationSettings?> ReadSettingsAsync(int companyId, CancellationToken cancellationToken)
    {
        using var connection = new SqlConnection(Config.Instance.GetConnectionString("Faelles"));
        await connection.OpenAsync(cancellationToken);
        string company;
        using (var registryCommand = new SqlCommand("""
            SELECT DB_Name FROM dbo.tblFirma
            WHERE ID = @companyId AND InUse = 1;
            """, connection))
        {
            registryCommand.Parameters.Add("@companyId", SqlDbType.Int).Value = companyId;
            var result = await registryCommand.ExecuteScalarAsync(cancellationToken);
            if (result is not string databaseName) return null;
            company = databaseName;
        }

        var database = "[" + company.Replace("]", "]]") + "]";
        using var command = new SqlCommand($"""
            SELECT EmailRoutingTenantId, EmailRoutingMailboxId,
                EmailRoutingSubscriptionId, EmailRoutingClientState
            FROM {database}.dbo.FirmaConfig;
            """, connection);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Routing company configuration is missing.");
        var settings = new GraphMailNotificationSettings
        {
            Company = company,
            TenantId = reader.IsDBNull(0) ? string.Empty : reader.GetGuid(0).ToString(),
            MailboxId = reader.IsDBNull(1) ? string.Empty : reader.GetGuid(1).ToString(),
            SubscriptionId = reader.IsDBNull(2) ? string.Empty : reader.GetGuid(2).ToString(),
            ClientState = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
        };
        if (await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Routing company configuration is ambiguous.");
        return settings;
    }

    public static async Task EnqueueAsync(GraphMailNotificationSettings settings, string messageId, CancellationToken cancellationToken)
    {
        var company = "[" + settings.Company.Replace("]", "]]") + "]";
        using var connection = new SqlConnection(Config.Instance.GetConnectionString("Faelles"));
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        using var command = new SqlCommand($"""
            SET ARITHABORT ON;
            DECLARE @profile int = (SELECT ID FROM dbo.tblFirma WHERE DB_Name = @company AND InUse = 1);
            IF @profile IS NULL THROW 50000, 'Configured company is missing or inactive.', 1;
            DECLARE @id bigint;
            SELECT @id = Id FROM {company}.dbo.EmailRoutingMessage WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenant AND MailboxId = @mailbox
              AND GraphMessageIdHash = HASHBYTES('SHA2_256', CONVERT(varbinary(max), @message));
            IF @id IS NULL
            BEGIN
                INSERT {company}.dbo.EmailRoutingMessage (TenantId, MailboxId, GraphMessageId, Direction)
                VALUES (@tenant, @mailbox, @message, 'unknown');
                SET @id = SCOPE_IDENTITY();
                INSERT dbo.EventQueue (ProfileId, EventType, Data, ProcessingDate)
                VALUES (@profile, 90, CONVERT(nvarchar(200), @id), GETDATE());
            END;
            """, connection, transaction);
        command.Parameters.Add("@company", SqlDbType.VarChar, 100).Value = settings.Company;
        command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = Guid.Parse(settings.TenantId);
        command.Parameters.Add("@mailbox", SqlDbType.UniqueIdentifier).Value = Guid.Parse(settings.MailboxId);
        command.Parameters.Add("@message", SqlDbType.NVarChar, -1).Value = messageId;
        await command.ExecuteNonQueryAsync(cancellationToken);
        transaction.Commit();
    }
}
