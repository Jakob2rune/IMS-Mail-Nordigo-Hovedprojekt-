namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailConversationSummaryDto
    {
        public MailParticipantDto? DisplayParticipant { get; set; }
        public string? DeliveryStatus { get; set; }
        public bool HasUnreadMessages { get; set; }
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Participants { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public DateTimeOffset LastActivityAt { get; set; }
    }
}
