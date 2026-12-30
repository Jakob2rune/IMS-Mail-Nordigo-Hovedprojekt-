using System.Net.Mail;
using IMSv3.Domain.AntiCorruption.Entities;

namespace IMSv3.Domain.Interfaces.Repositories
{
    public interface IFirmaConfigRepository
    {
        Task<FirmaConfig> GetCurrentAsync(CancellationToken cancellationToken = default);
        Task<MailAddress?> GetRoutingMailboxAsync(CancellationToken cancellationToken = default);
    }
}
