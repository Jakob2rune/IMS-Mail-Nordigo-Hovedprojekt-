using Microsoft.Data.SqlClient;
using Serilog.Events;
using System.Data;
using System.Net.Http.Json;
using System.Text.Json;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Nordigo.Jobs.EmailRoutingService;

internal sealed class RoutingEventProcessor(SqlConnection connection, HttpClient graph, HttpClient webservices,
    Func<string, Task> authenticate, string appId, string? fromAddress, RoutingEvent item)
{
    private readonly int queueId = item.Id;
    private readonly string company = item.Company;
    private readonly string database = "[" + item.Company.Replace("]", "]]") + "]";
    private long messageRecordId;
    private bool sendStarted;
    private bool submissionRejected;
    private bool duplicateMail;
    private string? direction;
    private Guid tenantId;
    private Guid mailboxId;
    private string sharedAddress = string.Empty;
    private string tenant => tenantId.ToString();
    private string mailbox => mailboxId.ToString();
    private MailNotification notification = null!;
    private string? json;
    private Guid? requestId;
    private int? outgoingEmailId;
    private long? pendingId;
    private bool previouslyRequested;
    private string url = string.Empty;

    public async Task<bool> ProcessAsync(SqlTransaction transaction)
    {
        if (!long.TryParse(item.Data, out messageRecordId) || messageRecordId <= 0)
            throw new RoutingHoldException("Queue Data must contain an EmailRoutingMessage ID.");
        await LoadMailboxAsync(transaction);
        await LoadMessageAsync(transaction);
        url = Program.MessageUrl(notification, tenant, mailbox);
        if (item.Type == 90)
            await FetchEmailAsync(transaction);
        else if (!await DeliverEmailAsync(transaction))
            return false;
        return true;
    }

    private sealed class MailboxConfigurationException() : InvalidOperationException("Shared mailbox configuration is missing or invalid.");

    private async Task LoadMailboxAsync(SqlTransaction transaction)
    {
        using var getSettings = new SqlCommand($"""
            SELECT EmailRoutingTenantId, EmailRoutingMailboxId, EmailRoutingMailboxAddress
            FROM {database}.dbo.FirmaConfig;
            """, connection, transaction);
        using (var reader = await getSettings.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync())
            {
                throw new InvalidOperationException("FirmaConfig is missing.");
            }
            tenantId = reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0);
            mailboxId = reader.IsDBNull(1) ? Guid.Empty : reader.GetGuid(1);
            sharedAddress = reader.IsDBNull(2) ? string.Empty : reader.GetString(2).Trim();
            if (await reader.ReadAsync())
            {
                throw new InvalidOperationException("FirmaConfig is ambiguous.");
            }
        }
        if (!RoutingRules.IsMailboxConfigured(tenantId, mailboxId, sharedAddress))
        {
            throw new MailboxConfigurationException();
        }
    }

    private async Task LoadMessageAsync(SqlTransaction transaction)
    {
        using var getMessage = new SqlCommand($"""
            SELECT TenantId, MailboxId, GraphMessageId, MessageJson, CorrelationId, EmailId,
                (SELECT COUNT(*) FROM {database}.dbo.EmailProcessingLog
                 WHERE EmailRoutingMessageId = @id AND EventType = 'SendRequested')
            FROM {database}.dbo.EmailRoutingMessage WHERE Id = @id
            """, connection, transaction);
        getMessage.Parameters.Add("@id", SqlDbType.BigInt).Value = messageRecordId;
        using (var reader = await getMessage.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync())
            {
                throw new RoutingHoldException("Routing message not found.");
            }
            notification = new(reader.GetGuid(0).ToString(), reader.GetGuid(1).ToString(), reader.GetString(2));
            json = reader.IsDBNull(3) ? null : reader.GetString(3);
            requestId = reader.IsDBNull(4) ? null : reader.GetGuid(4);
            outgoingEmailId = reader.IsDBNull(5) ? null : reader.GetInt32(5);
            previouslyRequested = reader.GetInt32(6) > 0;
        }
    }

    private async Task FetchEmailAsync(SqlTransaction transaction)
    {
        await authenticate(tenant);
        using var response = await graph.GetAsync(url);
        response.EnsureSuccessStatusCode();
        var email = await response.Content.ReadFromJsonAsync<GraphMailMessage>();
        if (email?.Id != notification.MessageId)
        {
            throw new InvalidOperationException("Unexpected Graph message.");
        }
        using var save = new SqlCommand($"""
            SET ARITHABORT ON;
            UPDATE {database}.dbo.EmailRoutingMessage
            SET MessageJson = @json, MailboxAddress = @address, GraphConversationId = @conversation,
                CorrelationId = COALESCE(CorrelationId, NEWID()),
                InternetMessageId = @internetId, ReceivedAt = @received,
                InReplyTo = @inReplyTo, ReferencesHeader = @references WHERE Id = @id;
            UPDATE dbo.EventQueue SET EventType = 91 WHERE Id = @queueId;
            """, connection, transaction);
        save.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(email);
        save.Parameters.Add("@address", SqlDbType.NVarChar, 320).Value = sharedAddress;
        save.Parameters.Add("@conversation", SqlDbType.NVarChar, -1).Value = (object?)email.ConversationId ?? DBNull.Value;
        save.Parameters.Add("@internetId", SqlDbType.NVarChar, -1).Value = (object?)email.InternetMessageId ?? DBNull.Value;
        save.Parameters.Add("@received", SqlDbType.DateTime2).Value = (object?)email.ReceivedDateTime?.UtcDateTime ?? DBNull.Value;
        save.Parameters.Add("@inReplyTo", SqlDbType.NVarChar, -1).Value = (object?)email.InternetMessageHeaders?
            .FirstOrDefault(h => string.Equals(h.Name, "In-Reply-To", StringComparison.OrdinalIgnoreCase))?.Value ?? DBNull.Value;
        save.Parameters.Add("@references", SqlDbType.NVarChar, -1).Value = (object?)email.InternetMessageHeaders?
            .FirstOrDefault(h => string.Equals(h.Name, "References", StringComparison.OrdinalIgnoreCase))?.Value ?? DBNull.Value;
        save.Parameters.Add("@id", SqlDbType.BigInt).Value = messageRecordId;
        save.Parameters.Add("@queueId", SqlDbType.Int).Value = queueId;
        await save.ExecuteNonQueryAsync();
    }

    private async Task<bool> DeliverEmailAsync(SqlTransaction transaction)
    {
        if (outgoingEmailId.HasValue)
        {
            using var remove = new SqlCommand("DELETE dbo.EventQueue WHERE Id = @id", connection, transaction);
            remove.Parameters.Add("@id", SqlDbType.Int).Value = queueId;
            await remove.ExecuteNonQueryAsync();
            return false;
        }
        if (!requestId.HasValue)
        {
            // Persist the request ID before HTTP so a crash cannot generate a second send request.
            using var assign = new SqlCommand($"SET ARITHABORT ON; UPDATE {database}.dbo.EmailRoutingMessage SET CorrelationId = COALESCE(CorrelationId, NEWID()) WHERE Id = @id", connection, transaction);
            assign.Parameters.Add("@id", SqlDbType.BigInt).Value = messageRecordId;
            await assign.ExecuteNonQueryAsync();
            return false;
        }
        var reference = "EmailRouting:" + requestId.Value.ToString("D");
        outgoingEmailId = await FindSubmittedEmailAsync(transaction, reference);
        if (!outgoingEmailId.HasValue)
        {
            if (previouslyRequested)
            {
                throw new RoutingHoldException("An earlier email submission is unresolved; verify it before sending again.");
            }
            await RouteAndSendAsync(reference, transaction);
            if (duplicateMail)
                return false;
        }
        await CompleteAsync(reference, transaction);
        return true;
    }

    private async Task RouteAndSendAsync(string reference, SqlTransaction transaction)
    {
        var email = JsonSerializer.Deserialize<GraphMailMessage>(json ?? "null")
            ?? throw new RoutingHoldException("Fetched email is missing.");
        if (await TryRouteStoredEmailAsync(email, reference, transaction))
            return;
        var route = RoutingRules.GetRoute(email, sharedAddress);
        var recipient = await FindRecipientAsync(route.CustomerNumber, route.AgentId, transaction);
        var (destination, deliveryReason) = await ResolveConversationAsync(email, recipient, transaction);
        await PrepareAndSendAsync(email, recipient, destination, route.ReplyTo, deliveryReason, reference, transaction);
    }

    private async Task RemoveDuplicateMailAsync(SqlTransaction transaction)
    {
        using SqlCommand duplicate = new("DELETE dbo.EventQueue WHERE Id=@queue", connection, transaction);
        duplicate.Parameters.AddWithValue("@queue", queueId);
        await duplicate.ExecuteNonQueryAsync();
        duplicateMail = true;
    }

    private async Task<bool> TryRouteStoredEmailAsync(GraphMailMessage email, string reference, SqlTransaction transaction)
    {
        using SqlCommand installed = new("SELECT CASE WHEN COL_LENGTH(@message,'MailAction') IS NOT NULL AND COL_LENGTH(@message,'SourceRoutingMessageId') IS NOT NULL AND COL_LENGTH(@message,'DeliveryMessageId') IS NOT NULL THEN 1 ELSE 0 END", connection, transaction);
        installed.Parameters.AddWithValue("@message", database + ".dbo.EmailRoutingMessage");
        if (Convert.ToInt32(await installed.ExecuteScalarAsync()) == 0)
            return false;
        string sender = email.From?.EmailAddress?.Address?.Trim() ?? string.Empty;
        using SqlCommand duplicate = new($"""
            SELECT TOP(1) m.EmailId FROM {database}.dbo.EmailRoutingMessage m WITH (UPDLOCK,HOLDLOCK)
            WHERE m.Id<>@id AND m.InternetMessageId COLLATE Latin1_General_100_BIN2=@internet AND m.TenantId=@tenant AND m.MailboxId=@mailbox
                AND (m.EmailId IS NOT NULL OR EXISTS(SELECT 1 FROM {database}.dbo.EmailProcessingLog l WHERE l.EmailRoutingMessageId=m.Id AND l.EventType='SendRequested'))
            """, connection, transaction);
        duplicate.Parameters.AddWithValue("@id", messageRecordId);
        duplicate.Parameters.AddWithValue("@internet", (object?)email.InternetMessageId ?? DBNull.Value);
        duplicate.Parameters.AddWithValue("@tenant", tenantId);
        duplicate.Parameters.AddWithValue("@mailbox", mailboxId);
        object? duplicateEmail = await duplicate.ExecuteScalarAsync();
        if (duplicateEmail == DBNull.Value)
            throw new RoutingHoldException("An earlier submission of this message is unresolved.");
        if (duplicateEmail is not null)
        {
            await RemoveDuplicateMailAsync(transaction);
            return true;
        }
        Guid? pendingConversation = null;
        string? action = null;
        long? sourceId = null;
        Guid? conversation = null;
        string? parentId = null;
        string references = string.Empty;
        MailAddress mailbox = new(sharedAddress);
        RoutingRecipient? owner = null;
        List<(string Address, string Role)> destinations = [];
        Match submission = Regex.Match(email.InternetMessageId ?? "", @"\A<IMSMail\.([a-fA-F0-9]{32})@[^<>\s@]+>\z", RegexOptions.None, TimeSpan.FromSeconds(1));
        if (submission.Success)
        {
            string? pendingRecipientType;
            long? pendingRecipientId;
            using SqlCommand original = new($"""
                SELECT e.MailTo AS [To], e.Cc, e.Bcc, e.MailFrom, e.Subject, e.Body, e.IsSentDateTime, e.ErrorMessage,
                    p.MailAction, p.SourceRoutingMessageId, p.ConversationId, p.TenantId, p.MailboxId, p.Id AS PendingId,
                    c.RecipientType, c.RecipientId
                FROM {database}.dbo.Email e
                LEFT JOIN {database}.dbo.EmailRoutingMessage p ON p.EmailId = e.Id AND p.Direction IN ('pending','failed')
                LEFT JOIN {database}.dbo.EmailConversation c ON c.Id = p.ConversationId
                WHERE e.SystemRef=@ref
                """, connection, transaction);
            original.Parameters.AddWithValue("@ref", "IMSMail:" + Guid.ParseExact(submission.Groups[1].Value, "N").ToString("D"));
            using (SqlDataReader reader = await original.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync())
                    throw new RoutingHoldException("The IMS Mail submission is unavailable.");
                foreach (string role in new[] { "To", "Cc", "Bcc" })
                {
                    string addresses = reader[role] as string ?? "";
                    foreach (string alias in addresses.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        destinations.Add((alias, role));
                }
                sender = (string)reader["MailFrom"];
                email.Subject = (string)reader["Subject"];
                email.Body = new GraphMessageBody { ContentType = "html", Content = reader["Body"] as string ?? "" };
                action = reader["MailAction"] as string;
                sourceId = reader["SourceRoutingMessageId"] as long?;
                pendingConversation = reader["ConversationId"] as Guid?;
                pendingRecipientType = reader["RecipientType"] as string;
                pendingRecipientId = reader["RecipientId"] as long?;
                long? pending = reader["PendingId"] as long?;
                if (pending.HasValue && (reader["TenantId"] as Guid? != tenantId || reader["MailboxId"] as Guid? != mailboxId))
                    throw new RoutingHoldException("The mail action belongs to a different mailbox.");
                if (reader["IsSentDateTime"] is DBNull)
                {
                    if (string.IsNullOrWhiteSpace(reader["ErrorMessage"] as string))
                        throw new InvalidOperationException("The IMS Mail submission has not finished yet.");
                    throw new RoutingHoldException("The IMS Mail submission failed.");
                }
                if (await reader.ReadAsync())
                    throw new RoutingHoldException("The IMS Mail submission is ambiguous.");
                pendingId = pending;
            }
            for (int index = 0; index < destinations.Count; index++)
            {
                RoutingRecipient resolved = await ResolveMailAliasAsync(destinations[index].Address, transaction);
                owner ??= resolved;
                destinations[index] = (resolved.Address, destinations[index].Role);
            }
            if ((action is not null || sourceId.HasValue) && (action is not ("reply" or "replyAll" or "forward") || sourceId is not > 0))
                throw new RoutingHoldException("The IMS Mail action is incomplete.");

            if (pendingConversation.HasValue && action is not ("reply" or "replyAll"))
            {
                if (owner is null || owner.Id != pendingRecipientId || !string.Equals(owner.Type, pendingRecipientType, StringComparison.OrdinalIgnoreCase))
                    throw new RoutingHoldException("The pending conversation recipient no longer matches the routed address.");
                conversation = pendingConversation;
            }
        }
        else
        {
            string? replyAddress = RoutingRules.FindReplyAddress(email, mailbox);
            string? inReplyTo = email.InternetMessageHeaders?
                .FirstOrDefault(header => header.Name?.Equals("In-Reply-To", StringComparison.OrdinalIgnoreCase) == true)?.Value?.Trim();
            if (string.IsNullOrEmpty(inReplyTo))
                return false;

            bool cleanReply = replyAddress is null && (email.ToRecipients ?? []).Concat(email.CcRecipients ?? [])
                .Any(recipient => string.Equals(recipient?.EmailAddress?.Address?.Trim(), mailbox.Address, StringComparison.OrdinalIgnoreCase));
            string? relayReference = cleanReply ? RoutingRules.RelayReference(email, inReplyTo) : null;
            using SqlCommand find = new($"""
                SELECT Id FROM {database}.dbo.EmailRoutingMessage
                WHERE TenantId=@tenant AND MailboxId=@mailbox
                  AND ((@reply IS NOT NULL AND ReplyToAddress COLLATE Latin1_General_100_CI_AS=@reply)
                    OR (@reply IS NULL AND DeliveryMessageId COLLATE Latin1_General_100_BIN2=@parent)
                    OR (InternetMessageId COLLATE Latin1_General_100_BIN2=@relayReference AND DeliveryMessageId IS NOT NULL
                        AND ReplyToAddress COLLATE Latin1_General_100_CI_AS=@cleanAddress))
                """, connection, transaction);
            find.Parameters.Add("@reply", SqlDbType.NVarChar, 320).Value = (object?)replyAddress ?? DBNull.Value;
            find.Parameters.Add("@parent", SqlDbType.NVarChar, -1).Value = inReplyTo;
            find.Parameters.Add("@relayReference", SqlDbType.NVarChar, -1).Value = (object?)relayReference ?? DBNull.Value;
            find.Parameters.Add("@cleanAddress", SqlDbType.NVarChar, 320).Value = mailbox.Address;
            find.Parameters.AddWithValue("@tenant", tenantId);
            find.Parameters.AddWithValue("@mailbox", mailboxId);
            using SqlDataReader reader = await find.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                if (replyAddress is not null)
                    throw new RoutingHoldException("The reply address has no source message.");

                return false;
            }
            sourceId = reader.GetInt64(0);
            if (await reader.ReadAsync())
                throw new RoutingHoldException("The reply source is ambiguous.");
            action = "reply";
        }
        if (sourceId.HasValue)
        {
            using SqlCommand source = new($"""
                SELECT m.ConversationId,m.DeliveryMessageId,m.InternetMessageId,m.ReferencesHeader,m.ReplyToAddress,m.MessageJson,e.MailTo,e.Cc,e.Bcc
                FROM {database}.dbo.EmailRoutingMessage m JOIN {database}.dbo.Email e ON e.Id=m.EmailId AND e.IsSentDateTime IS NOT NULL
                WHERE m.Id=@source AND m.TenantId=@tenant AND m.MailboxId=@mailbox
                """, connection, transaction);
            source.Parameters.AddWithValue("@source", sourceId.Value);
            source.Parameters.AddWithValue("@tenant", tenantId);
            source.Parameters.AddWithValue("@mailbox", mailboxId);
            using SqlDataReader reader = await source.ExecuteReaderAsync();
            if (!await reader.ReadAsync() || reader.IsDBNull(0))
                throw new RoutingHoldException("The selected source message is unavailable.");
            if (action != "forward")
            {
                conversation = reader.GetGuid(0);
                if (pendingConversation.HasValue && pendingConversation != conversation)
                    throw new RoutingHoldException("The pending reply belongs to a different conversation.");
                parentId = reader.IsDBNull(1) ? reader.GetString(2) : reader.GetString(1);
                references = reader.IsDBNull(3) ? "" : reader.GetString(3);
            }
            if (!submission.Success)
            {
                string? sourceReplyAddress = reader.IsDBNull(4) ? null : reader.GetString(4);
                GraphMailMessage original = JsonSerializer.Deserialize<GraphMailMessage>(reader.GetString(5)) ?? throw new RoutingHoldException("The source email is missing.");
                string originalSender = original.From?.EmailAddress?.Address?.Trim() ?? "";
                List<string> originalRecipients = (reader.GetString(6) + ";" + (reader.IsDBNull(7) ? "" : reader.GetString(7)))
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                string[] blindRecipients = (reader.IsDBNull(8) ? "" : reader.GetString(8)).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (!originalRecipients.Contains(sender, StringComparer.OrdinalIgnoreCase) && !blindRecipients.Contains(sender, StringComparer.OrdinalIgnoreCase) && !originalSender.Equals(sender, StringComparison.OrdinalIgnoreCase))
                    throw new RoutingHoldException("The reply sender is not a source participant.");
                if (originalSender.Equals(sender, StringComparison.OrdinalIgnoreCase))
                    destinations.AddRange(originalRecipients.Select(address => (address, "To")));
                else
                    destinations.Add((originalSender, "To"));
                foreach ((List<GraphRecipient>? recipients, string role) in new[] { (email.ToRecipients, "To"), (email.CcRecipients, "Cc") })
                {
                    foreach (GraphRecipient recipient in recipients ?? [])
                    {
                        string address = recipient.EmailAddress?.Address?.Trim() ?? "";
                        if (address.Equals(sender, StringComparison.OrdinalIgnoreCase) || address.Equals(sourceReplyAddress, StringComparison.OrdinalIgnoreCase)
                            || address.Equals(sharedAddress, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!originalRecipients.Contains(address, StringComparer.OrdinalIgnoreCase) && !address.Equals(originalSender, StringComparison.OrdinalIgnoreCase))
                            throw new RoutingHoldException("The reply contains an unresolved recipient.");
                        if (!destinations.Any(target => target.Address.Equals(address, StringComparison.OrdinalIgnoreCase)))
                            destinations.Add((address, role));
                    }
                }
            }
        }
        if (RoutingRules.IsAutomatic(email) || destinations.Count == 0 || (email.Subject?.Length ?? 0) > 250)
            throw new RoutingHoldException("The routed mail content or recipients are unavailable.");
        if (!conversation.HasValue)
        {
            conversation = Guid.NewGuid();
            using SqlCommand create = new($"INSERT {database}.dbo.EmailConversation(Id,RecipientType,RecipientId,Subject,CreatedAt) VALUES(@id,@type,@recipient,@subject,SYSUTCDATETIME())", connection, transaction);
            create.Parameters.AddWithValue("@id", conversation.Value);
            create.Parameters.AddWithValue("@type", owner!.Type);
            create.Parameters.AddWithValue("@recipient", owner.Id);
            create.Parameters.AddWithValue("@subject", email.Subject ?? "");
            await create.ExecuteNonQueryAsync();
        }
        if (parentId is not null)
            references = RoutingRules.ReplyHeaders(parentId, references).References;
        (string inReply, string chain) = RoutingRules.ReplyHeaders(email.InternetMessageId ?? string.Empty, references);
        string deliveryId = "<IMSRoute." + requestId!.Value.ToString("N") + "@" + mailbox.Host + ">";
        string replyTo = mailbox.Address;
        if (InlineImages.RequiresDownload(email))
            await authenticate(tenant);
        string body = await InlineImages.PrepareBodyAsync(graph, url, email);
        using SqlCommand prepare = new($"""
            UPDATE {database}.dbo.EmailRoutingMessage
            SET ConversationId=@conversation, ReplyToAddress=@reply, Direction='internal', MailAction=@action,
                SourceRoutingMessageId=@source, DeliveryMessageId=@delivery, ReferencesHeader=@references,
                MessageJson=JSON_MODIFY(MessageJson,'$.submissionMessageId',@pending)
            WHERE Id=@id;
            INSERT {database}.dbo.EmailProcessingLog(EmailRoutingMessageId,EventType,Description) VALUES(@id,'SendRequested','Submitting threaded email through api/Email.');
            UPDATE dbo.EventQueue SET ProcessingDate=NULL WHERE Id=@queue;
            """, connection, transaction);
        prepare.Parameters.AddWithValue("@conversation", conversation.Value);
        prepare.Parameters.AddWithValue("@reply", replyTo);
        prepare.Parameters.AddWithValue("@delivery", deliveryId);
        prepare.Parameters.Add("@pending", SqlDbType.BigInt).Value = (object?)pendingId ?? DBNull.Value;
        prepare.Parameters.AddWithValue("@action", (object?)action ?? DBNull.Value);
        prepare.Parameters.AddWithValue("@source", (object?)sourceId ?? DBNull.Value);
        prepare.Parameters.AddWithValue("@references", chain);
        prepare.Parameters.AddWithValue("@id", messageRecordId);
        prepare.Parameters.AddWithValue("@queue", queueId);
        await prepare.ExecuteNonQueryAsync();
        transaction.Commit();
        sendStarted = true;
        using HttpResponseMessage response = await webservices.PostAsJsonAsync($"Email?company={Uri.EscapeDataString(company)}", new
        {
            From = string.IsNullOrWhiteSpace(fromAddress) ? sharedAddress : fromAddress,
            To = string.Join(";", destinations.Where(target => target.Role == "To").Select(target => target.Address)),
            Cc = string.Join(";", destinations.Where(target => target.Role == "Cc").Select(target => target.Address)),
            Bcc = string.Join(";", destinations.Where(target => target.Role == "Bcc").Select(target => target.Address)),
            Subject = email.Subject ?? "", Body = body, AppId = appId, SendInstantly = true,
            ReplyToAddress = replyTo, InternetMessageId = deliveryId, InReplyTo = inReply, ReferencesHeader = chain, SystemRef = reference
        });
        await EnsureEmailAcceptedAsync(response, reference);
        return true;
    }


    private async Task<RoutingRecipient> ResolveMailAliasAsync(string alias, SqlTransaction transaction)
    {
        GraphMailMessage addressed = new() { ToRecipients = [new GraphRecipient { EmailAddress = new GraphEmailAddress { Address = alias } }] };
        (string? number, int? agent, string _) = RoutingRules.GetRoute(addressed, sharedAddress);
        if (agent.HasValue)
            return await FindRecipientAsync(null, agent, transaction);

        using SqlCommand lookup = new($"SELECT k.KundeNr FROM {database}.IMSv3.Customer c JOIN {database}.dbo.Kunde k ON k.ID=c.LegacyID WHERE k.KundeNr=@number AND c.Status=10", connection, transaction);
        lookup.Parameters.AddWithValue("@number", (object?)number ?? DBNull.Value);
        using (SqlDataReader reader = await lookup.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync())
                throw new RoutingHoldException("The routed recipient has no active IMS mapping.");
            number = reader.GetString(0);
            if (await reader.ReadAsync())
                throw new RoutingHoldException("The routed recipient mapping is ambiguous.");
        }
        return await FindRecipientAsync(number, null, transaction);
    }

    private async Task<RoutingRecipient> FindRecipientAsync(string? customerNumber, int? agentId, SqlTransaction transaction)
    {
        var query = agentId.HasValue
            ? $"""
            SELECT a.ID, a.Email
            FROM {database}.dbo.Agent a
            JOIN {database}.IMSv3.[User] u ON u.LegacyID = a.ID AND u.Type = 0
            WHERE a.ID = @agent AND a.Aktiv = 1
            """
            : $"""
            SELECT k.ID, a.Email FROM {database}.dbo.Kunde k
            LEFT JOIN {database}.dbo.Adresser a ON a.KundeID = k.ID AND a.Type = 1
            WHERE k.KundeNr = @number
            """;
        using var lookup = new SqlCommand(query, connection, transaction);
        if (agentId.HasValue)
            lookup.Parameters.Add("@agent", SqlDbType.BigInt).Value = agentId.Value;
        else
            lookup.Parameters.Add("@number", SqlDbType.VarChar, 11).Value = customerNumber!;
        var label = agentId.HasValue ? "Active agent" : "Customer/main address";
        using var reader = await lookup.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.IsDBNull(1))
            throw new RoutingHoldException($"{label} or email address not found.");
        var id = reader.GetInt64(0);
        var address = reader.GetString(1).Trim();
        if (await reader.ReadAsync())
            throw new RoutingHoldException($"{label} is ambiguous.");
        if (id <= 0 || id > int.MaxValue)
            throw new RoutingHoldException($"{label} ID is outside the Email API's supported range.");
        return new RoutingRecipient((int)id, agentId.HasValue ? "agent" : "customer", address);
    }

    private async Task<(string Destination, string Reason)> ResolveConversationAsync(
        GraphMailMessage email, RoutingRecipient recipient, SqlTransaction transaction)
    {
        if (RoutingRules.IsAutomatic(email))
            throw new RoutingHoldException("Automatic email requires manual handling.");
        var sender = email.From?.EmailAddress?.Address?.Trim();
        string destination;
        string deliveryReason;
        if (string.IsNullOrWhiteSpace(email.ConversationId))
        {
            throw new RoutingHoldException("Graph conversation ID is missing.");
        }
        var conversationId = await FindConversationAsync(email.ConversationId, recipient, transaction);
        if (!conversationId.HasValue)
        {
            if (RoutingRules.IsReply(email))
                throw new RoutingHoldException("Reply conversation could not be resolved.");
            (destination, direction) = RoutingRules.ResolveDelivery(sender, sender, recipient.Address,
                recipient.Address, sharedAddress, fromAddress, recipient.Type == "agent");
            deliveryReason = "Submitting initial email to routed recipient through api/Email.";
            conversationId = Guid.NewGuid();
            using var create = new SqlCommand($"INSERT {database}.dbo.EmailConversation (Id, RecipientId, RecipientType, Subject, CreatedAt) VALUES (@id, @recipient, @type, @subject, SYSUTCDATETIME())", connection, transaction);
            create.Parameters.AddWithValue("@id", conversationId.Value);
            create.Parameters.Add("@recipient", SqlDbType.BigInt).Value = recipient.Id;
            create.Parameters.Add("@type", SqlDbType.VarChar, 8).Value = recipient.Type;
            create.Parameters.AddWithValue("@subject", (object?)email.Subject ?? DBNull.Value);
            await create.ExecuteNonQueryAsync();
        }
        else
        {
            using var origin = new SqlCommand($"""
                SELECT TOP (1) m.MessageJson, e.MailTo
                FROM {database}.dbo.EmailRoutingMessage m
                JOIN {database}.dbo.Email e ON e.Id = m.EmailId
                WHERE m.ConversationId = @conversation AND m.TenantId = @tenant
                  AND m.MailboxId = @mailbox AND e.IsSentDateTime IS NOT NULL
                  AND m.GraphConversationId COLLATE Latin1_General_100_BIN2 = @graphConversation
                ORDER BY m.Id;
                """, connection, transaction);
            origin.Parameters.AddWithValue("@conversation", conversationId.Value);
            origin.Parameters.AddWithValue("@tenant", tenantId);
            origin.Parameters.AddWithValue("@mailbox", mailboxId);
            origin.Parameters.AddWithValue("@graphConversation", email.ConversationId);
            using var reader = await origin.ExecuteReaderAsync();
            if (!await reader.ReadAsync() || reader.IsDBNull(0) || reader.IsDBNull(1))
                throw new RoutingHoldException("Conversation has no successfully sent originating email.");
            var original = JsonSerializer.Deserialize<GraphMailMessage>(reader.GetString(0))
                ?? throw new RoutingHoldException("Originating email is missing.");
            if (RoutingRules.IsReply(original) || RoutingRules.IsAutomatic(original))
                throw new RoutingHoldException("Originating email is not a valid initial message.");
            (destination, direction) = RoutingRules.ResolveDelivery(sender, original.From?.EmailAddress?.Address,
                reader.GetString(1), recipient.Address, sharedAddress, fromAddress, recipient.Type == "agent");
            deliveryReason = string.Equals(destination, recipient.Address, StringComparison.OrdinalIgnoreCase)
                ? "Submitting reply to routed recipient through api/Email."
                : "Submitting reply to original sender through api/Email.";
        }
        using var link = new SqlCommand($"SET ARITHABORT ON; UPDATE {database}.dbo.EmailRoutingMessage SET ConversationId = @conversation WHERE Id = @id", connection, transaction);
        link.Parameters.AddWithValue("@conversation", (object?)conversationId ?? DBNull.Value);
        link.Parameters.AddWithValue("@id", messageRecordId);
        await link.ExecuteNonQueryAsync();
        return (destination, deliveryReason);
    }

    private async Task<Guid?> FindConversationAsync(string graphConversation, RoutingRecipient recipient, SqlTransaction transaction)
    {
        using var conversations = new SqlCommand($"""
            SELECT DISTINCT c.Id, c.RecipientId, c.RecipientType FROM {database}.dbo.EmailConversation c
            JOIN {database}.dbo.EmailRoutingMessage m ON m.ConversationId = c.Id
            WHERE m.TenantId = @tenant AND m.MailboxId = @mailbox
              AND m.GraphConversationId COLLATE Latin1_General_100_BIN2 = @graphConversation;
            """, connection, transaction);
        conversations.Parameters.AddWithValue("@tenant", tenantId);
        conversations.Parameters.AddWithValue("@mailbox", mailboxId);
        conversations.Parameters.AddWithValue("@graphConversation", graphConversation);
        Guid? conversationId = null;
        using (var reader = await conversations.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                conversationId = reader.GetGuid(0);
                if (reader.GetInt64(1) != recipient.Id || reader.GetString(2) != recipient.Type)
                {
                    throw new RoutingHoldException("Conversation is ambiguous or belongs to another routing recipient.");
                }

                if (await reader.ReadAsync())
                {
                    throw new RoutingHoldException("Conversation is ambiguous or belongs to another routing recipient.");
                }
            }
        }
        return conversationId;
    }

    private async Task PrepareAndSendAsync(GraphMailMessage email, RoutingRecipient recipient, string destination,
        string replyTo, string deliveryReason, string reference, SqlTransaction transaction)
    {
        var headers = RoutingRules.ThreadHeaders(email);
        if (InlineImages.RequiresDownload(email))
            await authenticate(tenant);
        var body = await InlineImages.PrepareBodyAsync(graph, url, email);

        if ((email.Subject?.Length ?? 0) > 250)
        {
            throw new RoutingHoldException("Subject exceeds Email.Subject length.");
        }
        using var prepare = new SqlCommand($"""
            SET ARITHABORT ON;
            UPDATE {database}.dbo.EmailRoutingMessage SET ReplyToAddress = @replyTo, Direction = @direction WHERE Id = @messageId;
            INSERT {database}.dbo.EmailProcessingLog (EmailRoutingMessageId, EventType, Description)
            VALUES (@messageId, 'SendRequested', @reason);
            UPDATE dbo.EventQueue SET ProcessingDate = NULL WHERE Id = @queueId;
            """, connection, transaction);
        prepare.Parameters.Add("@reason", SqlDbType.NVarChar, -1).Value = deliveryReason;
        prepare.Parameters.Add("@direction", SqlDbType.VarChar, 8).Value = direction;
        prepare.Parameters.Add("@replyTo", SqlDbType.NVarChar, 320).Value = replyTo;
        prepare.Parameters.Add("@messageId", SqlDbType.BigInt).Value = messageRecordId;
        prepare.Parameters.Add("@queueId", SqlDbType.Int).Value = queueId;
        await prepare.ExecuteNonQueryAsync();
        transaction.Commit();
        // shortcut: hold uncertain submissions for review until the existing API supports idempotent requests.
        sendStarted = true;
        using HttpResponseMessage response = await webservices.PostAsJsonAsync($"Email?company={Uri.EscapeDataString(company)}", new
        {
            From = string.IsNullOrWhiteSpace(fromAddress) ? sharedAddress : fromAddress,
            To = destination,
            Subject = email.Subject ?? string.Empty,
            Body = body,
            CustomerId = recipient.Type == "customer" ? recipient.Id : 0,
            UserId = recipient.Type == "agent" ? (int?)recipient.Id : null,
            AppId = appId,
            SendInstantly = true,
            ReplyToAddress = replyTo,
            InReplyTo = headers.InReplyTo,
            ReferencesHeader = headers.References,
            SystemRef = reference
        });
        await EnsureEmailAcceptedAsync(response, reference);
    }

    private async Task EnsureEmailAcceptedAsync(HttpResponseMessage response, string reference)
    {
        Console.WriteLine($"Event {queueId}: POST {new Uri(webservices.BaseAddress!, "Email")} returned HTTP {(int)response.StatusCode} ({response.StatusCode}); SystemRef={reference}.");
        if (response.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
        {
            submissionRejected = true;
            string reason = "HTTP 422 from WebServices during SMTP delivery.";
            if (response.Content.Headers.ContentType?.MediaType == "application/problem+json")
            {
                try
                {
                    JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
                    if (problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("detail", out JsonElement detail)
                        && detail.ValueKind == JsonValueKind.String && detail.GetString() is { Length: > 0 and <= 256 } message
                        && !message.Any(char.IsControl))
                        reason += " " + message;
                }
                catch (JsonException)
                {
                }
            }
            throw new RoutingHoldException(reason);
        }

        response.EnsureSuccessStatusCode();
        if (!await response.Content.ReadFromJsonAsync<bool>())
            throw new InvalidOperationException("The email submission was not accepted.");
    }

    private async Task CompleteAsync(string reference, SqlTransaction transaction)
    {
        using var completion = transaction.Connection == null ? connection.BeginTransaction() : null;
        var completionTransaction = completion ?? transaction;
        outgoingEmailId ??= await FindSubmittedEmailAsync(completionTransaction, reference)
            ?? throw new InvalidOperationException("Email was not found after submission.");
        using var complete = new SqlCommand($"""
            SET ARITHABORT ON;
            DECLARE @conversation uniqueidentifier, @pending bigint;
            SELECT @conversation = m.ConversationId, @pending = p.Id
            FROM {database}.dbo.EmailRoutingMessage m
            LEFT JOIN {database}.dbo.EmailRoutingMessage p
                ON p.Id = TRY_CONVERT(bigint, JSON_VALUE(CASE WHEN ISJSON(m.MessageJson) = 1 THEN m.MessageJson END, '$.submissionMessageId'))
                AND p.TenantId = m.TenantId AND p.MailboxId = m.MailboxId AND p.Direction IN ('pending','failed')
                AND (p.ConversationId = m.ConversationId OR p.ConversationId IS NULL)
                AND EXISTS (
                    SELECT 1 FROM {database}.dbo.Email original
                    WHERE original.Id = p.EmailId AND original.SystemRef LIKE 'IMSMail:%'
                        AND m.InternetMessageId LIKE '<IMSMail.' + REPLACE(SUBSTRING(original.SystemRef, 9, 36), '-', '') + '@%')
            WHERE m.Id = @messageId;
            SELECT @conversation = Id FROM {database}.dbo.EmailConversation WITH (UPDLOCK, HOLDLOCK) WHERE Id = @conversation;
            UPDATE {database}.dbo.EmailRoutingMessage SET EmailId = @emailId WHERE Id = @messageId;
            WITH delivered AS
            (
                SELECT m.Id, m.ConversationId, m.InReplyTo,
                    JSON_VALUE(CASE WHEN ISJSON(m.MessageJson) = 1 THEN m.MessageJson END, '$.from.emailAddress.address') AS OriginalFrom,
                    e.MailTo, e.Cc, e.Bcc, c.RecipientId, c.RecipientType
                FROM {database}.dbo.EmailRoutingMessage m
                JOIN {database}.dbo.Email e ON e.Id = m.EmailId AND e.IsSentDateTime IS NOT NULL
                JOIN {database}.dbo.EmailConversation c ON c.Id = m.ConversationId
                WHERE m.Id = @messageId
            ), submissionEmails AS
            (
                SELECT e.UserId, e.MailFrom, e.MailTo, e.Cc, e.Bcc,
                    '<IMSMail.' + REPLACE(SUBSTRING(e.SystemRef, 9, 36), '-', '') + '@' AS MessagePrefix
                FROM {database}.dbo.Email e
                WHERE e.SystemRef LIKE 'IMSMail:%' AND e.IsSentDateTime IS NOT NULL
            ), submissions AS
            (
                SELECT m.Id, m.EmailId, m.ConversationId, m.MailboxAddress, s.UserId, s.MailFrom, s.MailTo, s.Cc, s.Bcc
                FROM {database}.dbo.EmailRoutingMessage m
                JOIN submissionEmails s ON LEFT(m.InternetMessageId, LEN(s.MessagePrefix)) = s.MessagePrefix
                WHERE m.ConversationId = @conversation
            ), agentDestinations AS
            (
                SELECT s.Id, s.ConversationId, a.ID AS AgentId
                FROM submissions s
                CROSS APPLY STRING_SPLIT(CONCAT(s.MailTo, ';', s.Cc, ';', s.Bcc), ';') dest
                JOIN {database}.dbo.Agent a ON LOWER(TRIM(dest.value)) = LOWER(STUFF(s.MailboxAddress,
                    NULLIF(CHARINDEX('@', s.MailboxAddress), 0), 0, CONCAT('+agent', a.ID)))
            ), members AS
            (
                SELECT d.Id, d.ConversationId, s.UserId AS AgentId, 0 AS IsInbox, 1 AS IsSender, 0 AS IsRecipient
                FROM delivered d
                JOIN submissions s ON s.Id = d.Id
                UNION ALL
                SELECT d.Id, d.ConversationId, d.RecipientId, 1, 0,
                    CASE WHEN EXISTS (SELECT 1 FROM STRING_SPLIT(CONCAT(d.MailTo, ';', d.Cc, ';', d.Bcc), ';') dest
                        WHERE LOWER(TRIM(dest.value)) = LOWER(TRIM(a.Email)) AND TRIM(dest.value) <> '')
                        AND LOWER(TRIM(COALESCE(d.OriginalFrom, ''))) <> LOWER(TRIM(a.Email)) THEN 1 ELSE 0 END
                FROM delivered d
                JOIN {database}.dbo.Agent a ON a.ID = d.RecipientId AND d.RecipientType = 'agent'
                UNION ALL
                SELECT d.Id, d.ConversationId, dest.AgentId, 1, 0, 1
                FROM delivered d
                JOIN agentDestinations dest ON dest.Id = d.Id
                UNION ALL
                SELECT d.Id, d.ConversationId, a.ID, 1, 0, 1
                FROM delivered d
                CROSS APPLY STRING_SPLIT(CONCAT(d.MailTo, ';', d.Cc, ';', d.Bcc), ';') dest
                JOIN {database}.dbo.Agent a ON LOWER(TRIM(a.Email)) = LOWER(TRIM(dest.value)) AND TRIM(dest.value) <> ''
                WHERE NULLIF(d.InReplyTo, '') IS NOT NULL
                    AND LOWER(TRIM(COALESCE(d.OriginalFrom, ''))) <> LOWER(TRIM(a.Email))
                    AND NOT EXISTS (SELECT 1 FROM submissions s WHERE s.Id = d.Id)
                    AND NOT EXISTS (SELECT 1 FROM {database}.dbo.Agent other WHERE other.ID <> a.ID AND LOWER(TRIM(other.Email)) = LOWER(TRIM(a.Email)))
                    AND EXISTS (SELECT 1 FROM agentDestinations prior
                        WHERE prior.ConversationId = d.ConversationId AND prior.AgentId = a.ID AND prior.Id < d.Id)
                UNION ALL
                SELECT d.Id, d.ConversationId, s.UserId, 1, 0,
                    CASE WHEN LOWER(TRIM(COALESCE(d.OriginalFrom, ''))) = LOWER(TRIM(s.MailFrom)) THEN 0 ELSE 1 END
                FROM delivered d
                JOIN submissions s ON s.ConversationId = d.ConversationId AND NULLIF(TRIM(s.MailFrom), '') IS NOT NULL
                JOIN {database}.dbo.Email previousDelivery ON previousDelivery.Id = s.EmailId AND previousDelivery.IsSentDateTime IS NOT NULL
                WHERE NULLIF(d.InReplyTo, '') IS NOT NULL
                    AND EXISTS (SELECT 1 FROM STRING_SPLIT(CONCAT(d.MailTo, ';', d.Cc), ';') dest
                        WHERE LOWER(TRIM(dest.value)) = LOWER(TRIM(s.MailFrom)))
            ), participants AS
            (
                SELECT members.Id AS EmailRoutingMessageId, members.ConversationId, members.AgentId,
                    CONVERT(bit, MAX(members.IsInbox)) AS IsInbox, CONVERT(bit, MAX(members.IsSender)) AS IsSender,
                    CONVERT(bit, MAX(members.IsRecipient)) AS IsRecipient
                FROM members
                JOIN {database}.dbo.Agent a ON a.ID = members.AgentId AND a.Aktiv = 1
                WHERE EXISTS (SELECT 1 FROM {database}.IMSv3.[User] u WHERE u.LegacyID = a.ID AND u.Type = 0)
                GROUP BY members.Id, members.ConversationId, members.AgentId
            )
            INSERT {database}.dbo.EmailRoutingMessageRelation(EmailRoutingMessageId, AgentId, ConversationId, IsInbox, IsRecipient, IsSender, IsSeen, Folder)
            SELECT p.EmailRoutingMessageId, p.AgentId, p.ConversationId, p.IsInbox, p.IsRecipient, p.IsSender,
                CASE WHEN p.IsSender = 1 OR p.IsRecipient = 0 THEN 1 ELSE 0 END, placement.Folder
            FROM participants p
            OUTER APPLY (SELECT TOP (1) r.Folder FROM {database}.dbo.EmailRoutingMessageRelation r
                WHERE r.AgentId = p.AgentId AND r.ConversationId = @conversation ORDER BY r.EmailRoutingMessageId DESC) placement
            WHERE NOT EXISTS (SELECT 1 FROM {database}.dbo.EmailRoutingMessageRelation r
                WHERE r.EmailRoutingMessageId = @messageId AND r.AgentId = p.AgentId);
            WITH reply AS
            (
                SELECT m.Id, m.SourceRoutingMessageId, m.ConversationId,
                    CASE WHEN m.InternetMessageId LIKE '<IMSMail.%' THEN 1 ELSE 0 END AS IsImsMail,
                    NULLIF(LOWER(TRIM(JSON_VALUE(CASE WHEN ISJSON(m.MessageJson) = 1 THEN m.MessageJson END,
                        '$.from.emailAddress.address'))), '') AS AuthorAddress
                FROM {database}.dbo.EmailRoutingMessage m
                JOIN {database}.dbo.Email e ON e.Id = m.EmailId AND e.IsSentDateTime IS NOT NULL
                WHERE m.Id = @messageId AND m.MailAction IN ('reply', 'replyAll')
            )
            UPDATE sourceRelation SET IsSeen = 1
            FROM {database}.dbo.EmailRoutingMessageRelation sourceRelation
            JOIN reply ON reply.SourceRoutingMessageId = sourceRelation.EmailRoutingMessageId
                AND reply.ConversationId = sourceRelation.ConversationId
            JOIN {database}.dbo.Agent author ON author.ID = sourceRelation.AgentId AND author.Aktiv = 1
            WHERE sourceRelation.IsRecipient = 1 AND sourceRelation.IsSender = 0 AND sourceRelation.IsSeen = 0
                AND EXISTS (SELECT 1 FROM {database}.IMSv3.[User] u WHERE u.LegacyID = author.ID AND u.Type = 0)
                AND (
                    (reply.IsImsMail = 1 AND EXISTS (
                        SELECT 1 FROM {database}.dbo.EmailRoutingMessageRelation submission
                        WHERE submission.EmailRoutingMessageId = reply.Id AND submission.AgentId = author.ID AND submission.IsSender = 1))
                    OR (reply.IsImsMail = 0 AND LOWER(TRIM(author.Email)) = reply.AuthorAddress AND NOT EXISTS (
                        SELECT 1 FROM {database}.dbo.Agent other
                        WHERE other.ID <> author.ID AND LOWER(TRIM(other.Email)) = reply.AuthorAddress))
                );
            IF @pending IS NOT NULL
            BEGIN
                IF EXISTS (
                    SELECT AgentId, ConversationId FROM {database}.dbo.EmailRoutingMessageRelation
                    WHERE EmailRoutingMessageId = @pending
                    EXCEPT
                    SELECT AgentId, ConversationId FROM {database}.dbo.EmailRoutingMessageRelation
                    WHERE EmailRoutingMessageId = @messageId AND IsSender = 1)
                    THROW 50001, 'Missing sender relation for the completed submission.', 1;
                DELETE FROM {database}.dbo.EmailRoutingMessageRelation WHERE EmailRoutingMessageId = @pending;
                DELETE FROM {database}.dbo.EmailRoutingMessage WHERE Id = @pending AND Direction IN ('pending','failed');
            END;
            INSERT {database}.dbo.EmailProcessingLog (EmailRoutingMessageId, EventType, Description)
            VALUES (@messageId, 'EmailSubmitted', 'Routing email submitted through api/Email.');
            DELETE dbo.EventQueue WHERE Id = @queueId;
            """, connection, completionTransaction);
        complete.Parameters.Add("@messageId", SqlDbType.BigInt).Value = messageRecordId;
        complete.Parameters.Add("@emailId", SqlDbType.Int).Value = outgoingEmailId.Value;
        complete.Parameters.Add("@queueId", SqlDbType.Int).Value = queueId;
        await complete.ExecuteNonQueryAsync();
        completion?.Commit();
    }

    public async Task<bool> HandleFailureAsync(Exception ex)
    {
        string failure = ex switch
        {
            MailboxConfigurationException => "Shared mailbox configuration is missing or invalid.",
            SqlException => "Routing database operation failed.",
            _ when submissionRejected => "WebServices rejected the routing email.",
            _ when sendStarted => "Email submission unconfirmed. Verify delivery before resending.",
            HttpRequestException or OperationCanceledException => "Microsoft Graph request failed.",
            RoutingHoldException => "Routing event requires manual review.",
            _ => "Routing event processing failed."
        };
        var held = sendStarted || ex is RoutingHoldException;
        var outcome = "retained for retry";
        DateTime? nextAttempt = null;
        if (held)
        {
            var holdOutcome = await SaveHoldAsync(ex);
            if (holdOutcome == null)
                return false;
            outcome = holdOutcome;
        }
        else
        {
            using var retry = new SqlCommand("UPDATE dbo.EventQueue SET ProcessingDate = @next WHERE Id = @id", connection);
            retry.Parameters.Add("@id", SqlDbType.Int).Value = queueId;
            nextAttempt = DateTime.Now.AddMinutes(5);
            retry.Parameters.Add("@next", SqlDbType.DateTime2).Value = nextAttempt.Value;
            if (await retry.ExecuteNonQueryAsync() == 0)
            {
                outcome = "queue entry no longer available";
                nextAttempt = null;
            }
        }

        LogEventLevel level = nextAttempt.HasValue && ex is (HttpRequestException or OperationCanceledException)
            ? LogEventLevel.Warning
            : LogEventLevel.Error;
        RoutingLog.Write(level, failure, ex, item: item, payload: new
        {
            EventType = item.Type,
            EmailRoutingMessageId = messageRecordId,
            Outcome = outcome,
            Reason = ex is RoutingHoldException && !submissionRejected ? ex.Message : null,
            NextAttempt = nextAttempt,
            HttpStatus = submissionRejected ? 422 : (int?)(ex as HttpRequestException)?.StatusCode
        });
        return true;
    }

    private async Task<string?> SaveHoldAsync(Exception ex)
    {
        using var holdTransaction = connection.BeginTransaction();
        try
        {
            using var hold = new SqlCommand($"""
                SET ARITHABORT ON;
                UPDATE dbo.EventQueue SET ProcessingDate = NULL WHERE Id = @queueId;
                IF @@ROWCOUNT = 0
                BEGIN
                    SELECT -1;
                    RETURN;
                END;
                UPDATE {database}.dbo.EmailRoutingMessage
                SET Direction = COALESCE(@direction, Direction) WHERE Id = @id AND @id > 0;
                IF @@ROWCOUNT = 0
                BEGIN
                    SELECT 0;
                    RETURN;
                END;
                INSERT {database}.dbo.EmailProcessingLog (EmailRoutingMessageId, EventType, Description)
                VALUES (@id, 'Held', @reason);
                UPDATE {database}.dbo.EmailRoutingMessage SET Direction = 'failed' WHERE Id = @pending AND Direction = 'pending';
                DELETE dbo.EventQueue WHERE Id = @queueId;
                SELECT 1;
                """, connection, holdTransaction);
            bool failed = !sendStarted || submissionRejected;
            hold.Parameters.Add("@pending", SqlDbType.BigInt).Value = failed && pendingId.HasValue ? pendingId.Value : DBNull.Value;
            hold.Parameters.Add("@queueId", SqlDbType.Int).Value = queueId;
            hold.Parameters.Add("@direction", SqlDbType.VarChar, 8).Value = (object?)direction ?? DBNull.Value;
            hold.Parameters.Add("@id", SqlDbType.BigInt).Value = messageRecordId;
            string reason = ex.Message;
            if (sendStarted)
            {
                const string RECONCILE = "Email submission is uncertain. Reconcile Email/TransmissionQueue using SystemRef before retrying.";
                reason = ex is RoutingHoldException ? reason + " " + RECONCILE : RECONCILE;
            }
            hold.Parameters.Add("@reason", SqlDbType.NVarChar, -1).Value = reason;
            var result = (int)(await hold.ExecuteScalarAsync())!;
            holdTransaction.Commit();
            return result switch
            {
                1 => "held and removed from queue",
                0 => "held and retained disabled: invalid queue data or routing record missing; hold could not be safely logged",
                _ => "queue entry already removed; no hold recorded"
            };
        }
        catch (Exception holdException)
        {
            if (holdTransaction.Connection != null)
                holdTransaction.Rollback();
            RoutingLog.Write(LogEventLevel.Fatal, "Failed to save routing hold. Stopping for review.", holdException, item: item,
                payload: new { EmailRoutingMessageId = messageRecordId, OriginalFailure = ex.GetType().Name });
            return null;
        }
    }

    private async Task<int?> FindSubmittedEmailAsync(SqlTransaction transaction, string reference)
    {
        using var find = new SqlCommand($"""
            SELECT e.Id, CASE WHEN e.IsSentDateTime IS NOT NULL OR EXISTS (
                SELECT 1 FROM ims__COMMON.dbo.TransmissionQueue q
                JOIN dbo.tblFirma f ON f.ID = q.ProfileId
                WHERE f.DB_Name = @company AND q.TransmissionType = 2 AND q.ImsVersion = 1
                    AND q.Data = CONVERT(nvarchar(200), e.Id)) THEN 1 ELSE 0 END
            FROM {database}.dbo.Email e WHERE e.SystemRef = @reference;
            """, connection, transaction);
        find.Parameters.Add("@reference", SqlDbType.NVarChar, 50).Value = reference;
        find.Parameters.Add("@company", SqlDbType.VarChar, 100).Value = company;
        using var reader = await find.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }
        var id = reader.GetInt32(0);
        if (reader.GetInt32(1) == 0)
        {
            throw new RoutingHoldException("Email exists but is neither queued nor marked sent; resolve the incomplete submission.");
        }
        if (await reader.ReadAsync())
        {
            throw new RoutingHoldException("Multiple emails have the same routing reference.");
        }
        return id;
    }
}

internal sealed record RoutingRecipient(int Id, string Type, string Address);
