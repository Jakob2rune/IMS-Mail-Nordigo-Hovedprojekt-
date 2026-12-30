using System.Net.Mail;
using IMSv3.Application.DTOs.Communications;
using IMSv3.Application.Services.Domain.Interfaces;
using IMSv3.Application.Utilities;
using IMSv3.Domain.AntiCorruption.Interfaces;
using IMSv3.Domain.Entities.Customers;
using IMSv3.Domain.Entities.Identities;
using IMSv3.Domain.Entities.Users;
using IMSv3.Domain.Interfaces.Repositories;

namespace IMSv3.Application.Services.Domain.Implementations
{
    public sealed class MailRecipientService : IMailRecipientService
    {
        private const string CUSTOMER_RECIPIENT_TYPE = "Customer";
        private const string AGENT_RECIPIENT_TYPE = "Agent";
        private const int MAXIMUM_ROUTE_LENGTH = 25;

        private readonly ILegacyMailRecipientRepository _legacyRecipients;
        private readonly ICustomerRepository _customers;
        private readonly IUserRepository _users;
        private readonly IFirmaConfigRepository _firmaConfig;

        public MailRecipientService(ILegacyMailRecipientRepository legacyRecipients, ICustomerRepository customers, IUserRepository users, IFirmaConfigRepository firmaConfig)
        {
            _legacyRecipients = legacyRecipients;
            _customers = customers;
            _users = users;
            _firmaConfig = firmaConfig;
        }

        public async Task<PaginatedResult<MailRecipientDto>> FindRecipientsAsync(string recipientType, string search, int page, int pageSize, CancellationToken cancellationToken)
        {
            return await ReadRecipientsAsync(recipientType, search, 0, page, pageSize, cancellationToken);
        }

        public async Task<MailRecipientDto?> ResolveRecipientAsync(string recipientType, int recipientId, CancellationToken cancellationToken)
        {
            if (recipientId <= 0)
                return null;

            PaginatedResult<MailRecipientDto> recipients = await ReadRecipientsAsync(recipientType, string.Empty, recipientId, 1, 2, cancellationToken);
            if (recipients.HasError || recipients.TotalCount != 1)
                return null;

            return recipients.Value!.Single();
        }

        public async Task<MailRecipientDto?> ResolveAgentByLegacyIdAsync(int legacyAgentId, CancellationToken cancellationToken)
        {
            if (legacyAgentId <= 0)
                return null;

            PaginatedResult<MailRecipientDto> recipients = await ReadRecipientsAsync(AGENT_RECIPIENT_TYPE, string.Empty, 0, 1, 2, cancellationToken, legacyId: legacyAgentId);
            if (recipients.HasError || recipients.TotalCount != 1)
                return null;

            return recipients.Value!.Single();
        }

        public async Task<MailRecipientDto?> ResolveConversationRecipientAsync(string recipientType, long legacyId, string address, CancellationToken cancellationToken)
        {
            if (legacyId <= 0 || !MailAddress.TryCreate(address, out MailAddress? parsed))
                return null;

            PaginatedResult<MailRecipientDto> matches = await ReadRecipientsAsync(recipientType, string.Empty, 0, 1, 2, cancellationToken, parsed.Address, legacyId);
            if (matches.HasError || matches.TotalCount != 1)
                return null;

            return matches.Value!.Single();
        }

        public async Task<MailRecipientDto?> ResolveRecipientByAddressAsync(string address, CancellationToken cancellationToken)
        {
            if (!MailAddress.TryCreate(address, out MailAddress? parsed))
                return null;

            PaginatedResult<MailRecipientDto> agents = await ReadRecipientsAsync(
                AGENT_RECIPIENT_TYPE,
                string.Empty,
                0,
                1,
                2,
                cancellationToken,
                parsed.Address);
            PaginatedResult<MailRecipientDto> customers = await ReadRecipientsAsync(
                CUSTOMER_RECIPIENT_TYPE,
                string.Empty,
                0,
                1,
                2,
                cancellationToken,
                parsed.Address);

            if (agents.HasError || customers.HasError || agents.TotalCount + customers.TotalCount != 1)
                return null;

            return agents.Value!.Concat(customers.Value!).SingleOrDefault();
        }

        private async Task<PaginatedResult<MailRecipientDto>> ReadRecipientsAsync(string recipientType, string search, int id, int page, int pageSize, CancellationToken cancellationToken, string addressFilter = "", long legacyId = 0)
        {
            MailAddress? mailbox = await _firmaConfig.GetRoutingMailboxAsync(cancellationToken);
            if (mailbox is null)
                return new PaginatedResult<MailRecipientDto>(ServiceErrorCode.InvalidRequest, "Email routing is not configured.");

            List<MailRecipientDto> candidates;
            if (recipientType == CUSTOMER_RECIPIENT_TYPE)
                candidates = await GetCustomerRecipientsAsync(mailbox, cancellationToken);
            else if (recipientType == AGENT_RECIPIENT_TYPE)
                candidates = await GetAgentRecipientsAsync(mailbox, cancellationToken);
            else
                candidates = [];

            IEnumerable<MailRecipientDto> filtered = candidates.Where(recipient =>
                recipient.LegacyId is > 0 and <= int.MaxValue
                && recipient.Address.IndexOf('@') > 0
                && recipient.DisplayName.Trim(' ') != string.Empty);

            if (id != 0)
                filtered = filtered.Where(recipient => recipient.RecipientId == id);

            if (legacyId > 0)
                filtered = filtered.Where(recipient => recipient.LegacyId == legacyId);

            if (search != string.Empty)
                filtered = filtered.Where(recipient => recipient.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase));

            if (addressFilter != string.Empty)
            {
                filtered = filtered.Where(recipient =>
                    recipient.Address.Trim(' ').Equals(addressFilter, StringComparison.OrdinalIgnoreCase)
                    || recipient.Alias.Equals(addressFilter, StringComparison.OrdinalIgnoreCase));
            }

            List<MailRecipientDto> matches = [];
            foreach (MailRecipientDto recipient in filtered
                .OrderBy(recipient => recipient.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(recipient => recipient.RecipientId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string address = recipient.Address.Trim();
                if (!MailAddress.TryCreate(address, out _))
                    continue;

                recipient.DisplayName = recipient.DisplayName.Trim();
                recipient.Address = address;
                matches.Add(recipient);
            }

            List<MailRecipientDto> recipients = matches.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return new PaginatedResult<MailRecipientDto>(recipients, matches.Count);
        }

        private async Task<List<MailRecipientDto>> GetCustomerRecipientsAsync(MailAddress mailbox, CancellationToken cancellationToken)
        {
            List<(long LegacyId, string? CustomerNumber, string? Address)> legacyRecipients =
                await _legacyRecipients.GetCustomerRecipientsAsync(cancellationToken);
            List<long> legacyIds = legacyRecipients
                .Select(recipient => recipient.LegacyId)
                .Distinct()
                .ToList();
            List<Customer> customers = await _customers.GetMailRecipientsAsync(legacyIds, cancellationToken);

            IEnumerable<(Customer Customer, long LegacyId, string? RouteValue, string? Address)> mappings =
                from customer in customers
                join legacy in legacyRecipients
                    on (long)customer.LegacyID!.Value equals legacy.LegacyId
                select (customer, legacy.LegacyId, legacy.CustomerNumber, legacy.Address);

            IEnumerable<(Customer Customer, long LegacyId, string? RouteValue, string? Address)> uniqueMappings = mappings
                .GroupBy(mapping => mapping.RouteValue?.TrimEnd(' ') ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1)
                .Select(group => group.Single());
            List<MailRecipientDto> recipients = [];

            foreach ((Customer customer, long legacyId, string? routeValue, string? address) in uniqueMappings)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (routeValue is null
                    || routeValue.Length == 0
                    || routeValue.Length > MAXIMUM_ROUTE_LENGTH
                    || !routeValue.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
                    continue;

                recipients.Add(new MailRecipientDto
                {
                    RecipientType = CUSTOMER_RECIPIENT_TYPE,
                    RecipientId = customer.ID,
                    LegacyId = legacyId,
                    DisplayName = ResolveDisplayName(customer),
                    Address = address ?? string.Empty,
                    Alias = mailbox.User + "+" + routeValue + "@" + mailbox.Host
                });
            }

            return recipients;
        }

        private async Task<List<MailRecipientDto>> GetAgentRecipientsAsync(MailAddress mailbox, CancellationToken cancellationToken)
        {
            List<(long LegacyId, string? Address)> legacyRecipients =
                await _legacyRecipients.GetAgentRecipientsAsync(cancellationToken);
            List<long> legacyIds = legacyRecipients
                .Select(recipient => recipient.LegacyId)
                .Distinct()
                .ToList();
            List<User> users = await _users.GetMailRecipientsAsync(legacyIds, cancellationToken);

            IEnumerable<User> uniqueUsers = users
                .Where(user => user.LegacyID.HasValue)
                .GroupBy(user => user.LegacyID)
                .Where(group => group.Count() == 1)
                .Select(group => group.Single());

            return (
                from user in uniqueUsers
                join legacy in legacyRecipients
                    on (long)user.LegacyID!.Value equals legacy.LegacyId
                select new MailRecipientDto
                {
                    RecipientType = AGENT_RECIPIENT_TYPE,
                    RecipientId = user.ID,
                    LegacyId = legacy.LegacyId,
                    DisplayName = user.DisplayName,
                    Address = legacy.Address ?? string.Empty,
                    Alias = mailbox.User + "+" + AGENT_RECIPIENT_TYPE + legacy.LegacyId + "@" + mailbox.Host
                })
                .ToList();
        }

        private static string ResolveDisplayName(Customer customer)
        {
            Identity? identity = customer.CustomerIdentityRelationships
                .OrderBy(relationship => relationship.RelationshipTypeId)
                .ThenBy(relationship => relationship.IdentityID)
                .Select(relationship => relationship.Identity)
                .FirstOrDefault();
            string? identityName = identity is null
                ? null
                : (identity.FirstName ?? string.Empty) + " " + (identity.LastName ?? string.Empty);
            string? businessName = customer.CustomerBusinessRelationships
                .Where(relationship => relationship.EndedAt is null)
                .OrderBy(relationship => relationship.RelationshipTypeId)
                .ThenBy(relationship => relationship.BusinessId)
                .Select(relationship => relationship.Business?.Name)
                .FirstOrDefault();

            if (identityName?.Trim(' ').Length == 0)
                identityName = null;

            if (businessName?.Trim(' ').Length == 0)
                businessName = null;

            if (customer.IsCommercial == true)
                return businessName ?? identityName ?? string.Empty;

            return identityName ?? businessName ?? string.Empty;
        }
    }
}
