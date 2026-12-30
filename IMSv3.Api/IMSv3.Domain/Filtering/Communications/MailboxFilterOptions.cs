namespace IMSv3.Domain.Filtering.Communications
{
    public sealed class MailboxFilterOptions : QueryOptions
    {
        public string? Search { get; set; }
        public bool SentOnly { get; set; }
        public string? Folder { get; set; }
    }
}
