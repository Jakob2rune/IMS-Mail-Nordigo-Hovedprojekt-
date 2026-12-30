# Nordigo.Jobs.EmailRoutingService

For the full message flow across all five projects, see the [IMS Mail overview](../README.md).

This scheduled job keeps Microsoft Graph inbox subscriptions active and routes messages through WebServices. Gateway receives notifications. The job fetches the messages and asks WebServices to send mail by SMTP.

| What happened? | Start here |
| --- | --- |
| `Microsoft Graph subscription expired. Replacement required.` | [Recover the subscription](#recover-the-subscription) |
| The job exited with code 1 | [Find the run and its errors](#find-the-run-and-its-errors) |
| A message is missing or may have been sent twice | [Trace one message](#trace-one-message) |
| Setting up a new machine or company | [Build and deploy](#build-and-deploy) |
| Need the PowerShell source | [Renew-EmailRoutingSubscription.ps1](#renewal-script) |

## Recover the subscription

**The included script targets company 34 (`test_Nordigo`) and the test Gateway.** For another company, use that company's tenant, app, mailbox, callback and database. Changing only the subscription ID can create a subscription for the wrong mailbox.

### 1. Confirm which subscription failed

Read the log's `Profile` and `Exception`. Check the company's active registration and saved settings on the test SQL Server. This query deliberately omits the secret.

```sql
SELECT ID, DB_Name, InUse
FROM [faelles].dbo.tblFirma
WHERE ID = 34;

SELECT EmailRoutingTenantId, EmailRoutingMailboxId, EmailRoutingMailboxAddress,
       EmailRoutingSubscriptionId,
       CASE WHEN NULLIF(EmailRoutingClientState, '') IS NULL THEN 'Missing' ELSE 'Set' END AS ClientState
FROM [test_Nordigo].dbo.FirmaConfig;
```

Expect one active registration for `test_Nordigo` and one configuration row. Match the tenant and mailbox IDs against the [script](#renewal-script). Use the saved **EmailRoutingSubscriptionId** as the input. If it is empty, check the mailbox's existing subscriptions before provisioning one. A guessed ID can trigger an unintended creation.

| What the job observed | What to do |
| --- | --- |
| `Fatal` with the expiry message | Graph returned an expiration time at or before the check. Inspect the saved subscription using the recovery steps below. |
| `Error` with `Microsoft Graph subscription renewal failed.` and HTTP 404 | Graph could not find the ID. Confirm the tenant, app and ID before creating a replacement. |
| `Error` during authentication, HTTP 401 or 403 | Check the app credential, tenant consent and mailbox access. Keep the saved ID. |
| `Error` reading settings | Check the company database, permissions, tenant ID and single-row `FirmaConfig`. |
| A temporary exception was added for a demonstration | Remove the forced throw before the next run. The exception alone leaves the real subscription active. |

### 2. Run the recovery script

Save the [PowerShell block](#renewal-script) as `Renew-EmailRoutingSubscription.ps1`. Open PowerShell in its directory. Have the Entra application's **client secret value** ready. For a replacement you also need the exact existing `EmailRoutingClientState` from the company's secure configuration. Both prompts hide input.

```powershell
$subscriptionId = [guid](Read-Host 'Current EmailRoutingSubscriptionId from test_Nordigo')
.\Renew-EmailRoutingSubscription.ps1 -SubscriptionId $subscriptionId
```

**This command changes Graph immediately.** It displays the resulting ID and UTC expiry. It never writes to SQL.

| Graph response | Script action | Your next step |
| --- | --- | --- |
| GET succeeds and the callback matches | PATCH extends the subscription to 6 days and 23 hours from the check | Verify the ID stayed the same. Leave SQL unchanged. |
| GET returns 404 | POST creates an inbox subscription using the existing client state | Save the returned ID using the reviewed SQL below. |
| Callback mismatch, other GET failure, rejected PATCH or failed POST | The script stops | Inspect the error and the actual Graph subscription before retrying. Only a GET 404 triggers creation. |

### 3. Save a replacement and verify delivery

1. If Graph returned a new ID, keep it available. Review the SQL printed by the script and run it once on the test server with write access. It checks the previous ID, tenant and mailbox. If the update rolls back, inspect the current row before retrying. **Do not create another replacement.**
2. Repeat the configuration query. Verify the saved ID matches Graph and leave `EmailRoutingClientState` unchanged. Gateway validates incoming notifications against these values.
3. Send a new message to a controlled test plus address. Confirm Gateway accepts it, event 90 fetches it, event 91 completes and the intended test recipient receives exactly one message. A fast run may remove the queue row before you see it. Check `EmailProcessingLog` and `EmailId`.
4. Check the next scheduled run for errors on this profile. A fresh subscription normally produces **zero** automatic renewals. Review mailbox arrivals during the outage separately. Restoring a subscription does not replay missed notifications.

### Automatic renewal

Before processing any queue entries, even on an empty queue, `SubscriptionRenewal.cs` checks active companies in `faelles.dbo.tblFirma`. It skips companies without the routing columns, a configuration row or a nonempty subscription ID. A successful job alone cannot prove that a company is subscribed.

| Time remaining at GET | Worker action |
| --- | --- |
| At least 6 days | Skip renewal. |
| Greater than zero and less than 6 days | PATCH the same ID to 6 days and 23 hours from now. Verify ID and expiry, then log `Microsoft Graph subscription renewed.` |
| Zero or less | Log `Fatal` for the company. Manual recovery is required. |

The worker never creates a replacement. A failed company check still allows the other companies and due queue entries to run. The process exits with code 1. The next scheduled run checks again.

## Find the run and its errors

The current test configuration writes through `Nordigo.Jobs.SharedKernel` to `[faelles].dbo.[Log]`. For another environment, check `ApplicationLoggingDatabaseCatalog` and the Serilog sink settings. Use the job's `CorrelationId` to group a whole run, including entries without a company profile.

```sql
SELECT TOP (100) [TimeStamp], [Level], [Message], [Profile], CorrelationId,
       [Reference], ReferenceId, Payload, [Exception]
FROM [faelles].dbo.[Log]
WHERE AssemblyName = N'Nordigo.Jobs.EmailRoutingService'
ORDER BY [TimeStamp] DESC;
```

Find the completion row, then filter the same query by its `CorrelationId` and sort ascending. For queue errors, `Reference = EventQueue` and `ReferenceId` identifies the queue row. Read `Payload.Outcome`, `Reason`, `HttpStatus` and `NextAttempt` when present. If SQL logging fails, check scheduler stderr for `Logging failed` and the run ID.

| Log entry | Meaning |
| --- | --- |
| `Email routing job completed successfully.` | Exit 0. Review counters for the work performed. |
| `Email routing job completed with errors.` | Exit 1. Look earlier in the run for a renewal failure, retry, hold or failed recovery. |
| `Failed to save routing hold. Stopping for review.` or `Failed to recover routing event. Stopping for review.` | The worker stopped processing the queue. Inspect the original failure and transaction outcome before restarting. |
| Fatal startup or unexpected termination | Check required settings, WebServices availability, SQL connectivity and the exception. |

This example shows one message fetched and delivered in the same run.

```json
{
    "ExitCode": 0,
    "DurationMs": 1842,
    "Processed": 2,
    "DeferredOrSkipped": 0,
    "Failed": 0,
    "Events": { "90": 1, "91": 1 },
    "SubscriptionsRenewed": 0
}
```

`Processed` counts successful queue steps, so it equals the sum of events 90 and 91. A single email can contribute two steps. `DeferredOrSkipped` includes already-linked messages, duplicates and work deferred until a request ID is persisted. `Failed` counts queue processing exceptions. A subscription failure alone can produce exit 1 with `Failed = 0`. `SubscriptionsRenewed` counts successful automatic extensions. `DurationMs` is elapsed time in milliseconds. The run ID lives on the log row.

## Trace one message

Gateway validates each notification and commits a company-local `EmailRoutingMessage` and an event 90 together. The queue's `ProfileId` selects the company. Its `Data` holds the routing message ID. Use both values when investigating a message.

| Step | What changes |
| --- | --- |
| 90 • Fetch | The job fetches the Graph message, stores `MessageJson`, headers and conversation metadata, and changes the same queue row to 91 in one transaction. |
| 91 • Deliver | The job resolves the route and participants, records `SendRequested`, disables the event and commits before calling `POST /api/Email` with `SendInstantly = true`. |
| Completion | The job checks the resulting email, links `EmailId`, records `EmailSubmitted` and removes the event. Previously queued submissions can also be reconciled. |

For company 34, replace the example ID with `Payload.EmailRoutingMessageId` or the queue's numeric `Data`. The query omits message bodies and credentials.

```sql
DECLARE @MessageId bigint = 12345;

SELECT Id, EventType, ProcessingDate
FROM [faelles].dbo.EventQueue
WHERE ProfileId = 34 AND EventType IN (90, 91)
  AND Data = CONVERT(nvarchar(200), @MessageId);

SELECT m.Id, m.Direction, m.CorrelationId, m.EmailId, m.ReceivedAt,
       CASE WHEN m.MessageJson IS NULL THEN 0 ELSE 1 END AS Fetched,
       e.Id AS MatchedEmailId, e.IsSentDateTime
FROM [test_Nordigo].dbo.EmailRoutingMessage AS m
LEFT JOIN [test_Nordigo].dbo.Email AS e
  ON e.SystemRef = N'EmailRouting:' + CONVERT(nvarchar(36), m.CorrelationId)
WHERE m.Id = @MessageId;

SELECT EventType, Description
FROM [test_Nordigo].dbo.EmailProcessingLog
WHERE EmailRoutingMessageId = @MessageId;
```

The **message** `CorrelationId` supplies the outgoing `SystemRef` and survives retries. The **run** `CorrelationId` groups job logs. Use the queue reference and routing ID to connect them.

### Holds and duplicate prevention

**Check for an existing submission before retrying.** SMTP delivery can succeed even if the request times out. Repeating the API call can send a second email.

| Evidence | Operator action |
| --- | --- |
| Future `ProcessingDate` and a retry outcome | Pre-submission failures normally retry after five minutes. Check the next run before intervening. |
| `Held` and no active event | Inspect the hold reason and `faelles.dbo.EventQueue_DeletedRows`. The message and processing log remain in the company database. |
| `ProcessingDate IS NULL` | Check whether a send is in progress, a process stopped mid-send, or invalid queue data prevented a safe hold. Avoid releasing an active submission. |
| `SendRequested` without confirmed completion | Check the email by `SystemRef`, SMTP outcome and `ims__COMMON.dbo.TransmissionQueue` for the same company and email ID. Escalate an ambiguous outcome. Never clear the marker to force a resend. |

After resolving the cause, verify there is no active event for this company and routing ID. If an operator has confirmed that reprocessing is appropriate, recreate only the removed event with a new queue ID, original `ProfileId` and `Data`, and `ProcessingDate = GETDATE()`. Use 90 when `MessageJson` is absent and 91 when it exists. Preserve the message correlation ID and submission markers. For a disabled row, review the existing row instead of creating a second one. Repeating the Gateway notification does not bypass deduplication.

## Routing rules

- **Customers.** `ims+10009@nordigo.com` looks up `Kunde.KundeNr` and one main address (`Adresser.Type = 1`). Preserve leading zeros. A customer tag accepts 1–20 ASCII letters, digits or hyphens.
- **Agents.** `ims+Agent46@nordigo.com` targets active `Agent.ID = 46` through `Agent.Email`. The reserved prefix is case-insensitive and requires a positive integer. The API receives `CustomerId = 0` and the addressed agent's `UserId`. Direction is `internal`.
- **Replies.** Standard plus routing requires one distinct routing address across To and Cc. The plus address becomes Reply-To. The job matches the company, tenant, mailbox, Graph conversation and recipient ID/type. Customer replies go to the original sender and subsequent replies return to the customer. Customer directions are outbound and inbound. Knowing a plus address does not establish the sender's identity as an agent.
- **IMS Mail.** Authenticated submissions use stored owner, source and per-message To/Cc/Bcc snapshots. The shared mailbox receives replies. Message-ID and References help match replies when the Graph delivery ID changes. Older `+Reply.` addresses remain supported. Review ambiguous ownership and changed destinations manually.
- **Holds.** Automatic replies, unknown participants, changed addresses, ambiguous recipients, invalid threading metadata, subjects over 250 characters and regular attachments can require review. Inline PNG, JPEG and GIF images use CID references. Limits are 20 pictures, 5 MiB of downloaded image data and 8,388,608 body characters. Download limits include unused inline parts. Treat message data as sensitive.

## Build and deploy

### Local build

Use the .NET 10 SDK. Open `Nordigo.Jobs.EmailRoutingService.slnx` from this folder. It should list EmailRoutingService, `Nordigo.Jobs.SharedKernel` and `Nordigo.GlobalConfigurationManager`. The project references expect the Nordigo checkout layout on `D:\Nordigo`.

```powershell
dotnet sln Nordigo.Jobs.EmailRoutingService.slnx list
dotnet restore Nordigo.Jobs.EmailRoutingService.slnx
dotnet build Nordigo.Jobs.EmailRoutingService.slnx --no-restore
```

For `NU1105` followed by missing `Serilog`, `LogEventLevel` or `ILogger`, first verify the referenced projects exist and are loaded. SharedKernel supplies Serilog 4.2.0. If SharedKernel is missing from the solution, close Visual Studio and run these commands from this directory, then reopen the solution.

```powershell
dotnet sln Nordigo.Jobs.EmailRoutingService.slnx add ..\..\Nordigo.Jobs.SharedKernel\Nordigo.Jobs.SharedKernel.csproj --in-root
dotnet restore Nordigo.Jobs.EmailRoutingService.slnx --force
dotnet build Nordigo.Jobs.EmailRoutingService.slnx --no-restore
```

### Deployment order

1. Stop overlapping runs. Verify the company schema and migration history. See [Company database setup](#company-database-setup) for the SQL script. For older installations, check the release scripts for `IMSV3.Api/DBHelpers.sql`, `email-routing-queue.sql` and `agent-routing.sql` before applying missing changes to the intended company. Confirm `EmailConversation.RecipientId` and `RecipientType` exist and existing customer conversations retained their IDs. The older worker expects `CustomerId`.
2. Keep the company, `faelles` and `ims__COMMON` databases on the same SQL Server instance. Gateway needs the company registry, settings and intake tables. The worker needs queue, routing, recipient and reconciliation access. Verify logging access separately.
3. Deploy Gateway and WebServices before enabling the worker. Verify immediate SMTP delivery supports `ReplyToAddress`, `InReplyTo` and `ReferencesHeader`. IMS Mail also needs the API migration 24 changes and WebServices support for `InternetMessageId`.
4. Configure the company and Graph subscription below. Confirm the notification URL is reachable over HTTPS and save the returned ID. Keep the test mailbox and production configuration separate.
5. Check `Program.cs` settings. `CLIENT_ID` and `CLIENT_SECRET` identify the Entra app. `APP_ID` is the IMS identifier allowed by WebServices. Keep credentials out of documentation and source control. The current `FROM_ADDRESS` override is `<REDACTED>`. Verify SMTP send permissions. A blank override uses each company's shared mailbox.
6. Verify GlobalConfigurationManager's Faelles connection and `ServiceEndpoints.NordigoWebservices`. For local development, start WebServices at `https://localhost:5001/api` before the worker. Immediate delivery uses WebServices SMTP and does not require GraphMailer.
7. Schedule one instance, for example hourly. Each run processes at most 1,000 due steps ordered by queue ID and stops when no due event remains. Avoid overlapping runs because fetching can hold a SQL lock and conversation creation assumes one worker.

### Company and Gateway setup

Use one `dbo.FirmaConfig` row per company. Keep these fields separate from GraphMailer's delegated tokens.

| Field | Required value |
| --- | --- |
| `EmailRoutingTenantId` | Microsoft Entra directory ID for the mailbox owner |
| `EmailRoutingMailboxId` | Shared mailbox directory object ID |
| `EmailRoutingMailboxAddress` | Base SMTP address without a plus tag |
| `EmailRoutingSubscriptionId` | ID returned by Graph for this subscription |
| `EmailRoutingClientState` | Same secret as the subscription's client state, 1–128 characters |

Use the central app with tenant administrator consent and application `Mail.Read` access to the participating mailbox. For the initial subscription, use the inbox resource `users/{mailbox-id}/mailFolders('inbox')/messages`, `changeType = created`, `includeResourceData = false` and `Prefer: IdType="ImmutableId"`. Register one subscription per shared mailbox. The recovery script assumes an existing saved ID.

The test callback for company 34 is `https://test-gateway.nordigo.com/api/graph/mail-notifications?companyId=34`. The query parameter is the positive integer `faelles.dbo.tblFirma.ID`. Graph sends a temporary `validationToken` during creation. Gateway echoes it as plain text with HTTP 200. No operator input or token storage is required.

Gateway validates the subscription ID, client state, tenant, mailbox, message ID and change type. Normal intake returns 202 after committing the work. For a 400 check the company parameter, for a 403 check the active registration and validation values, and for a 503 check database access and intake availability. The handler has no lifecycle endpoint.

### Manual verification

Use controlled addresses and check the actual recipient before sending. Verify a fresh customer conversation and an active agent route, then reply in both directions. Check direction, participant, threading headers, `EmailId` and a single delivery. Try a signature image and an unsupported attachment separately. Confirm the latter is held. Inspect the next scheduled run with an empty queue to verify subscription checks still occur.

The existing offline checks can be run separately with `dotnet run --project Nordigo.Jobs.EmailRoutingService.csproj -- --self-test`. They do not exercise live delivery or database migrations.

## Company database setup

Select the target company database and verify that the helper procedures from `IMSV3.Api/DBHelpers.sql` are installed there. The script creates missing objects. For existing installations, check the migration history separately, especially if `EmailConversation` still uses `CustomerId`. Configure the routing settings in `dbo.FirmaConfig` after setup.

<details>
<summary>Show the email routing SQL script</summary>

```sql
-- Run in the selected company database (for example test_Nordigo).
-- Uses the schema helper procedures from IMSv3.Api/DBHelpers.sql in this database.

SET XACT_ABORT ON;
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;

IF OBJECT_ID(N'dbo.Email', N'U') IS NULL OR OBJECT_ID(N'dbo.Agent', N'U') IS NULL OR OBJECT_ID(N'dbo.Kunde', N'U') IS NULL
   OR OBJECT_ID(N'dbo.FirmaConfig', N'U') IS NULL
    THROW 50000, 'Select the company database containing dbo.Email, dbo.Agent, dbo.Kunde and dbo.FirmaConfig before running this script.', 1;

IF OBJECT_ID(N'dbo.sp_CreateTableIfNotExists', N'P') IS NULL
   OR OBJECT_ID(N'dbo.sp_AddColumnIfNotExists', N'P') IS NULL
   OR OBJECT_ID(N'dbo.sp_CreateIndexIfNotExists', N'P') IS NULL
    THROW 50000, 'Install the schema helpers from IMSv3.Api/DBHelpers.sql in the selected company database first.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'FirmaConfig', N'EmailRoutingTenantId', N'UNIQUEIDENTIFIER NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'FirmaConfig', N'EmailRoutingMailboxId', N'UNIQUEIDENTIFIER NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'FirmaConfig', N'EmailRoutingMailboxAddress', N'NVARCHAR(320) NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'FirmaConfig', N'EmailRoutingSubscriptionId', N'UNIQUEIDENTIFIER NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'FirmaConfig', N'EmailRoutingClientState', N'NVARCHAR(128) NULL';

    EXEC dbo.sp_CreateTableIfNotExists N'dbo', N'EmailConversation', N'
    CREATE TABLE dbo.EmailConversation
    (
        Id UNIQUEIDENTIFIER NOT NULL
            CONSTRAINT DF_EmailConversation_Id DEFAULT NEWSEQUENTIALID(),
        RecipientId BIGINT NOT NULL,
        RecipientType VARCHAR(8) NOT NULL,
        Subject NVARCHAR(MAX) NULL,
        CreatedAt DATETIME2(7) NOT NULL
            CONSTRAINT DF_EmailConversation_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_EmailConversation PRIMARY KEY (Id)
    );';

    EXEC dbo.sp_CreateTableIfNotExists N'dbo', N'EmailRoutingMessage', N'
    CREATE TABLE dbo.EmailRoutingMessage
    (
        Id BIGINT IDENTITY(1,1) NOT NULL,
        EmailId INT NULL,
        ConversationId UNIQUEIDENTIFIER NULL,
        CorrelationId UNIQUEIDENTIFIER NULL,
        Direction VARCHAR(8) NOT NULL,
        TenantId UNIQUEIDENTIFIER NOT NULL,
        MailboxId UNIQUEIDENTIFIER NOT NULL,
        MailboxAddress NVARCHAR(320) NULL,
        ReplyToAddress NVARCHAR(320) NULL,
        GraphMessageId NVARCHAR(MAX) NULL,
        GraphConversationId NVARCHAR(MAX) NULL,
        InternetMessageId NVARCHAR(MAX) NULL,
        InReplyTo NVARCHAR(MAX) NULL,
        ReferencesHeader NVARCHAR(MAX) NULL,
        ReceivedAt DATETIME2(7) NULL,
        MessageJson NVARCHAR(MAX) NULL,
        DeliveryMessageId NVARCHAR(320) NULL,
        MailAction VARCHAR(10) NULL,
        SourceRoutingMessageId BIGINT NULL,
        CreatedAt DATETIME2(7) NOT NULL
            CONSTRAINT DF_EmailRoutingMessage_CreatedAt DEFAULT SYSUTCDATETIME(),
        -- Hash the exact ID bytes to preserve case and avoid an oversized index key.
        GraphMessageIdHash AS CONVERT(BINARY(32), HASHBYTES(''SHA2_256'',
            CONVERT(VARBINARY(MAX), GraphMessageId))) PERSISTED,
        CONSTRAINT PK_EmailRoutingMessage PRIMARY KEY (Id)
    );';

    EXEC dbo.sp_CreateTableIfNotExists N'dbo', N'EmailProcessingLog', N'
    CREATE TABLE dbo.EmailProcessingLog
    (
        Id BIGINT IDENTITY(1,1) NOT NULL,
        EmailRoutingMessageId BIGINT NOT NULL,
        CreatedAt DATETIME2(7) NOT NULL
            CONSTRAINT DF_EmailProcessingLog_CreatedAt DEFAULT SYSUTCDATETIME(),
        EventType VARCHAR(50) NOT NULL,
        Description NVARCHAR(MAX) NOT NULL,
        ErrorDetails NVARCHAR(MAX) NULL,
        CONSTRAINT PK_EmailProcessingLog PRIMARY KEY (Id)
    );';

    EXEC dbo.sp_CreateIndexIfNotExists N'dbo', N'EmailRoutingMessage', N'IX_EmailRoutingMessage_EmailId',
        N'CREATE INDEX IX_EmailRoutingMessage_EmailId
            ON dbo.EmailRoutingMessage(EmailId) WHERE EmailId IS NOT NULL;';

    EXEC dbo.sp_CreateIndexIfNotExists N'dbo', N'EmailRoutingMessage', N'IX_EmailRoutingMessage_CorrelationId',
        N'CREATE INDEX IX_EmailRoutingMessage_CorrelationId
            ON dbo.EmailRoutingMessage(CorrelationId) WHERE CorrelationId IS NOT NULL;';

    EXEC dbo.sp_CreateIndexIfNotExists N'dbo', N'EmailRoutingMessage', N'IX_EmailRoutingMessage_GraphMessage',
        N'CREATE INDEX IX_EmailRoutingMessage_GraphMessage
            ON dbo.EmailRoutingMessage(TenantId, MailboxId, GraphMessageIdHash);';

    EXEC dbo.sp_CreateIndexIfNotExists N'dbo', N'EmailProcessingLog', N'IX_EmailProcessingLog_EmailRoutingMessageId',
        N'CREATE INDEX IX_EmailProcessingLog_EmailRoutingMessageId
            ON dbo.EmailProcessingLog(EmailRoutingMessageId);';

    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'EmailRoutingMessage', N'DeliveryMessageId', N'NVARCHAR(320) NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'EmailRoutingMessage', N'MailAction', N'VARCHAR(10) NULL';
    EXEC dbo.sp_AddColumnIfNotExists N'dbo', N'EmailRoutingMessage', N'SourceRoutingMessageId', N'BIGINT NULL';

    EXEC dbo.sp_CreateTableIfNotExists N'dbo', N'EmailRoutingMessageRelation', N'
    CREATE TABLE dbo.EmailRoutingMessageRelation
    (
        EmailRoutingMessageId bigint NOT NULL REFERENCES dbo.EmailRoutingMessage(Id),
        AgentId bigint NOT NULL REFERENCES dbo.Agent(ID),
        ConversationId uniqueidentifier NOT NULL REFERENCES dbo.EmailConversation(Id),
        IsInbox bit NOT NULL,
        IsRecipient bit NOT NULL,
        IsSender bit NOT NULL,
        IsSeen bit NOT NULL,
        Folder varchar(8) NULL,
        CONSTRAINT PK_EmailRoutingMessageRelation PRIMARY KEY (EmailRoutingMessageId, AgentId),
        CONSTRAINT CK_EmailRoutingMessageRelation_Seen CHECK (IsSeen = 1 OR (IsRecipient = 1 AND IsSender = 0))
    );';

    EXEC dbo.sp_CreateIndexIfNotExists N'dbo', N'EmailRoutingMessageRelation', N'IX_EmailRoutingMessageRelation_AgentConversation', N'
    CREATE INDEX IX_EmailRoutingMessageRelation_AgentConversation
        ON dbo.EmailRoutingMessageRelation(AgentId, ConversationId) INCLUDE (Folder, IsInbox, IsSender, IsSeen);';

    COMMIT TRANSACTION;
    PRINT 'Email routing extension tables are ready in ' + QUOTENAME(DB_NAME()) + '.';
    PRINT 'Configure the EmailRouting fields in dbo.FirmaConfig separately. Existing GraphMailer settings are unchanged.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
```

</details>

## Renewal script

<details>
<summary>Show Renew-EmailRoutingSubscription.ps1 for test_Nordigo (company 34)</summary>

Save only the code inside this block. Compare the identifiers with the intended environment first. The script prompts for secrets and prints a guarded SQL update only when the ID changes.

```powershell
param(
    [Parameter(Mandatory = $true)]
    [guid]$SubscriptionId
)

$ErrorActionPreference = 'Stop'
if ($SubscriptionId -eq [guid]::Empty) { throw 'Supply the current saved subscription ID.' }

$tenantId = '<GUID>'
$clientId = '<REDACTED>'
$mailboxId = '<GUID>'
$callback = 'https://test-gateway.nordigo.com/api/graph/mail-notifications?companyId=34'
$graph = 'https://graph.microsoft.com/v1.0'

$credential = Read-Host 'Entra application client secret (value)' -AsSecureString
$secret = [System.Net.NetworkCredential]::new('', $credential).Password
$credential.Dispose()
if ([string]::IsNullOrWhiteSpace($secret)) { throw 'Client secret is required.' }
try {
    $token = Invoke-RestMethod -Method Post `
        -Uri "https://login.microsoftonline.com/$tenantId/oauth2/v2.0/token" `
        -ContentType 'application/x-www-form-urlencoded' -Body @{
            client_id = $clientId
            client_secret = $secret
            scope = 'https://graph.microsoft.com/.default'
            grant_type = 'client_credentials'
        }
} finally {
    $secret = $null
}

$headers = @{ Authorization = "Bearer $($token.access_token)"; Prefer = 'IdType="ImmutableId"' }
$expires = [DateTimeOffset]::UtcNow.AddDays(6).AddHours(23).ToString('o')
$missing = $false
try {
    $existing = Invoke-RestMethod -Method Get -Uri "$graph/subscriptions/$subscriptionId" -Headers $headers
    if ($existing.notificationUrl -ne $callback) { throw 'Existing callback differs; inspect before renewing.' }
} catch {
    if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) {
        $missing = $true
    } else { throw }
}

if ($missing) {
    Write-Host 'Subscription not found (404). Creating a replacement for test_Nordigo.'
    $secureState = Read-Host 'Existing EmailRoutingClientState for company 34' -AsSecureString
    $state = [System.Net.NetworkCredential]::new('', $secureState).Password
    $secureState.Dispose()
    if ([string]::IsNullOrWhiteSpace($state) -or $state.Length -gt 128) {
        throw 'The existing clientState must contain 1-128 characters.'
    }
    try {
        $body = @{
            changeType = 'created'
            notificationUrl = $callback
            resource = "users/$mailboxId/mailFolders('inbox')/messages"
            expirationDateTime = $expires
            clientState = $state
        } | ConvertTo-Json
        $result = Invoke-RestMethod -Method Post -Uri "$graph/subscriptions" `
            -Headers $headers -ContentType 'application/json' -Body $body
    } finally {
        $state = $null
        $body = $null
    }
} else {
    $body = @{ expirationDateTime = $expires } | ConvertTo-Json
    $result = Invoke-RestMethod -Method Patch -Uri "$graph/subscriptions/$subscriptionId" `
        -Headers $headers -ContentType 'application/json' -Body $body
}

if (!$result.id -or !$result.expirationDateTime) { throw 'Graph returned an incomplete response. Check the subscription before retrying.' }
$savedId = ([guid]$result.id).ToString()
if ([guid]$savedId -eq [guid]::Empty) { throw 'Graph returned an empty subscription ID.' }
if (!$missing -and [guid]$savedId -ne $SubscriptionId) { throw 'Renewal returned an unexpected ID.' }
$expiry = ([DateTimeOffset]$result.expirationDateTime).ToUniversalTime()
if ($expiry -le [DateTimeOffset]::UtcNow) { throw 'Graph returned an expired subscription. Check its status.' }
$savedExpiry = $expiry.ToString('o')
Write-Host "Subscription ID: $savedId"
Write-Host "Expires (UTC): $savedExpiry"
if ([guid]$savedId -ne $SubscriptionId) {
    Write-Host 'Review and run this SQL once on the test server. No database update was executed.'
    Write-Host @"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
UPDATE [test_Nordigo].dbo.FirmaConfig
SET EmailRoutingSubscriptionId = '$savedId'
WHERE EmailRoutingSubscriptionId = '$SubscriptionId'
  AND EmailRoutingTenantId = '$tenantId'
  AND EmailRoutingMailboxId = '$mailboxId';
IF @@ROWCOUNT <> 1
BEGIN
    ROLLBACK TRANSACTION;
    THROW 50001, 'Expected one matching configuration. Check the saved values.', 1;
END;
COMMIT TRANSACTION;
"@
} else {
    Write-Host 'Renewed the current subscription. No database change is needed.'
}
Write-Host 'Keep EmailRoutingClientState unchanged. Check the mailbox for missed messages.'
```

</details>
