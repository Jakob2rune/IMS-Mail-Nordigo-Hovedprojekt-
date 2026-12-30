using IMSv3.Web.Models.Constants;

namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class EmailDraft : MessageDraft
    {
        public string? DeliveryWarning { get; set; }
        public bool IsRouted { get; init; }
        public string? Action { get; set; }
        public Guid? ConversationId { get; set; }
        public long? RoutedSourceMessageId { get; set; }
        public string OriginalSender { get; init; } = string.Empty;
        public string OriginalSubject { get; init; } = string.Empty;
        public string QuotedHtml { get; set; } = string.Empty;
        public bool IsReply => Action is MailConstants.REPLY or MailConstants.REPLY_ALL;
        public bool HasMissingReplyRecipient => IsReply && (ToRecipients.Count == 0 || UnresolvedReplyRecipients.Count > 0);
        public List<string> UnresolvedReplyRecipients { get; } = [];
        public List<string> UnresolvedRecipients { get; } = [];
        public List<MailRecipientModel> ToRecipients { get; } = [];
        public List<MailRecipientModel> CcRecipients { get; } = [];
        public List<MailRecipientModel> BccRecipients { get; } = [];
        public List<EmailRecipient> To { get; } = [];
        public List<EmailRecipient> Cc { get; } = [];
        public List<EmailRecipient> Bcc { get; } = [];
    }
}
