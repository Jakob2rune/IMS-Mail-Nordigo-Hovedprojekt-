namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailRecipientFilterModel : FilterModel
    {
        public required string RecipientType { get; set; }
        public string Search { get; set; } = string.Empty;
    }
}
