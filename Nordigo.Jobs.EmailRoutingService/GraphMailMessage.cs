using System.Text.Json.Serialization;

namespace Nordigo.Jobs.EmailRoutingService;

public sealed class GraphMailMessage
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("internetMessageId")]
    public string? InternetMessageId { get; set; }

    [JsonPropertyName("conversationId")]
    public string? ConversationId { get; set; }

    [JsonPropertyName("from")]
    public GraphRecipient? From { get; set; }

    [JsonPropertyName("sender")]
    public GraphRecipient? Sender { get; set; }

    [JsonPropertyName("toRecipients")]
    public List<GraphRecipient>? ToRecipients { get; set; }

    [JsonPropertyName("ccRecipients")]
    public List<GraphRecipient>? CcRecipients { get; set; }

    [JsonPropertyName("replyTo")]
    public List<GraphRecipient>? ReplyTo { get; set; }

    [JsonPropertyName("subject")]
    public string? Subject { get; set; }

    [JsonPropertyName("body")]
    public GraphMessageBody? Body { get; set; }

    [JsonPropertyName("receivedDateTime")]
    public DateTimeOffset? ReceivedDateTime { get; set; }

    [JsonPropertyName("internetMessageHeaders")]
    public List<GraphMessageHeader>? InternetMessageHeaders { get; set; }

    [JsonPropertyName("hasAttachments")]
    public bool HasAttachments { get; set; }
}

public sealed class GraphRecipient
{
    [JsonPropertyName("emailAddress")]
    public GraphEmailAddress? EmailAddress { get; set; }
}

public sealed class GraphEmailAddress
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("address")]
    public string? Address { get; set; }
}

public sealed class GraphMessageBody
{
    [JsonPropertyName("contentType")]
    public string? ContentType { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }
}

public sealed class GraphMessageHeader
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }
}
