using IMSv3.Application.DTOs.Communications;

namespace IMSv3.API.Models.Communications
{
    public sealed class MailMessageResponse
    {
        public string? DeliveryStatus { get; set; }
        public bool IsUnread { get; set; }
        public bool CanMarkUnread { get; set; }
        public long Id { get; set; }
        public long? SubmissionMessageId { get; set; }
        public bool CanReply { get; set; }
        public bool CanForward { get; set; }
        public MailParticipantResponse[] Participants { get; set; } = [];
        public string SenderName { get; set; } = string.Empty;
        public string ToNames { get; set; } = string.Empty;
        public string CcNames { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string BodyHtml { get; set; } = string.Empty;
        public string BodyText { get; set; } = string.Empty;
        public DateTimeOffset Timestamp { get; set; }

        public static explicit operator MailMessageResponse(MailMessageDto dto) => new()
        {
            Id = dto.Id,
            SubmissionMessageId = dto.SubmissionMessageId,
            DeliveryStatus = dto.DeliveryStatus,
            CanReply = dto.CanReply,
            IsUnread = dto.IsUnread,
            CanMarkUnread = dto.CanMarkUnread,
            CanForward = dto.CanForward,
            Participants = dto.Participants.Select(participant => (MailParticipantResponse)participant).ToArray(),
            SenderName = dto.SenderName,
            ToNames = dto.ToNames,
            CcNames = dto.CcNames,
            Subject = dto.Subject,
            BodyHtml = dto.BodyHtml,
            BodyText = dto.BodyText,
            Timestamp = dto.Timestamp
        };
    }
}
