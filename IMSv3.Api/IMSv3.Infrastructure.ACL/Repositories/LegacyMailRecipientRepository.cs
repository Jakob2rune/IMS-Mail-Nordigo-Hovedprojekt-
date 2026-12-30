using IMSv3.AntiCorruption.Data.DbContexts;
using IMSv3.AntiCorruption.LegacyEntities;
using IMSv3.Domain.AntiCorruption.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace IMSv3.AntiCorruption.Repositories
{
    public sealed class LegacyMailRecipientRepository : ILegacyMailRecipientRepository
    {
        private const int MAIN_LEGACY_ADDRESS_TYPE = 1;

        private readonly AclDynamicDbContext _context;
        private readonly IAntiCorruptionAccessService _access;

        public LegacyMailRecipientRepository(AclDynamicDbContext context, IAntiCorruptionAccessService access)
        {
            _context = context;
            _access = access;
        }

        public async Task<List<(long LegacyId, string? CustomerNumber, string? Address)>> GetCustomerRecipientsAsync(CancellationToken cancellationToken = default)
        {
            if (!await _access.IsEnabledAsync())
                return [];

            return await (
                from customer in _context.Customers.AsNoTracking()
                join address in _context.Set<Adresser>().AsNoTracking()
                    on customer.Id equals address.KundeId
                where customer.KundeNr != null
                    && customer.KundeNr != string.Empty
                    && address.Type == MAIN_LEGACY_ADDRESS_TYPE
                select new ValueTuple<long, string?, string?>(customer.Id, customer.KundeNr, address.Email))
                .ToListAsync(cancellationToken);
        }

        public async Task<List<(long LegacyId, string? Address)>> GetAgentRecipientsAsync(CancellationToken cancellationToken = default)
        {
            if (!await _access.IsEnabledAsync())
                return [];

            return await _context.Agents
                .AsNoTracking()
                .Where(agent => agent.Active == true)
                .Select(agent => new ValueTuple<long, string?>(agent.Id, agent.Email))
                .ToListAsync(cancellationToken);
        }
    }
}
