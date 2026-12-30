namespace IMSv3.AntiCorruption.LegacyEntities
{
    public sealed class EmailRoutingMessageRelation
    {
        public long EmailRoutingMessageId { get; set; }
        public long AgentId { get; set; }
        public Guid ConversationId { get; set; }
        public bool IsRecipient { get; set; }
        public bool IsInbox { get; set; }
        public bool IsSender { get; set; }
        public bool IsSeen { get; set; }
        public string? Folder { get; set; }
    }
}
