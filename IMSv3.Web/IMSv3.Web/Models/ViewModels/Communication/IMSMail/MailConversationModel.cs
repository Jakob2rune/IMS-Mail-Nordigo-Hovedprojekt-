using IMSv3.Web.Models.ViewModels;

namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailConversationModel
    {
        public PaginationModel<MailMessageModel> Messages { get; set; } = new() { Items = [] };
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
    }
}
