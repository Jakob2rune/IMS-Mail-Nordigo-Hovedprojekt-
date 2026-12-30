namespace IMSv3.Domain.AntiCorruption.Interfaces
{
    public interface ILegacyMailRecipientRepository
    {
        Task<List<(long LegacyId, string? CustomerNumber, string? Address)>> GetCustomerRecipientsAsync(CancellationToken cancellationToken = default);
        Task<List<(long LegacyId, string? Address)>> GetAgentRecipientsAsync(CancellationToken cancellationToken = default);
    }
}
