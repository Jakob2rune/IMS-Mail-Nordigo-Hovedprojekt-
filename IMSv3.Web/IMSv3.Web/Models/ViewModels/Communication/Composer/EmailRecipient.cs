namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class EmailRecipient
    {
        public required string Address { get; init; }
        public string? DisplayName { get; init; }
    }
}
