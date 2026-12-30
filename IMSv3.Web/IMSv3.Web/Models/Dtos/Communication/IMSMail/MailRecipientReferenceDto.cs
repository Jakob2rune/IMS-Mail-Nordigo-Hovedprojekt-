namespace IMSv3.Web.Models.Dtos.Communication
{
    public sealed class MailRecipientReferenceDto
    {
        public string RecipientType { get; set; } = string.Empty;
        public int RecipientId { get; set; }
    }
}
