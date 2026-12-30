using IMSv3.Application.DTOs.Communications;

namespace IMSv3.API.Models.Communications
{
    public sealed class MailConversationSummaryResponse
    {
        public MailParticipantResponse? DisplayParticipant { get; set; }
        public string? DeliveryStatus { get; set; }
        public bool HasUnreadMessages { get; set; }
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Participants { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public DateTimeOffset LastActivityAt { get; set; }

        public static explicit operator MailConversationSummaryResponse(MailConversationSummaryDto dto) => new()
        {
            ConversationId = dto.ConversationId,
            Subject = dto.Subject,
            Participants = dto.Participants,
            Preview = dto.Preview,
            DisplayParticipant = dto.DisplayParticipant is null ? null : (MailParticipantResponse)dto.DisplayParticipant,
            DeliveryStatus = dto.DeliveryStatus,
            HasUnreadMessages = dto.HasUnreadMessages,
            LastActivityAt = dto.LastActivityAt
        };
    }
}
