namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailRecipientModel
    {
        public string RecipientType { get; set; } = string.Empty;
        public int RecipientId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? Address { get; set; }
    }
}
