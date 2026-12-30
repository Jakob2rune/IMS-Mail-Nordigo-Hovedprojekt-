namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailRecipientDto
    {
        public string RecipientType { get; set; } = string.Empty;
        public int RecipientId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public long? LegacyId { get; set; }
        public string Address { get; set; } = string.Empty;
        public string Alias { get; set; } = string.Empty;
    }
}
