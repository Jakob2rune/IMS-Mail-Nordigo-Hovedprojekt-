using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Nordigo.Jobs.EmailRoutingService;

internal static class InlineImages
{
    internal const int MaxPictureBytes = 5 * 1024 * 1024;
    private const int MaxPictures = 20;
    private const int MaxBodyCharacters = 8 * 1024 * 1024;
    private static readonly Regex ImageReferences = new(
        """(?<prefix><(?:img|v:imagedata)\b(?:[^"'<>]|"[^"]*"|'[^']*')*?\s+src\s*=\s*)(?:"cid:(?<id>[^"]*)"|'cid:(?<id>[^']*)'|cid:(?<id>[^\s>]+))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    internal static bool RequiresDownload(GraphMailMessage email) => email.HasAttachments ||
        (string.Equals(email.Body?.ContentType, "html", StringComparison.OrdinalIgnoreCase) &&
         ImageReferences.IsMatch(email.Body?.Content ?? string.Empty));

    internal static async Task<string> PrepareBodyAsync(HttpClient graph, string messageUrl, GraphMailMessage email)
    {
        var body = RoutingRules.HtmlBody(email);
        if (!RequiresDownload(email))
            return body;

        var collectionUrl = new Uri(messageUrl).GetLeftPart(UriPartial.Path) + "/attachments";
        string? pageUrl = collectionUrl + "?$top=20";
        var pages = new HashSet<string>(StringComparer.Ordinal);
        var referencedIds = ImageReferences.Matches(body).Select(ContentId).ToHashSet(StringComparer.Ordinal);
        var pictures = new Dictionary<string, string>(StringComparer.Ordinal);
        var pictureCount = 0;
        long downloadedBytes = 0;
        while (pageUrl != null)
        {
            // Keep the bearer token on this message's attachment collection when following pagination.
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri) ||
                pageUri.GetLeftPart(UriPartial.Path) != collectionUrl ||
                !pages.Add(pageUrl) || pages.Count > MaxPictures)
                throw new RoutingHoldException("Invalid inline-picture pagination response.");

            var page = await ReadPageAsync(graph, pageUrl);
            if (page.Items == null)
                throw new RoutingHoldException("Graph attachment list is missing.");

            foreach (var attachment in page.Items)
            {
                // Regular attachments remain held until their forwarding is implemented.
                if (attachment == null || attachment.Type?.TrimStart('#') != "microsoft.graph.fileAttachment" || !attachment.IsInline)
                    throw new RoutingHoldException("Regular attachments require manual handling.");
                downloadedBytes += attachment.ContentBytes?.Length ?? 0;
                if (++pictureCount > MaxPictures || downloadedBytes > MaxPictureBytes)
                    throw new RoutingHoldException("Inline pictures exceed the 20-picture or 5 MB limit.");

                var contentId = attachment.ContentId?.Trim().Trim('<', '>');
                if (string.IsNullOrEmpty(contentId) || !referencedIds.Contains(contentId))
                    continue;
                if (attachment.ContentType?.ToLowerInvariant() is not ("image/png" or "image/jpeg" or "image/gif") ||
                    attachment.ContentBytes == null || attachment.ContentBytes.Length == 0)
                    throw new RoutingHoldException("Referenced inline picture must contain PNG, JPEG or GIF image data.");
                if (!pictures.TryAdd(contentId,
                    $"data:{attachment.ContentType.ToLowerInvariant()};base64,{Convert.ToBase64String(attachment.ContentBytes)}"))
                    throw new RoutingHoldException("Inline picture content ID is ambiguous.");
            }
            pageUrl = page.NextLink;
        }
        if (pictureCount == 0 && email.HasAttachments)
            throw new RoutingHoldException("Message reports attachments, but Graph returned none; manual review is required.");
        long expandedLength = body.Length;
        if (expandedLength > MaxBodyCharacters)
            throw new RoutingHoldException("Email body exceeds the 8 MB character limit.");
        return ImageReferences.Replace(body, reference =>
        {
            if (!pictures.TryGetValue(ContentId(reference), out var dataUri))
                throw new RoutingHoldException("An inline picture referenced by the body could not be found.");
            var prefix = reference.Groups["prefix"].Value;
            expandedLength += prefix.Length + dataUri.Length + 2 - reference.Length;
            if (expandedLength > MaxBodyCharacters)
                throw new RoutingHoldException("Email body with embedded pictures exceeds the 8 MB character limit.");
            // WebServices' existing embedded-image handler expects double-quoted data URIs.
            return prefix + "\"" + dataUri + "\"";
        });
    }

    private static string ContentId(Match reference) =>
        Uri.UnescapeDataString(WebUtility.HtmlDecode(reference.Groups["id"].Value));

    private static async Task<AttachmentPage> ReadPageAsync(HttpClient graph, string url)
    {
        const int maxBytes = MaxPictureBytes * 4 / 3 + 128 * 1024;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await graph.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new RoutingHoldException("Graph picture response exceeds the size limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var bytes = new byte[maxBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, timeout.Token);
        if (count > maxBytes)
            throw new RoutingHoldException("Graph picture response exceeds the size limit.");
        try
        {
            return JsonSerializer.Deserialize<AttachmentPage>(bytes.AsSpan(0, count))
                ?? throw new RoutingHoldException("Graph picture response is missing.");
        }
        catch (JsonException)
        {
            throw new RoutingHoldException("Graph picture response is malformed.");
        }
    }

    private sealed class AttachmentPage
    {
        [JsonPropertyName("value")]
        public List<GraphAttachment>? Items { get; set; }

        [JsonPropertyName("@odata.nextLink")]
        public string? NextLink { get; set; }
    }

    private sealed class GraphAttachment
    {
        [JsonPropertyName("@odata.type")]
        public string? Type { get; set; }
        [JsonPropertyName("contentType")]
        public string? ContentType { get; set; }
        [JsonPropertyName("isInline")]
        public bool IsInline { get; set; }
        [JsonPropertyName("contentId")]
        public string? ContentId { get; set; }
        [JsonPropertyName("contentBytes")]
        public byte[]? ContentBytes { get; set; }
    }
}
