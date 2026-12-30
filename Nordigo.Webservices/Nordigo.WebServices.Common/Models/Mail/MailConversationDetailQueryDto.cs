namespace Nordigo.WebServices.Common.Models.Mail
{
    public sealed class MailConversationDetailQueryDto : MailConversationQueryDto
    {
        public long? SourceMessageId { get; set; }
    }
}
