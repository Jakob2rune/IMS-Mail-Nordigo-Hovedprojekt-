using System.Text.Json;
using System.Net;
using System.Net.Http.Json;

namespace Nordigo.Jobs.EmailRoutingService;

internal static class SelfTest
{
    public static async Task RunAsync()
    {
        await CheckSubscriptionRenewalAsync();
        CheckAgentRouting();
        var thread = new GraphMailMessage { InternetMessageId = "<parent@example.com>",
            InternetMessageHeaders = [new() { Name = "References", Value = "<root@example.com>\r\n <earlier@example.com>" }] };
        var headers = RoutingRules.ThreadHeaders(thread);
        if (headers.InReplyTo != "<parent@example.com>")
        {
            throw new Exception("Thread ancestry was not preserved.");
        }

        if (headers.References != "<root@example.com> <earlier@example.com> <parent@example.com>")
        {
            throw new Exception("Thread ancestry was not preserved.");
        }
        foreach (var invalid in new string?[] { null, "", "invalid", "<a@example.com>\r\nBcc: other@example.com" })
        {
            thread.InternetMessageId = invalid;
            try
            {
                RoutingRules.ThreadHeaders(thread);
            }
            catch (RoutingHoldException)
            {
                continue;
            }
            throw new Exception("Invalid threading metadata was accepted.");
        }
        const string testSetting = "CLIENT_SECRET";
        foreach (var missing in new string?[] { null, "", "   " })
        {
            try
            {
                Program.Required(missing, testSetting);
            }
            catch (InvalidOperationException ex) when (ex.Message == $"Missing job setting '{testSetting}'.")
            {
                continue;
            }
            throw new Exception("Missing settings must identify the setting without exposing a value.");
        }
        if (Program.Required("configured-value", testSetting) != "configured-value")
        {
            throw new Exception("Configured setting was not read.");
        }

        var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var mailboxId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        if (!RoutingRules.IsMailboxConfigured(tenantId, mailboxId, "IMS@example.com"))
        {
            throw new Exception("Database mailbox configuration requires both directory IDs and a base address.");
        }

        if (RoutingRules.IsMailboxConfigured(Guid.Empty, mailboxId, "IMS@example.com"))
        {
            throw new Exception("Database mailbox configuration requires both directory IDs and a base address.");
        }

        if (RoutingRules.IsMailboxConfigured(tenantId, Guid.Empty, "IMS@example.com"))
        {
            throw new Exception("Database mailbox configuration requires both directory IDs and a base address.");
        }
        foreach (var invalidAddress in new string?[] { null, "", "invalid", "IMS+10009@example.com", "Mailbox <IMS@example.com>" })
            if (RoutingRules.IsMailboxConfigured(tenantId, mailboxId, invalidAddress))
            {
                throw new Exception("Invalid shared mailbox address was accepted.");
            }

        var work = new MailNotification("tenant", "mailbox", "id/with+symbols=");
        var url = Program.MessageUrl(work, "tenant", "mailbox");
        if (!url.StartsWith("https://graph.microsoft.com/v1.0/users/mailbox/messages/id%2Fwith%2Bsymbols%3D?"))
        {
            throw new Exception("Message ID must remain a single URL segment.");
        }
        foreach (var invalid in new[] { work with { TenantId = "other" }, work with { MailboxId = "other" }, work with { MessageId = "" } })
        {
            try
            {
                Program.MessageUrl(invalid, "tenant", "mailbox");
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            throw new Exception("Invalid notification was accepted.");
        }
        const string response = """
            {
              "id": "message-id",
              "internetMessageId": "<message@example.com>",
              "conversationId": "conversation-id",
              "from": { "emailAddress": { "name": "Customer", "address": "customer@example.com" } },
              "sender": { "emailAddress": { "address": "sender@example.com" } },
              "toRecipients": [{ "emailAddress": { "address": "IMS+10009@example.com" } }],
              "ccRecipients": [],
              "replyTo": [{ "emailAddress": { "address": "reply@example.com" } }],
              "subject": "Customer reply",
              "body": { "contentType": "html", "content": "<p>Hello</p>" },
              "receivedDateTime": "2026-10-28T10:00:00Z",
              "internetMessageHeaders": [{ "name": "In-Reply-To", "value": "<original@example.com>" }],
              "hasAttachments": true
            }
            """;
        var email = JsonSerializer.Deserialize<GraphMailMessage>(response)!;
        if (email.Id != "message-id")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.InternetMessageId != "<message@example.com>")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.ConversationId != "conversation-id")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.Subject != "Customer reply")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.From?.EmailAddress?.Name != "Customer")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.From.EmailAddress.Address != "customer@example.com")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.Sender?.EmailAddress?.Address != "sender@example.com")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.ToRecipients?.Single().EmailAddress?.Address != "IMS+10009@example.com")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.CcRecipients?.Count != 0)
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.ReplyTo?.Single().EmailAddress?.Address != "reply@example.com")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.Body?.ContentType != "html")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.Body.Content != "<p>Hello</p>")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.ReceivedDateTime != new DateTimeOffset(2026, 10, 28, 10, 0, 0, TimeSpan.Zero))
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.InternetMessageHeaders?.Single().Name != "In-Reply-To")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (email.InternetMessageHeaders.Single().Value != "<original@example.com>")
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        if (!email.HasAttachments)
        {
            throw new Exception("Graph email fields were not deserialized correctly.");
        }

        using var queued = JsonDocument.Parse(JsonSerializer.Serialize(new { Message = email }));
        var message = queued.RootElement.GetProperty("Message");
        if (message.GetProperty("id").GetString() != "message-id")
        {
            throw new Exception("Queued email must retain Graph property names and routing data.");
        }

        if (message.GetProperty("toRecipients")[0].GetProperty("emailAddress").GetProperty("address").GetString() != "IMS+10009@example.com")
        {
            throw new Exception("Queued email must retain Graph property names and routing data.");
        }

        if (message.GetProperty("body").GetProperty("content").GetString() != "<p>Hello</p>")
        {
            throw new Exception("Queued email must retain Graph property names and routing data.");
        }

        if (JsonSerializer.Deserialize<GraphMailMessage>("{}")!.Id != null)
        {
            throw new Exception("Missing Graph message ID must remain detectable.");
        }
        var routingEmail = new GraphMailMessage
        {
            ToRecipients = [new() { EmailAddress = new() { Address = "IMS+00123@example.com" } }],
            From = new() { EmailAddress = new() { Address = "agent@example.com" } },
            Body = new() { ContentType = "text", Content = "<not html>" }
        };
        var route = RoutingRules.GetRoute(routingEmail, "IMS@example.com");
        if (route.CustomerNumber != "00123" || route.AgentId != null)
        {
            throw new Exception("Plus routing must preserve the customer number and Reply-To.");
        }

        if (route.ReplyTo != "IMS+00123@example.com")
        {
            throw new Exception("Plus routing must preserve the customer number and Reply-To.");
        }
        if (RoutingRules.HtmlBody(routingEmail) != "<pre>&lt;not html&gt;</pre>")
        {
            throw new Exception("Plain-text email must be escaped for the HTML sending API.");
        }
        if (RoutingRules.IsAutomatic(routingEmail) || RoutingRules.IsReply(routingEmail))
            throw new Exception("Original message incorrectly classified.");
        routingEmail.InternetMessageHeaders = [new() { Name = "In-Reply-To", Value = "<original@example.com>" }];
        if (!RoutingRules.IsReply(routingEmail) || RoutingRules.IsAutomatic(routingEmail))
            throw new Exception("A reply is not an automatic message.");
        foreach (var header in new[] {
            new GraphMessageHeader { Name = "Auto-Submitted", Value = "auto-replied" },
            new GraphMessageHeader { Name = "Return-Path", Value = "<>" } })
        {
            routingEmail.InternetMessageHeaders = [header];
            if (!RoutingRules.IsAutomatic(routingEmail))
                throw new Exception("Automatic message or bounce must be detected.");
        }
        if (RoutingRules.ResolveDelivery("test0@example.test", "test0@example.test",
            "customer@example.com", "customer@example.com", "ims@example.com", "system@example.com")
            != ("customer@example.com", "outbound"))
            throw new Exception("An external sender must be able to initiate a customer conversation.");
        foreach (var sender in new[] { "AGENT@example.com", " customer@example.com " })
        {
            var expected = sender.Trim().StartsWith("AGENT", StringComparison.OrdinalIgnoreCase)
                ? "customer@example.com" : "agent@example.com";
            if (RoutingRules.ResolveDelivery(sender, "agent@example.com", "customer@example.com",
                "CUSTOMER@example.com", "ims@example.com", "system@example.com") !=
                (expected, expected == "customer@example.com" ? "outbound" : "inbound"))
                throw new Exception("Replies must reach the opposite participant.");
        }
        foreach (var values in new[] {
            ("outsider@example.com", "agent@example.com", "customer@example.com", "customer@example.com"),
            ("agent@example.com", "agent@example.com", "customer@example.com", "changed@example.com"),
            ("customer@example.com", "agent@example.com", "customer@example.com", "changed@example.com"),
            ("customer@example.com", "customer@example.com", "customer@example.com", "customer@example.com"),
            ("customer@example.com", "ims+123@example.com", "customer@example.com", "customer@example.com"),
            ("customer@example.com", "system@example.com", "customer@example.com", "customer@example.com"),
            ("customer@example.com", "invalid", "customer@example.com", "customer@example.com") })
        {
            try
            {
                RoutingRules.ResolveDelivery(values.Item1, values.Item2, values.Item3, values.Item4,
                    "ims@example.com", "system@example.com");
            }
            catch (RoutingHoldException)
            {
                continue;
            }
            throw new Exception("Unsafe relay destination must be held.");
        }
        foreach (var addresses in new[]
        {
            new[] { "IMS@example.com" }, new[] { "IMS+123@other.example" },
            new[] { "IMS+@example.com" }, new[] { "IMS+123@example.com", "IMS+456@example.com" }
        })
        {
            routingEmail.ToRecipients = addresses.Select(a => new GraphRecipient { EmailAddress = new() { Address = a } }).ToList();
            try
            {
                RoutingRules.GetRoute(routingEmail, "IMS@example.com");
            }
            catch (RoutingHoldException)
            {
                continue;
            }
            throw new Exception("Invalid or ambiguous plus address was accepted.");
        }
        await CheckInlineImagesAsync();
        Console.WriteLine("Email routing self-tests passed.");
    }

    private static void CheckAgentRouting()
    {
        GraphMailMessage Message(params string[] addresses) => new()
        {
            ToRecipients = addresses.Select(address => new GraphRecipient
                { EmailAddress = new() { Address = address } }).ToList()
        };

        foreach (var suffix in new[] { "Agent1234", "agent1234", "AGENT001234" })
        {
            var address = $"ims+{suffix}@example.com";
            var route = RoutingRules.GetRoute(Message(address), "ims@example.com");
            if (route != (null, 1234, address))
                throw new Exception("Agent routes must select Agent.ID and preserve Reply-To.");
        }
        var cc = Message("someone@example.com");
        cc.CcRecipients = Message("ims+Agent46@example.com").ToRecipients;
        if (RoutingRules.GetRoute(cc, "ims@example.com").AgentId != 46)
            throw new Exception("Agent routes must also be recognized in Cc.");

        foreach (var addresses in new[]
        {
            new[] { "ims+Agent@example.com" }, new[] { "ims+Agent0@example.com" },
            new[] { "ims+Agent-1@example.com" }, new[] { "ims+Agent12x@example.com" },
            new[] { "ims+Agent2147483648@example.com" },
            new[] { "ims+Agent1234@other.example" },
            new[] { "ims+Agent1234@example.com", "ims+DK-10009@example.com" },
            new[] { "ims+Agent1234@example.com", "ims+Agent46@example.com" }
        })
        {
            try { RoutingRules.GetRoute(Message(addresses), "ims@example.com"); }
            catch (RoutingHoldException) { continue; }
            throw new Exception("Invalid or ambiguous agent route must be held, never fall back to a customer.");
        }

        foreach (var sender in new[] { "first@example.com", "SECOND@example.com" })
        {
            var expected = sender == "first@example.com" ? "second@example.com" : "first@example.com";
            if (RoutingRules.ResolveDelivery(sender, "first@example.com", "second@example.com",
                "second@example.com", "ims@example.com", "system@example.com", true) != (expected, "internal"))
                throw new Exception("Agent conversation replies must reach the opposite participant and remain internal.");
        }
        foreach (var values in new[]
        {
            ("outsider@example.com", "second@example.com", "second@example.com"),
            ("first@example.com", "second@example.com", "changed@example.com"),
            ("first@example.com", "ims+Agent46@example.com", "ims+Agent46@example.com"),
            ("first@example.com", "system@example.com", "system@example.com"),
            ("first@example.com", "invalid", "invalid"),
            ("first@example.com", "first@example.com", "first@example.com")
        })
        {
            try
            {
                RoutingRules.ResolveDelivery(values.Item1, "first@example.com", values.Item2,
                    values.Item3, "ims@example.com", "system@example.com", true);
            }
            catch (RoutingHoldException) { continue; }
            throw new Exception("Agent routing must retain participant and loop protection.");
        }
    }

    private static async Task CheckInlineImagesAsync()
    {
        const string messageUrl = "https://graph.microsoft.com/v1.0/users/mailbox/messages/message?$select=id,body";
        const string collectionUrl = "https://graph.microsoft.com/v1.0/users/mailbox/messages/message/attachments";
        const string originalBody = "<p>First uses cid: references</p><img src='CID:logo%40test'><img src=\"cid:other\"><img src=\"cid:logo@test\">";
        var firstBytes = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==");
        var secondBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWQAAAABJRU5ErkJggg==");

        Dictionary<string, object?> Picture(string id, string contentId, byte[]? bytes, string mime = "image/gif",
            bool inline = true) => new()
        {
            ["@odata.type"] = "#microsoft.graph.fileAttachment", ["id"] = id,
            ["contentType"] = mime, ["isInline"] = inline,
            ["contentId"] = contentId, ["contentBytes"] = bytes
        };

        HttpResponseMessage Response(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        GraphMailMessage Message(string body = originalBody, bool hasAttachments = false) => new()
        {
            Body = new() { ContentType = "html", Content = body }, HasAttachments = hasAttachments
        };

        var calls = new List<string>();
        using var pagedGraph = new HttpClient(new FakeGraphHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            calls.Add(url);
            if (url.Contains("$skiptoken=second", StringComparison.Ordinal))
                return Response(new { value = new[]
                {
                    Picture("two", "other", secondBytes, "image/png"),
                    Picture("unused", "old-signature", firstBytes, "image/svg+xml")
                } });
            if (request.RequestUri.AbsolutePath.EndsWith("/attachments", StringComparison.Ordinal))
                return Response(new Dictionary<string, object?>
                {
                    ["value"] = new[] { Picture("one", "<logo@test>", firstBytes) },
                    ["@odata.nextLink"] = collectionUrl + "?$skiptoken=second"
                });
            throw new Exception("Unexpected Graph request.");
        }));
        var email = Message();
        var prepared = await InlineImages.PrepareBodyAsync(pagedGraph, messageUrl, email);
        var firstData = "data:image/gif;base64," + Convert.ToBase64String(firstBytes);
        var secondData = "data:image/png;base64," + Convert.ToBase64String(secondBytes);
        var expected = $"<p>First uses cid: references</p><img src=\"{firstData}\"><img src=\"{secondData}\"><img src=\"{firstData}\">";
        if (prepared != expected || calls.Count != 2 || email.Body!.Content != originalBody)
            throw new Exception("Inline pictures must be embedded across pages even when hasAttachments is false, preserving the original email.");
        calls.Clear();
        if (await InlineImages.PrepareBodyAsync(pagedGraph, messageUrl, Message(hasAttachments: true)) != expected)
            throw new Exception("Inline-only messages with hasAttachments=true must also be supported.");
        calls.Clear();
        var plain = new GraphMailMessage { Body = new() { ContentType = "text", Content = "Use cid: in <img src='cid:example'>" } };
        if (await InlineImages.PrepareBodyAsync(pagedGraph, messageUrl, plain) != RoutingRules.HtmlBody(plain) || calls.Count != 0)
            throw new Exception("Messages without pictures must not make attachment requests.");
        const string textOnly = "<p>Use cid: for pictures.</p><img alt=\"src='cid:example'\" src=\"https://example.com/logo.png\">";
        if (await InlineImages.PrepareBodyAsync(pagedGraph, messageUrl, Message(textOnly)) != textOnly || calls.Count != 0)
            throw new Exception("Literal cid text and other attributes must not trigger picture downloads.");
        const string unquoted = "<IMG alt=\"source > cid: text\" SRC=cid:logo%40test>";
        if (await InlineImages.PrepareBodyAsync(pagedGraph, messageUrl, Message(unquoted)) !=
            $"<IMG alt=\"source > cid: text\" SRC=\"{firstData}\">")
            throw new Exception("Image source conversion must preserve other attributes and handle unquoted CIDs.");

        async Task MustHoldAsync(GraphMailMessage input, Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            using var graph = new HttpClient(new FakeGraphHandler(respond));
            try
            {
                await InlineImages.PrepareBodyAsync(graph, messageUrl, input);
            }
            catch (RoutingHoldException)
            {
                return;
            }
            throw new Exception("Missing, ambiguous, unsupported or oversized pictures must be held.");
        }

        foreach (var invalid in new[]
        {
            Picture("one", "logo@test", null, inline: false),
            Picture("one", "logo@test", null, "image/svg+xml"),
            Picture("one", "logo@test", new byte[InlineImages.MaxPictureBytes + 1])
        })
            await MustHoldAsync(Message(hasAttachments: true), _ => Response(new { value = new[] { invalid } }));

        await MustHoldAsync(Message(), _ => Response(new { value = Array.Empty<object>() }));
        await MustHoldAsync(Message("<p>Attachment enclosed</p>", hasAttachments: true),
            _ => Response(new { value = Array.Empty<object>() }));
        await MustHoldAsync(Message(), _ => Response(new { value = new[] { Picture("one", "missing", firstBytes) } }));
        await MustHoldAsync(Message(), _ => Response(new { value = new[] { Picture("one", "logo@test", null) } }));
        await MustHoldAsync(Message(), _ => Response(new
        {
            value = new[] { Picture("one", "logo@test", firstBytes), Picture("two", "logo@test", firstBytes) }
        }));
        await MustHoldAsync(Message(), _ => Response(new
        {
            value = Enumerable.Range(0, 21).Select(i => Picture(i.ToString(), "unused" + i, firstBytes)).ToArray()
        }));
        await MustHoldAsync(Message(), request =>
        {
            if (request.RequestUri!.Host != "graph.microsoft.com")
                throw new Exception("Graph credentials must never be forwarded to another host.");
            return Response(new Dictionary<string, object?>
            {
                ["value"] = Array.Empty<object>(), ["@odata.nextLink"] = "https://other.example/attachments"
            });
        });
        await MustHoldAsync(Message(), _ => Response(new Dictionary<string, object?>
        {
            ["value"] = Array.Empty<object>(), ["@odata.nextLink"] = messageUrl.Replace("/message?", "/other?")
        }));
        await MustHoldAsync(Message(), _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not JSON")
        });
        using var unavailableGraph = new HttpClient(new FakeGraphHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        try
        {
            await InlineImages.PrepareBodyAsync(unavailableGraph, messageUrl, Message());
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            return;
        }
        throw new Exception("Transient Graph failures must remain retryable before sending.");
    }

    private static async Task CheckSubscriptionRenewalAsync()
    {
        var now = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        var id = Guid.NewGuid();
        var renewedUntil = now.AddDays(6).AddHours(23);
        foreach (var remaining in new[] { TimeSpan.FromDays(7), TimeSpan.FromDays(6),
            TimeSpan.FromDays(6) - TimeSpan.FromTicks(1), TimeSpan.FromHours(72), TimeSpan.FromHours(48), TimeSpan.FromHours(1) })
        {
            var calls = new List<HttpMethod>();
            using var graph = new HttpClient(new FakeGraphHandler(request =>
            {
                calls.Add(request.Method);
                if (request.RequestUri!.AbsoluteUri != $"https://graph.microsoft.com/v1.0/subscriptions/{id:D}")
                    throw new Exception("Renewal must target the existing subscription.");
                if (request.Method == HttpMethod.Patch)
                {
                    using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                    if (body.RootElement.EnumerateObject().Count() != 1 ||
                        body.RootElement.GetProperty("expirationDateTime").GetDateTimeOffset() != renewedUntil)
                        throw new Exception("Renewal must only extend the expiry to six days and 23 hours from now.");
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { id, expirationDateTime = request.Method == HttpMethod.Get ? now + remaining : renewedUntil })
                };
            }));
            var expiry = await SubscriptionRenewal.RenewSubscriptionAsync(graph, id, now);
            if (remaining < TimeSpan.FromDays(6))
            {
                if (expiry != renewedUntil || !calls.SequenceEqual(new[] { HttpMethod.Get, HttpMethod.Patch }))
                    throw new Exception("A subscription near expiry must be renewed once with the same ID.");
            }
            else if (expiry != null || !calls.SequenceEqual(new[] { HttpMethod.Get }))
                throw new Exception("A subscription with at least six days left must not be patched.");
        }

        foreach (var failOnPatch in new[] { false, true })
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.ServiceUnavailable })
        {
            using var graph = new HttpClient(new FakeGraphHandler(request =>
                !failOnPatch || request.Method == HttpMethod.Patch
                    ? new HttpResponseMessage(status)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { expirationDateTime = now.AddHours(1) }) }));
            try
            {
                await SubscriptionRenewal.RenewSubscriptionAsync(graph, id, now);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == status)
            {
                continue;
            }
            throw new Exception("Graph renewal failures must be reported without creating a replacement.");
        }

        foreach (var invalidRenewal in new[] { "expired", "wrongId", "shortExpiry", "atRenewalThreshold" })
        {
            using var graph = new HttpClient(new FakeGraphHandler(request =>
            {
                if (invalidRenewal == "expired" && request.Method != HttpMethod.Get)
                    throw new Exception("Expired subscriptions require manual replacement.");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        id = request.Method == HttpMethod.Patch && invalidRenewal == "wrongId" ? Guid.NewGuid() : id,
                        expirationDateTime = invalidRenewal == "expired" ? now :
                            request.Method == HttpMethod.Get ? now.AddHours(1) :
                            invalidRenewal == "shortExpiry" ? now.AddDays(6).AddTicks(-1) :
                            invalidRenewal == "atRenewalThreshold" ? now.AddDays(6) : renewedUntil
                    })
                };
            }));
            try
            {
                await SubscriptionRenewal.RenewSubscriptionAsync(graph, id, now);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            throw new Exception("Expired subscriptions and invalid renewal responses must be reported.");
        }
    }

    private sealed class FakeGraphHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
