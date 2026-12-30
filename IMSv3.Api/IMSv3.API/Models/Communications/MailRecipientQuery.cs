namespace IMSv3.API.Models.Communications
{
    public sealed class MailRecipientQuery : QueryBase
    {
        public string RecipientType { get; init; } = null!;
        public string? Search { get; init; }
        public override int Page { get; set; } = 1;
    }
}
