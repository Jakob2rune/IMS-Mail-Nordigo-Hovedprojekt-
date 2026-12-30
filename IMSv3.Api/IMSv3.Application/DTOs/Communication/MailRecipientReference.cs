namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailRecipientReference
    {
        public string RecipientType { get; set; } = string.Empty;
        public int RecipientId { get; set; }
    }
}
