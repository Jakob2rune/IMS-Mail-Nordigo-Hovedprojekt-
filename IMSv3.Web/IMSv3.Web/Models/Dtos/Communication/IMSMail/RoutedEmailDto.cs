using IMSv3.Web.Models.Constants;

namespace IMSv3.Web.Models.Dtos.Communication
{
    public sealed class RoutedEmailDto
    {
        public string CommunicationType { get; set; } = MailConstants.EMAIL;
        public string? Action { get; set; }
        public Guid? ConversationId { get; set; }
        public long? SourceMessageId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public List<MailRecipientReferenceDto> ToRecipients { get; set; } = [];
        public List<MailRecipientReferenceDto> CcRecipients { get; set; } = [];
        public List<MailRecipientReferenceDto> BccRecipients { get; set; } = [];
    }
}
