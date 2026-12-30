namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailConversationSummaryModel
    {
        public MailParticipantModel? DisplayParticipant { get; set; }
        public string? DeliveryStatus { get; set; }
        public bool HasUnreadMessages { get; set; }
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Participants { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public DateTimeOffset LastActivityAt { get; set; }
    }
}
