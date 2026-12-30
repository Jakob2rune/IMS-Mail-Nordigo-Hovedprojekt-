namespace IMSv3.Domain.Filtering.Communications
{
    public sealed class MailConversationFilterOptions : QueryOptions
    {
        public bool SentOnly { get; set; }
        public string? Folder { get; set; }
        public long? SourceMessageId { get; set; }
    }
}
