namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailMessageDto
    {
        public string? DeliveryStatus { get; set; }
        public bool IsUnread { get; set; }
        public bool CanMarkUnread { get; set; }
        public long Id { get; set; }
        public long? SubmissionMessageId { get; set; }
        public bool CanReply { get; set; }
        public bool CanForward { get; set; }
        public MailParticipantDto[] Participants { get; set; } = [];
        public string SenderName { get; set; } = string.Empty;
        public string ToNames { get; set; } = string.Empty;
        public string CcNames { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string BodyHtml { get; set; } = string.Empty;
        public string BodyText { get; set; } = string.Empty;
        public DateTimeOffset Timestamp { get; set; }
    }
}
