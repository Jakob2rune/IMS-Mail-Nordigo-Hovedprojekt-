namespace IMSv3.Domain.AntiCorruption.Interfaces
{
    public interface ILegacyMailRelationRepository
    {
        Task<bool> SetSeenAsync(long agentId, Guid conversationId, long? messageId, bool isSeen, CancellationToken cancellationToken);
        Task<bool> SetFolderAsync(long agentId, Guid conversationId, string? folder, CancellationToken cancellationToken);
    }
}
