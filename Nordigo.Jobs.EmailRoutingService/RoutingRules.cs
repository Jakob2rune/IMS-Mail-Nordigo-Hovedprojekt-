using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Nordigo.Jobs.EmailRoutingService;

public static class RoutingRules
{
    private const string REPLY_ADDRESS_TAG = "+Reply.";

    internal static string? FindReplyAddress(GraphMailMessage email, MailAddress mailbox)
    {
        string prefix = mailbox.User + REPLY_ADDRESS_TAG;
        string? replyAddress = null;
        foreach (GraphRecipient recipient in (email.ToRecipients ?? []).Concat(email.CcRecipients ?? []))
        {
            if (!MailAddress.TryCreate(recipient?.EmailAddress?.Address, out MailAddress? address)
                || !address.Host.Equals(mailbox.Host, StringComparison.OrdinalIgnoreCase)
                || !address.User.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Guid.TryParseExact(address.User.AsSpan(prefix.Length), "N", out Guid requestId) || requestId == Guid.Empty)
                throw new RoutingHoldException("The reply address is invalid.");

            string candidate = prefix + requestId.ToString("N") + "@" + mailbox.Host;
            if (replyAddress is not null && !replyAddress.Equals(candidate, StringComparison.Ordinal))
                throw new RoutingHoldException("The reply source is ambiguous.");

            replyAddress = candidate;
        }

        return replyAddress;
    }

    internal static string? RelayReference(GraphMailMessage email, string directParent)
    {
        string? references = email.InternetMessageHeaders?
            .FirstOrDefault(header => string.Equals(header.Name, "References", StringComparison.OrdinalIgnoreCase))?.Value;
        if (string.IsNullOrWhiteSpace(references))
            return null;

        string[] ids = references.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (ids.Length < 2 || ids[^1] != directParent)
            return null;

        return ids[^2];
    }

    internal static bool IsMailboxConfigured(Guid tenant, Guid mailbox, string? address)
    {
        if (tenant == Guid.Empty)
        {
            return false;
        }

        if (mailbox == Guid.Empty)
        {
            return false;
        }

        if (!MailAddress.TryCreate(address, out var parsed))
        {
            return false;
        }

        if (parsed.Address != address)
        {
            return false;
        }

        return !parsed.User.Contains('+');
    }

    public static (string? CustomerNumber, int? AgentId, string ReplyTo) GetRoute(GraphMailMessage email, string sharedMailbox)
    {
        var mailbox = new MailAddress(sharedMailbox);
        var routes = new List<(string? CustomerNumber, int? AgentId, string ReplyTo)>();
        foreach (var recipient in (email.ToRecipients ?? []).Concat(email.CcRecipients ?? []))
        {
            if (!MailAddress.TryCreate(recipient?.EmailAddress?.Address, out var address))
            {
                continue;
            }

            if (!address.Host.Equals(mailbox.Host, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!address.User.StartsWith(mailbox.User + "+", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var number = address.User[(mailbox.User.Length + 1)..];
            if (number.StartsWith("Agent", StringComparison.OrdinalIgnoreCase))
            {
                var id = number[5..];
                if (id.Length == 0 || !id.All(char.IsAsciiDigit) || !int.TryParse(id, out var agentId) || agentId <= 0)
                    throw new RoutingHoldException("Invalid agent ID in plus address.");
                routes.Add((null, agentId, address.Address));
                continue;
            }
            if (number.Length is < 1 or > 20)
            {
                throw new RoutingHoldException("Invalid customer number in plus address.");
            }       

            if (!number.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                throw new RoutingHoldException("Invalid customer number in plus address.");
            }

            routes.Add((number, null, address.Address));
        }
        var distinct = routes.DistinctBy(r => r.ReplyTo, StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count != 1)
        {
            throw new RoutingHoldException("Expected exactly one routing plus address.");
        }
        return distinct[0];
    }

    public static (string InReplyTo, string References) ReplyHeaders(string parent, string references)
    {
        const string MESSAGE_ID_PATTERN = @"\A<[^<>\s@]+@[^<>\s@]+>\z";
        if (!Regex.IsMatch(parent, MESSAGE_ID_PATTERN, RegexOptions.None, TimeSpan.FromSeconds(1)) || parent.Any(char.IsControl))
            throw new RoutingHoldException("The source message has an invalid Message-ID.");
        IEnumerable<string> chain = references.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(id => Regex.IsMatch(id, MESSAGE_ID_PATTERN, RegexOptions.None, TimeSpan.FromSeconds(1)) && id != parent);
        return (parent, string.Join(" ", chain.Distinct().Append(parent)));
    }

    public static (string InReplyTo, string References) ThreadHeaders(GraphMailMessage email)
    {
        string Normalize(string? value)
        {
            var unfolded = Regex.Replace(value ?? "", @"\r\n[ \t]+", " ");
            return unfolded.Replace('\t', ' ').Trim(' ');
        }

        const string id = @"<[^<>\s@]+@[^<>\s@]+>";
        var parent = Normalize(email.InternetMessageId);
        var referencesHeader = email.InternetMessageHeaders?
            .FirstOrDefault(header => string.Equals(header.Name, "References", StringComparison.OrdinalIgnoreCase));
        var references = Normalize(referencesHeader?.Value);

        if (!Regex.IsMatch(parent, @"\A" + id + @"\z"))
        {
            throw new RoutingHoldException("Missing or malformed threading metadata.");
        }

        if (references.Length > 0 && !Regex.IsMatch(references, @"\A" + id + @"(?: +" + id + @")*\z"))
        {
            throw new RoutingHoldException("Missing or malformed threading metadata.");
        }

        if (parent.Any(char.IsControl))
        {
            throw new RoutingHoldException("Missing or malformed threading metadata.");
        }

        if (references.Any(char.IsControl))
        {
            throw new RoutingHoldException("Missing or malformed threading metadata.");
        }

        if (references.Length == 0)
        {
            return (parent, parent);
        }

        return (parent, references + " " + parent);
    }

    public static string HtmlBody(GraphMailMessage email)
    {
        if (string.Equals(email.Body?.ContentType, "html", StringComparison.OrdinalIgnoreCase))
        {
            return email.Body?.Content ?? string.Empty;
        }

        return "<pre>" + WebUtility.HtmlEncode(email.Body?.Content ?? string.Empty) + "</pre>";
    }

    public static bool IsReply(GraphMailMessage email) => email.InternetMessageHeaders?.Any(header =>
        string.Equals(header.Name, "In-Reply-To", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(header.Value)) == true;

    public static (string Address, string Direction) ResolveDelivery(string? sender, string? originator, string? savedRecipient,
        string currentRecipient, string sharedMailbox, string? serviceSender, bool internalConversation = false)
    {
        var originatorAddress = ParticipantAddress(originator, sharedMailbox, serviceSender);
        var recipientAddress = ParticipantAddress(savedRecipient, sharedMailbox, serviceSender);

        if (string.Equals(originatorAddress, recipientAddress, StringComparison.OrdinalIgnoreCase))
            throw new RoutingHoldException("Conversation participants must be distinct.");

        if (!string.Equals(recipientAddress, currentRecipient.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new RoutingHoldException("Recipient email address changed; review the conversation before sending.");

        if (string.Equals(sender?.Trim(), originatorAddress, StringComparison.OrdinalIgnoreCase))
            return (recipientAddress, internalConversation ? "internal" : "outbound");

        if (string.Equals(sender?.Trim(), recipientAddress, StringComparison.OrdinalIgnoreCase))
            return (originatorAddress, internalConversation ? "internal" : "inbound");

        throw new RoutingHoldException("Sender is not a conversation participant.");
    }

    private static string ParticipantAddress(string? value, string sharedMailbox, string? serviceSender)
    {
        value = value?.Trim();

        if (!MailAddress.TryCreate(value, out var address) || address.Address != value)
            throw new RoutingHoldException("Conversation participant address is invalid.");

        var mailbox = new MailAddress(sharedMailbox);

        if (string.Equals(value, serviceSender, StringComparison.OrdinalIgnoreCase))
            throw new RoutingHoldException("Service sender cannot be a conversation participant.");

        if (address.Host.Equals(mailbox.Host, StringComparison.OrdinalIgnoreCase) &&
            (address.User.Equals(mailbox.User, StringComparison.OrdinalIgnoreCase) ||
             address.User.StartsWith(mailbox.User + "+", StringComparison.OrdinalIgnoreCase)))
            throw new RoutingHoldException("Routing mailbox cannot be a conversation participant.");

        return value!;
    }

    public static bool IsAutomatic(GraphMailMessage email)
    {
        foreach (var header in email.InternetMessageHeaders ?? [])
        {
            if (header.Name?.Equals("Auto-Submitted", StringComparison.OrdinalIgnoreCase) == true &&
                !string.Equals(header.Value?.Trim(), "no", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (header.Name?.Equals("Return-Path", StringComparison.OrdinalIgnoreCase) == true &&
                header.Value?.Trim() == "<>")
            {
                return true;
            }
        }

        return false;
    }
}

public sealed class RoutingHoldException(string message) : Exception(message);
