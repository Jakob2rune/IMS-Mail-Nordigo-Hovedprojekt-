using System.Net.Mail;
using IMSv3.AntiCorruption.Data.DbContexts;
using IMSv3.Domain.AntiCorruption.Interfaces;
using IMSv3.Domain.AntiCorruption.Entities;
using IMSv3.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace IMSv3.AntiCorruption.Repositories
{
    public class LegacyFirmaConfigRepository : IFirmaConfigRepository
    {
        private readonly AclDynamicDbContext _context;
        private readonly IAntiCorruptionAccessService _access;

        public LegacyFirmaConfigRepository(AclDynamicDbContext context, IAntiCorruptionAccessService access)
        {
            _context = context;
            _access = access;
        }

        public async Task<FirmaConfig> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            if (!await _access.IsEnabledAsync())
                return new FirmaConfig();

            List<FirmaConfig> rows = await _context.FirmaConfig
                .AsNoTracking()
                .Select(row => new FirmaConfig
                {
                    FromSender = row.FromSender,
                    EmailSignature = row.EmailSignature
                })
                .Take(2)
                .ToListAsync(cancellationToken);
            if (rows.Count > 1)
                throw new InvalidOperationException("The tenant has more than one FirmaConfig row.");

            return rows.SingleOrDefault() ?? new FirmaConfig();
        }

        public async Task<MailAddress?> GetRoutingMailboxAsync(CancellationToken cancellationToken = default)
        {
            if (!await _access.IsEnabledAsync())
                return null;

            string? address = await _context.FirmaConfig
                .AsNoTracking()
                .Where(row =>
                    _context.FirmaConfig.Count() == 1
                    && row.EmailRoutingTenantId.HasValue
                    && row.EmailRoutingTenantId != Guid.Empty
                    && row.EmailRoutingMailboxId.HasValue
                    && row.EmailRoutingMailboxId != Guid.Empty)
                .Select(row => row.EmailRoutingMailboxAddress)
                .SingleOrDefaultAsync(cancellationToken);

            string? mailboxAddress = address?.Trim();
            if (!MailAddress.TryCreate(mailboxAddress, out MailAddress? mailbox)
                || mailbox.Address != mailboxAddress
                || mailbox.User.Contains('+'))
                return null;

            return mailbox;
        }
    }
}
