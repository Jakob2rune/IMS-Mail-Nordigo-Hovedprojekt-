using IMSv3.Web.Models.Constants;
using IMSv3.Web.Models.ViewModels.Customer;

namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MessageComposeSession
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public CustomerModel? Customer { get; init; }
        public bool IsRouted => Draft is EmailDraft { IsRouted: true };
        public required CommunicationType CommunicationType { get; init; }
        public required MessageDraft Draft { get; init; }
        public List<string> AttachmentNames { get; init; } = [];
        public int? SourceMessageId { get; init; }
        public int? DraftId { get; set; }
        public string? DraftConcurrencyVersion { get; set; }
        public CommunicationMessageStatusType? MessageStatus { get; set; }
        public bool AllowDrafts { get; set; } = true;
        public bool IsViewOnly { get; set; }
        public bool IsMinimized { get; set; }
        public bool FocusRequested { get; set; }
        public bool IsEmbedded { get; set; }
        public bool RecipientDetailsCollapsed { get; set; }
        public bool IsSending { get; set; }
        public bool HasUnsavedChanges { get; set; }
        public int ZIndex { get; set; }
        public int CascadeIndex { get; set; }
        public bool IsReadOnly => IsViewOnly || MessageStatus is CommunicationMessageStatusType.Sent or CommunicationMessageStatusType.Failed;
        public bool CanSend => !IsReadOnly && !IsSending;
    }
}
