using IMSv3.Application.DTOs.Communications;
using IMSv3.Application.Utilities;

namespace IMSv3.Application.Services.Domain.Interfaces
{
    public interface IMailRecipientService
    {
        Task<PaginatedResult<MailRecipientDto>> FindRecipientsAsync(string recipientType, string search, int page, int pageSize, CancellationToken cancellationToken);
        Task<MailRecipientDto?> ResolveRecipientAsync(string recipientType, int recipientId, CancellationToken cancellationToken);
        Task<MailRecipientDto?> ResolveAgentByLegacyIdAsync(int legacyAgentId, CancellationToken cancellationToken);
        Task<MailRecipientDto?> ResolveConversationRecipientAsync(string recipientType, long legacyId, string address, CancellationToken cancellationToken);
        Task<MailRecipientDto?> ResolveRecipientByAddressAsync(string address, CancellationToken cancellationToken);
    }
}
