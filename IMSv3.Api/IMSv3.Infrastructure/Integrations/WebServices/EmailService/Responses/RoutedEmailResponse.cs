using IMSv3.Application.DTOs.Communications;

namespace IMSv3.Infrastructure.Integrations.WebServices.EmailService.Responses
{
    internal sealed class RoutedEmailResponse
    {
        public string? DeliveryStatus { get; set; }
        public long Id { get; set; }
        public long? SubmissionMessageId { get; set; }
        public bool CanReply { get; set; }
        public bool IsUnread { get; set; }
        public bool CanMarkUnread { get; set; }
        public bool CanForward { get; set; }
        public MailParticipantDto[] Participants { get; set; } = [];
        public DateTimeOffset Timestamp { get; set; }
        public EmailResponseDto Email { get; set; } = new();
    }
}
