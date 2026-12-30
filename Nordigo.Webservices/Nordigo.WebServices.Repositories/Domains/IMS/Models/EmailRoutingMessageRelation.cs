using System;

namespace Nordigo.WebServices.Repositories.Domains.IMS.Models
{
    public sealed class EmailRoutingMessageRelation
    {
        public EmailRoutingMessage Message { get; set; }
        public EmailConversation Conversation { get; set; }
        public long AgentId { get; set; }
        public Guid ConversationId { get; set; }
        public long EmailRoutingMessageId { get; set; }
        public bool IsSeen { get; set; }
        public bool IsRecipient { get; set; }
        public bool IsInbox { get; set; }
        public bool IsSender { get; set; }
        public string Folder { get; set; }
    }
}
