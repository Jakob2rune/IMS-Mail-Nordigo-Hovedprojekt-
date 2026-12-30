# IMS Mail recipients and routed sending

## Web and public API

New Email opens the shared composer without a customer association. To, Cc and Bcc accept selected Customer and Agent records. Suggestions and chips display names with the email address on hover. Recipient identity combines type and IMSv3 ID. The shared editor, signature loader, close warnings and dirty-state handling remain in use.

`GET api/v1/communications/recipients?recipientType=Customer|Agent&Search=&Page=1&Max=10` returns paginated type, ID, display name and email `address`. Communication Read is required. Customer lookup requires Customer Read and Agent lookup requires User Read. These global read grants follow existing module access rules. Lookup filters inactive, missing and ambiguous mappings and runs paging in SQL.

`POST api/v1/communications` accepts `communicationType` equal to `email`, `subject`, HTML `body`, and `toRecipients`, `ccRecipients`, `bccRecipients`. Each recipient contains `recipientType` and `recipientId`. Customer IDs refer to IMSv3.Customer.ID. Agent IDs refer to IMSv3.User.ID. The API derives the tenant and sending Agent from authentication, requires Communication Create, rechecks the recipient module grants, resolves every record and rejects the whole submission when a mapping is unavailable. At least one To recipient, meaningful body and a nonblank subject of at most 250 characters are required. Repeated typed references across fields are rejected.

A fully accepted routed submission returns HTTP 202 with `status` equal to `Submitted`. Partial delivery returns HTTP 200 with `deliveryStatus` equal to `Partial`, a warning and failed email addresses. Routing completes delivery later. Each Send submits a new message. Web disables Send and editing while that request is running. A failure preserves the content and permits editing. Existing customer communication routes continue through their established dispatch path.

## Mapping and transport

The tenant-scoped ACL lookup resolves Customer.LegacyID to dbo.Kunde.ID and uses the exact KundeNr string for its alias. Agent references require User.LegacyID to identify an active dbo.Agent record. The API resolves the signed-in Agent by that legacy ID. Both worker routing paths require the active Agent to be linked to an IMSv3 Agent user. Routing aliases, reply Seen updates and mailbox rows use dbo.Agent.ID. FirmaConfig.EmailRoutingMailboxAddress provides the mailbox and domain. Names come from customer identity/business relationships or the Agent display name.

The API sends To, Cc and Bcc to their resolved routing aliases through the existing email transport. It generates a message identity and matching SystemRef solely to correlate the arriving email with its ordinary dbo.Email record. Webservices records that email before immediate SMTP submission and marks it sent afterward. The log contains the sender and routing addresses, including Bcc, so the routing worker can resolve all participants when the message arrives.

The worker reads the existing submission email, resolves its selected Customer and Agent aliases, creates a conversation for new emails and forwards, and appends replies to the selected source conversation. The original source JSON, final delivery To/Cc fields and authenticated submission owner supply recipient and mailbox access information. Bcc remains internal and is excluded from public mailbox responses.

Webservices carries Message-ID, In-Reply-To, References and Reply-To through immediate SMTP submissions. It validates header values and rejects queued requests carrying these fields because the existing queue cannot preserve them.

SMTP recipient rejection is reported as partial delivery when other envelope recipients were accepted. Webservices returns a structured IsPartial flag and FailedRecipients list, and records partial sends in the existing email table with a sent timestamp, IsDelivered false and failed-address details in ErrorMessage. IMSv3 returns HTTP 200 for partial delivery with DeliveryStatus equal to Partial, Warning and FailedRecipients. The attempt retains PartialExternalDelivery for diagnostics. Dispatch stops at that result. The composer popup identifies the selected customer and failed email addresses. The completed composition becomes read-only, refreshes history and clears the completed draft. Reopening the email retains its delivery warning.

## Database and deployment

Reply, Reply all and Forward use existing email sender and visible To/Cc data. Recipient addresses resolve through the Customer and Agent lookup. Ambiguous mappings require explicit review. The worker uses the stored submission action and source message to keep replies in their original conversation. Forward starts a separate conversation.

The required schema additions are nullable dbo.EmailRoutingMessage.MailAction (varchar(10)), dbo.EmailRoutingMessage.SourceRoutingMessageId (bigint), and dbo.EmailRoutingMessage.DeliveryMessageId (nvarchar(320)). Apply them through the normal migration process before enabling the new compose actions. Each forwarded SMTP copy receives a fresh Message-ID recorded as DeliveryMessageId, so Outlook replies resolve back to the same conversation.

Review and apply the migration through the deployment process. Deploy Webservices, the compatible routing worker and API before enabling the matching Web flow. Keep the existing company routing mailbox configuration in place.

## Verification and limits

Inbox and Sent reuse the mailbox and conversation endpoints. Web sends `SentOnly=true` when listing Sent or opening a conversation from it. Sent lists the signed-in Agent's IMS Mail messages after routing records a send. It uses the same search, pagination, refresh and reader as Inbox and shows To and Cc recipients in the list. A send timestamp records submission to the mail server and does not confirm mailbox delivery.

Draft persistence and personal flag/pin state remain subsequent work. Regular file attachment controls and scheduling are hidden for routed composition.

Validation uses affected project builds and read-only lookup queries. Manual acceptance must cover mixed recipients, identical numeric IDs across types, leading-zero customer numbers, tenant/permission isolation, Bcc privacy, failed sends and existing customer communication. Focused API and application tests cover partial HTTP 200 responses, failed-recipient metadata, complete rejection, legacy success and stopping dispatch after partial delivery. Web tests and live email sends are excluded by the current validation instructions. The migration is prepared in source and has not been applied by this change.

Sending again after an uncertain transport failure can submit another message. Closing a composition does not cancel an email already submitted.

Reply actions reuse the shared docked/floating composer, signature, dirty-state protection, typed recipient selector and partial-delivery popup. The API authorizes the exact source message at submission. Mailbox and thread access check individual delivered recipients and recorded senders. Historical messages remain eligible when their source headers can be resolved.

## Per-agent mailbox state

The company database stores one `dbo.EmailRoutingMessageRelation` row per routing message and legacy agent. The routing worker creates these rows when it links a successful delivery. Routing retries preserve existing rows. A conversation move or restore changes that agent’s folder on every related message. Later replies inherit the same folder, including when a move and delivery overlap.

The Inbox bolds the subject and shows an unread indicator while any received message in the conversation is unread for that agent. Both actions use `POST api/v1/communications/conversations/{id}/messages/{messageId}/seen` with a JSON boolean as the request body. Opening an unread message sends `true`. Marking it unread sends `false` and returns the reader to the mailbox list after success. The API requires Communication Read and updates the authenticated agent's recipient row. Repeating the request returns 204. Sender and unrelated mailbox requests return 404. Seen is private to the agent. After a linked reply or reply-all is sent, the routing worker also marks the original message seen for the replying agent. For an external reply, the sender address must identify a single active legacy agent who received the original.

For a new tenant, run the standalone IMS Mail setup script with the schema helpers installed, then configure the shared mailbox and Graph subscription. Deploy the worker that writes directly to the relation table before dropping the old participant function in a database that previously used it. The worker account needs SELECT and INSERT on the relation table and UPDATE on its `IsSeen` column. The API mailbox writer needs SELECT/UPDATE and Webservices needs SELECT.

Check two agents receiving the same message, independently opening mail and moving the same conversation to different folders. Check that a reply inherits each agent’s folder, restore returns their thread to its default folders, and expanding one message leaves collapsed messages unread.

## Web architecture and refactor verification

CommunicationService keeps authenticated requests in BaseService. CommunicationMapper projects the distinct routed submission contract and mailbox UI models; PaginationMapper preserves the server page metadata. Recipient lookup keeps its existing typed recipient value and converts only the pagination envelope. Ordinary customer Email, SMS and e-Boks use their existing endpoints and compose definitions.

MessageComposeCoordinator owns session placement, send state and per-session workspace dirty scopes. Docked and floating sessions share the same draft and recipient-detail state. Completing, discarding or saving one session clears only that session's scope. Customer sessions retain their originating workspace; routed sessions belong to the Mail workspace. Authentication scope changes clear sessions and invalidate the shared email directory cache.

Routed reply preparation separates subject normalization, encoded quote metadata and typed recipient selection. Recipient searches retain cancellation, request versions and per-category loading, and selected identities are compared by type and ID across To, Cc and Bcc. The iframe sandbox, content security policy, HTML filtering and existing Index divider implementation remain in use. Product-specification persistence and export/import contracts are unaffected.

The Web Release solution build, including the existing stylesheet target, succeeds. Resource references, Danish Mail entries, generated translation accessors, CRLF formatting and the complete pending Mail diff were inspected. No automated tests or live email sends were performed. Interactive mailbox/thread paging, rapid searches, keyboard/focus behavior, permission changes, docking, unsaved-change dialogs, failed/partial sends and ordinary Email/SMS/e-Boks acceptance remain unverified in a browser because the browser-control process could not start. Backend delivery and deployment behavior were not exercised by this Web refactor.
