namespace Nordigo.WebServices.Common.Models.Mail
{
    public sealed class MailParticipantDto
    {
        public string Role { get; set; }
        public string RecipientType { get; set; }
        public int? RecipientId { get; set; }
        public long? LegacyRecipientId { get; set; }
        public bool IsSelf { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
    }
}
