namespace IMSv3.Application.DTOs.Communications
{
    public sealed class RoutedCommunicationDto
    {
        public string CommunicationType { get; set; } = "email";
        public string? Action { get; set; }
        public long? SourceMessageId { get; set; }
        public Guid? ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public List<MailRecipientReference> ToRecipients { get; set; } = [];
        public List<MailRecipientReference> CcRecipients { get; set; } = [];
        public List<MailRecipientReference> BccRecipients { get; set; } = [];
    }
}
