using IMSv3.AntiCorruption.Data.DbContexts;
using IMSv3.AntiCorruption.LegacyEntities;
using IMSv3.Domain.AntiCorruption.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace IMSv3.AntiCorruption.Repositories
{
    public sealed class LegacyMailRelationRepository : ILegacyMailRelationRepository
    {
        private readonly AclDynamicDbContext _context;
        private readonly IAntiCorruptionAccessService _access;

        public LegacyMailRelationRepository(AclDynamicDbContext context, IAntiCorruptionAccessService access)
        {
            _context = context;
            _access = access;
        }

        private IQueryable<EmailRoutingMessageRelation> Mailbox(long agentId, Guid conversationId)
        {
            return _context.EmailRoutingMessageRelations.Where(relation => relation.AgentId == agentId
                && relation.ConversationId == conversationId && _context.Agents.Any(agent => agent.Id == agentId && agent.Active == true));
        }

        public async Task<bool> SetSeenAsync(long agentId, Guid conversationId, long? messageId, bool isSeen, CancellationToken cancellationToken)
        {
            if (!await _access.IsEnabledAsync())
                return false;

            int rows = await Mailbox(agentId, conversationId)
                .Where(relation => relation.IsRecipient && !relation.IsSender && (!messageId.HasValue || relation.EmailRoutingMessageId == messageId))
                .ExecuteUpdateAsync(update => update.SetProperty(relation => relation.IsSeen, isSeen), cancellationToken);
            return rows > 0;
        }

        public async Task<bool> SetFolderAsync(long agentId, Guid conversationId, string? folder, CancellationToken cancellationToken)
        {
            if (!await _access.IsEnabledAsync())
                return false;

            await using IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.EmailConversation WITH (UPDLOCK, HOLDLOCK) WHERE Id = {conversationId}", cancellationToken);
            int rows = await Mailbox(agentId, conversationId)
                .ExecuteUpdateAsync(update => update.SetProperty(relation => relation.Folder, folder), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return rows > 0;
        }
    }
}
