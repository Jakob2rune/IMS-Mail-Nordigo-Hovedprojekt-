using System;

namespace Nordigo.WebServices.Repositories.Domains.IMS.Models
{
    public class EmailRoutingMessage
    {
        public long Id { get; set; }
        public Guid TenantId { get; set; }
        public Guid MailboxId { get; set; }
        public string Direction { get; set; }
        public string MailAction { get; set; }
        public long? SourceRoutingMessageId { get; set; }
        public Email Email { get; set; }
        public int? EmailId { get; set; }
        public Guid? ConversationId { get; set; }
        public string InternetMessageId { get; set; }
        public string InReplyTo { get; set; }
        public string MessageJson { get; set; }
        public DateTime? ReceivedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
