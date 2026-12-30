using System;

namespace Nordigo.WebServices.Common.Models.Mail
{
    public class RoutedEmailResponseDto
    {
        public string? DeliveryStatus { get; set; }
        public bool IsUnread { get; set; }
        public bool CanMarkUnread { get; set; }
        public bool CanReply { get; set; }
        public bool CanForward { get; set; }
        public MailParticipantDto[] Participants { get; set; } = [];
        public long Id { get; set; }
        public long? SubmissionMessageId { get; set; }
        public DateTime Timestamp { get; set; }
        public EmailResponseDto Email { get; set; }
    }
}
