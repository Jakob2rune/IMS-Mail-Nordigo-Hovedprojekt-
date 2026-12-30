using System;

namespace Nordigo.WebServices.Common.Models.Mail
{
    public class MailConversationSummaryResponseDto
    {
        public MailParticipantDto? DisplayParticipant { get; set; }
        public string? DeliveryStatus { get; set; }
        public bool HasUnreadMessages { get; set; }
        public Guid ConversationId { get; set; }
        public string Subject { get; set; }
        public string Participants { get; set; }
        public string Preview { get; set; }
        public DateTime LastActivityAt { get; set; }
    }
}
