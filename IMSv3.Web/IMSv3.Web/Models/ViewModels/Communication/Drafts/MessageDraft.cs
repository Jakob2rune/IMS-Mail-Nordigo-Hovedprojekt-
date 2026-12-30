namespace IMSv3.Web.Models.ViewModels.Communication
{
    public abstract class MessageDraft
    {
        public const int SUBJECT_TITLE_MAX_LENGTH = 50;
        public Guid Id { get; init; } = Guid.NewGuid();
        public string RequestId { get; init; } = Guid.NewGuid().ToString("D");
        public int CustomerId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public DateTimeOffset? ScheduledSendAt { get; set; }
        public string BodyHtml { get; set; } = "<p><br></p>";
        public string SignatureHtml { get; set; } = string.Empty;
        public bool SignatureInitialized { get; set; }
        public string HtmlWithSignature => $"{BodyHtml}{SignatureHtml}";
        public List<MessageComposerAttachment> Attachments { get; } = [];
    }
}
